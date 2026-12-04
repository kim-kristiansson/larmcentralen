using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Larmcentralen.Api.Tests;

/// <summary>Pictures in the instruktioner: sent before the text, kept as long as a text uses them.</summary>
public sealed class PictureTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly ApiFactory _factory = new();
    private HttpClient _admin = null!;
    private int _unit, _alarm;

    private record Created(int Id);
    private record Named(string Name);

    /// <summary>A real PNG of one pixel. The number makes it a different file.</summary>
    internal static byte[] Png(int number = 0) =>
    [
        .. Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="),
        .. BitConverter.GetBytes(number)
    ];

    public async ValueTask InitializeAsync()
    {
        _admin = _factory.ClientWithKey(ApiFactory.AdminKey);
        var area = await PostAsync("api/areas", new { title = "SQ" });
        _unit = await PostAsync("api/equipment", new { title = "T101", areaId = area });
        _alarm = await PostAsync("api/alarms", new { title = "Termoelementfel", severity = "Hög", equipmentId = _unit });
    }

    public async ValueTask DisposeAsync()
    {
        _admin.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<int> PostAsync(string url, object body)
    {
        using var response = await _admin.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
    }

    private Task<HttpResponseMessage> SendAsync(byte[] content, HttpClient? client = null)
        => (client ?? _admin).PostAsync("api/pictures", new ByteArrayContent(content), Ct);

    private async Task<string> AddAsync(int number = 0)
    {
        using var response = await SendAsync(Png(number));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Named>(Ct))!.Name;
    }

    private Task<HttpResponseMessage> SaveAsync(string content)
        => _admin.PostAsJsonAsync("api/solutions", new { title = "Byt givare", content, sortOrder = 10, alarmIds = new[] { _alarm } }, Ct);

    private async Task<int> SaveOkAsync(string content)
    {
        using var response = await SaveAsync(content);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
    }

    private async Task<int> CleanUpAsync(DateTime now)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPictureRepository>().EraseUnusedAsync(now, now.AddDays(-Picture.RetentionDays), Ct);
    }

    private async Task<bool> IsKeptAsync(string name)
    {
        using var response = await _admin.GetAsync($"api/pictures/{name}", Ct);
        return response.StatusCode == HttpStatusCode.OK;
    }

    [Fact]
    public async Task A_picture_comes_back_as_it_was_and_sending_it_again_gives_the_same_name()
    {
        var name = await AddAsync();
        Assert.Equal(Picture.NameOf(Png()), name);
        Assert.Equal(name, await AddAsync());

        using var reader = _factory.ClientWithKey(ApiFactory.ReadKey);
        using var response = await reader.GetAsync($"api/pictures/{name}", Ct);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png(), await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task Only_admins_send_pictures_and_nobody_gets_one_without_a_key()
    {
        var name = await AddAsync();
        using var reader = _factory.ClientWithKey(ApiFactory.ReadKey);
        using var refused = await SendAsync(Png(1), reader);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        using var nobody = _factory.ClientWithKey(null);
        using var unknown = await nobody.GetAsync($"api/pictures/{name}", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
    }

    [Fact]
    public async Task Other_files_and_large_ones_are_refused()
    {
        using var svg = await SendAsync("<svg onload=alert(1)></svg>"u8.ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, svg.StatusCode);
        using var empty = await SendAsync([]);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using var large = await SendAsync([.. Png(), .. new byte[Picture.MaxBytes]]);
        Assert.False(large.IsSuccessStatusCode);
    }

    [Theory]
    [InlineData("nope.png")]
    [InlineData("0123456789abcdef0123456789abcdef.png")]
    [InlineData("..%2Fappsettings.json")]
    public async Task An_unknown_name_is_not_found(string name)
    {
        using var response = await _admin.GetAsync($"api/pictures/{name}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_text_with_a_picture_the_server_lacks_is_refused_also_on_an_edit()
    {
        using var refused = await SaveAsync("![Skåp](bilder/0123456789abcdef0123456789abcdef.png)");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("En bild i texten", (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());

        var id = await SaveOkAsync($"![Skåp](bilder/{await AddAsync()})");
        using var edit = await _admin.PutAsJsonAsync($"api/solutions/{id}",
            new { title = "Byt givare", content = "![](bilder/0123456789abcdef0123456789abcdef.png)", sortOrder = 10 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
    }

    [Fact]
    public async Task Twenty_pictures_are_fine_and_one_more_is_not()
    {
        var names = new List<string>();
        for (var i = 0; i <= Picture.MaxPerSolution; i++) names.Add(await AddAsync(i));
        static string Text(IEnumerable<string> names) => string.Join("\n\n", names.Select(n => $"![](bilder/{n})"));

        await SaveOkAsync(Text(names.Take(Picture.MaxPerSolution)));
        using var refused = await SaveAsync(Text(names));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task A_picture_is_erased_when_nothing_has_used_it_for_30_days()
    {
        var used = await AddAsync(1);
        var unused = await AddAsync(2);
        var id = await SaveOkAsync($"![](bilder/{used})");
        var now = DateTime.UtcNow;

        Assert.Equal(0, await CleanUpAsync(now));
        Assert.Equal(0, await CleanUpAsync(now.AddDays(29)));
        Assert.Equal(1, await CleanUpAsync(now.AddDays(31)));
        Assert.True(await IsKeptAsync(used));
        Assert.False(await IsKeptAsync(unused));

        // The days count from when the text stopped using it.
        (await _admin.DeleteAsync($"api/solutions/{id}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(0, await CleanUpAsync(now.AddDays(40)));
        Assert.Equal(0, await CleanUpAsync(now.AddDays(69)));
        Assert.Equal(1, await CleanUpAsync(now.AddDays(71)));
    }

    [Fact]
    public async Task A_picture_that_is_used_again_starts_over()
    {
        var name = await AddAsync();
        var now = DateTime.UtcNow;
        await CleanUpAsync(now);

        await SaveOkAsync($"![](bilder/{name})");

        Assert.Equal(0, await CleanUpAsync(now.AddDays(31)));
        Assert.True(await IsKeptAsync(name));
    }

    [Fact]
    public async Task Papperskorgen_and_a_waiting_forslag_keep_their_pictures()
    {
        var inBin = await AddAsync(1);
        var inSuggestion = await AddAsync(2);
        await SaveOkAsync($"![](bilder/{inBin})");
        var suggestion = await PostAsync("api/suggestions", new { kind = "New", alarmId = _alarm, title = "Ny", content = $"![](bilder/{inSuggestion})" });
        var now = DateTime.UtcNow;
        await CleanUpAsync(now);
        Assert.Equal(0, await CleanUpAsync(now.AddDays(31)));

        (await _admin.DeleteAsync($"api/equipment/{_unit}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(0, await CleanUpAsync(now.AddDays(31)));
        Assert.Equal(0, await CleanUpAsync(now.AddDays(62)));
        Assert.True(await IsKeptAsync(inBin));
        Assert.True(suggestion > 0 && await IsKeptAsync(inSuggestion));
    }

    [Fact]
    public void The_size_is_read_from_the_header()
    {
        Assert.Equal((1, 1), Picture.SizeOf(Png()));
        // A JPG with an APP0 block and then a frame of 640 x 480.
        byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xC0, 0, 17, 8, 0x01, 0xE0, 0x02, 0x80, 3];
        Assert.Equal((640, 480), Picture.SizeOf(jpg));
        Assert.EndsWith(".jpg", Picture.NameOf(jpg));
        // Cut off in the middle, at every length: never an exception.
        for (var i = 0; i < 15; i++) Assert.Null(Picture.SizeOf(jpg.AsSpan(0, i)));
        for (var i = 0; i < 24; i++) Assert.Null(Picture.SizeOf(Png().AsSpan(0, i)));
    }
}
