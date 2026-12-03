using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Larmcentralen.Api.Services.SharePoint;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Larmcentralen.Api.Tests;

/// <summary>The setup under Inställningar → SharePoint, with the real API and worker, and a Microsoft Graph in memory.</summary>
public sealed class SharePointSetupTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly ApiFactory _factory = new();
    private readonly FakeGraph _graph = new();
    private readonly FakeCertificates _certificates = new();
    private WebApplicationFactory<Program> _app = null!;
    private HttpClient _api = null!;

    public ValueTask InitializeAsync()
    {
        _app = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<ISharePointCertificates>(_certificates));
            s.Replace(ServiceDescriptor.Singleton<SharePointSignIn>((options, _) => Task.FromResult(options.CertificateThumbprint)));
            // The database of a test lies in the temp folder; this one may reach its Graph in memory.
            s.Replace(ServiceDescriptor.Singleton(sp => new SharePointConnection(
                sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<IOptions<SharePointOptions>>(), testDatabase: false)));
            s.AddHttpClient(nameof(GraphSharePointLibrary)).ConfigurePrimaryHttpMessageHandler(() => new Forward(_graph));
        }));
        _api = _app.CreateClient();
        _api.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.AdminKey);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _api.Dispose();
        await _app.DisposeAsync();
        await _factory.DisposeAsync();
        _certificates.Dispose();
    }

    private async Task<SharePointStatusDto> StatusAsync() => (await _api.GetFromJsonAsync<SharePointStatusDto>("api/sharepoint", Ct))!;

    private async Task<SharePointStatusDto> WaitAsync(Func<SharePointStatusDto, bool> until)
    {
        for (var i = 0; i < 200; i++)
        {
            var status = await StatusAsync();
            if (until(status)) return status;
            await Task.Delay(50, Ct);
        }
        throw new TimeoutException(JsonSerializer.Serialize(await StatusAsync()));
    }

    private async Task CertificateAsync() => (await _api.PostAsync("api/sharepoint/certificate", null, Ct)).EnsureSuccessStatusCode();

    private static SharePointConnectDto Answer(string thumbprint, string drive = "b!1")
        => new(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), thumbprint, drive);

    private async Task<string> RefusedAsync(string url, object body)
    {
        using var response = await _api.PostAsJsonAsync(url, body, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString()!;
    }

    [Fact]
    public async Task From_nothing_to_a_running_copy_and_off_and_on_again()
    {
        var status = await StatusAsync();
        Assert.Equal((true, false, null), (status.CanSetUp, status.Connected, status.NewCertificateExpiresAt));
        Assert.Equal("Skapa certifikatet först.", await RefusedAsync("api/sharepoint/package",
            new SharePointPackageDto("https://foretaget.sharepoint.com/sites/larm", "Instruktioner")));

        await CertificateAsync();
        Assert.NotNull((await StatusAsync()).NewCertificateExpiresAt);

        using var package = await _api.PostAsJsonAsync("api/sharepoint/package",
            new SharePointPackageDto("https://foretaget.sharepoint.com/sites/larm/SitePages/Home.aspx?x=1", "Kim's instruktioner"), Ct);
        package.EnsureSuccessStatusCode();
        using var zip = new ZipArchive(await package.Content.ReadAsStreamAsync(Ct));
        Assert.Equal(["README.txt", "Setup-SharePoint.ps1", "larmcentralen-sync.cer"], zip.Entries.Select(e => e.FullName));
        using (var readme = new StreamReader(zip.GetEntry("README.txt")!.Open()))
            Assert.Contains(@".\Setup-SharePoint.ps1 -SiteUrl 'https://foretaget.sharepoint.com/sites/larm' -Library 'Kim''s instruktioner' -CertificateFile .\larmcentralen-sync.cer",
                await readme.ReadToEndAsync(Ct));
        using (var script = new StreamReader(zip.GetEntry("Setup-SharePoint.ps1")!.Open()))
            Assert.Contains("Lists.SelectedOperations.Selected", await script.ReadToEndAsync(Ct));
        using (var entry = zip.GetEntry("larmcentralen-sync.cer")!.Open())
        using (var copy = new MemoryStream())
        {
            await entry.CopyToAsync(copy, Ct);
            using var sent = X509CertificateLoader.LoadCertificate(copy.ToArray());
            Assert.Equal(_certificates.Last, sent.Thumbprint);
            Assert.False(sent.HasPrivateKey);
        }

        (await _api.PostAsJsonAsync("api/sharepoint/connect", Answer(_certificates.Last), Ct)).EnsureSuccessStatusCode();
        status = await WaitAsync(s => s.LastOkAt is not null);
        Assert.Equal((null, true, "https://sp/Instruktioner", "https://foretaget.sharepoint.com/sites/larm", null),
            (status.Off, status.Connected, status.LibraryUrl, status.SiteUrl, status.NewCertificateExpiresAt));
        Assert.NotNull(status.CertificateExpiresAt);

        (await _api.PutAsJsonAsync("api/sharepoint/enabled", new SharePointEnabledDto(false), Ct)).EnsureSuccessStatusCode();
        status = await StatusAsync();
        Assert.Equal(("Kopian till SharePoint är avstängd.", true), (status.Off, status.Connected));
        Assert.Equal(HttpStatusCode.Conflict, (await _api.PostAsync("api/sharepoint/sync", null, Ct)).StatusCode);

        (await _api.PutAsJsonAsync("api/sharepoint/enabled", new SharePointEnabledDto(true), Ct)).EnsureSuccessStatusCode();
        await WaitAsync(s => s.Off is null && s.LastOkAt is not null);
    }

    [Fact]
    public async Task A_renewed_certificate_takes_over_only_when_its_file_works()
    {
        await CertificateAsync();
        var first = _certificates.Last;
        (await _api.PostAsJsonAsync("api/sharepoint/connect", Answer(first), Ct)).EnsureSuccessStatusCode();
        await WaitAsync(s => s.LastOkAt is not null);

        await CertificateAsync();
        Assert.Null((await StatusAsync()).Off);
        _graph.Refuse = _certificates.Last;
        Assert.Contains("några minuter", await RefusedAsync("api/sharepoint/connect", Answer(_certificates.Last)));
        var connection = _app.Services.GetRequiredService<SharePointConnection>();
        Assert.Equal(first, connection.Current.CertificateThumbprint);

        _graph.Refuse = null;
        (await _api.PostAsJsonAsync("api/sharepoint/connect", Answer(_certificates.Last), Ct)).EnsureSuccessStatusCode();
        Assert.Equal(_certificates.Last, connection.Current.CertificateThumbprint);
        Assert.Null((await StatusAsync()).NewCertificateExpiresAt);
    }

    [Fact]
    public async Task An_app_that_was_given_too_much_is_not_turned_on()
    {
        await CertificateAsync();
        _graph.MainSiteOpen = true;

        Assert.Contains("för stor behörighet", await RefusedAsync("api/sharepoint/connect", Answer(_certificates.Last)));

        Assert.False((await StatusAsync()).Connected);
    }

    [Fact]
    public async Task A_wrong_file_says_what_is_wrong()
    {
        await CertificateAsync();

        Assert.Contains("inte hel", await RefusedAsync("api/sharepoint/connect", new SharePointConnectDto(null, null, null, null)));
        Assert.Contains("annat certifikat", await RefusedAsync("api/sharepoint/connect", Answer("AAAA")));
        Assert.Empty(_graph.Calls);
    }

    [Fact]
    public async Task Only_admins_can_set_it_up_and_nothing_is_made_on_a_test_database()
    {
        using var reader = _app.CreateClient();
        reader.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.ReadKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync("api/sharepoint/certificate", null, Ct)).StatusCode);

        // Without the replacements: an ordinary test database, and the real certificate store that must not be touched.
        await using var plain = new ApiFactory();
        using var admin = plain.ClientWithKey(ApiFactory.AdminKey);
        using var response = await admin.PostAsync("api/sharepoint/certificate", null, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("testdatabas", await response.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("https://a.sharepoint.com/sites/larm/Delade%20dokument/Forms/AllItems.aspx", "https://a.sharepoint.com/sites/larm")]
    [InlineData(" https://a.sharepoint.com/teams/x/ ", "https://a.sharepoint.com/teams/x")]
    [InlineData("https://a.sharepoint.com", "https://a.sharepoint.com")]
    public void Only_the_site_is_taken_from_an_address(string typed, string expected) => Assert.Equal(expected, SharePointSetup.SiteAddress(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("foretaget")]
    [InlineData("http://a.sharepoint.com/sites/x")]
    [InlineData("https://a.sharepoint.com.example.com/sites/x")]
    [InlineData("https://sharepoint.com@example.com/")]
    public void Other_addresses_are_refused(string? typed) => Assert.Throws<SharePointSetupException>(() => SharePointSetup.SiteAddress(typed));

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\nb")]
    public void Library_names_sharepoint_does_not_take_are_refused(string name) => Assert.Throws<SharePointSetupException>(() => SharePointSetup.LibraryName(name));

    private sealed class FakeCertificates : ISharePointCertificates, IDisposable
    {
        private readonly Dictionary<string, X509Certificate2> _all = [];
        public string Last { get; private set; } = "";

        public X509Certificate2? Find(string thumbprint)
            => _all.TryGetValue(thumbprint, out var found) ? X509CertificateLoader.LoadCertificate(found.RawData) : null;

        public X509Certificate2 Create()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(12));
            var kept = X509CertificateLoader.LoadCertificate(made.RawData);
            _all[Last = kept.Thumbprint] = kept;
            return X509CertificateLoader.LoadCertificate(kept.RawData);
        }

        public void Dispose()
        {
            foreach (var certificate in _all.Values) certificate.Dispose();
        }
    }

    private sealed class FakeGraph
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Calls { get; } = [];
        public string? Refuse { get; set; }
        public bool MainSiteOpen { get; set; }

        public HttpResponseMessage Answer(HttpRequestMessage request)
        {
            Calls.Enqueue(request.RequestUri!.AbsolutePath);
            var (status, json) = request.Headers.Authorization!.Parameter == Refuse ? (HttpStatusCode.Forbidden, "{}")
                : request.RequestUri.AbsolutePath.Contains("/sites/root/") ? (MainSiteOpen ? HttpStatusCode.OK : HttpStatusCode.Forbidden, "{}")
                : (HttpStatusCode.OK, """{"id":"x","webUrl":"https://sp/Instruktioner"}""");
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Forward(FakeGraph graph) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(graph.Answer(request));
    }
}
