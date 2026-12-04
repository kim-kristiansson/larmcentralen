using System.Net;
using System.Net.Http.Json;
using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Storage;
using Larmcentralen.Client.Core.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>The pictures on this device: fetched after a sync, shown offline, sent before the text.</summary>
public sealed class PicturesTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] A = [0x89, 0x50, 0x4E, 0x47, 1], B = [0xFF, 0xD8, 0xFF, 2];
    private static readonly string NameA = PictureStore.NameOf(A)!, NameB = PictureStore.NameOf(B)!;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"larm-pictures-{Guid.NewGuid():N}");
    private readonly Server _server = new();
    private PictureStore _store = null!;
    private KnowledgeBase _kb = null!;
    private Pictures _pictures = null!;

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_folder);
        var api = new LarmApiClient(new HttpClient(_server) { BaseAddress = new Uri("https://api.test/") });
        _store = new PictureStore(Path.Combine(_folder, "bilder"));
        _kb = new KnowledgeBase(new LocalStore(Path.Combine(_folder, "larm.db")), api, new Network(), NullLogger<KnowledgeBase>.Instance);
        _pictures = new Pictures(_kb, api, _store, NullLogger<Pictures>.Instance);
        await _kb.InitializeAsync(Ct);
        _pictures.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _pictures.Dispose();
        await _kb.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task SyncAsync(string content)
    {
        _server.Content = content;
        await _kb.SyncAsync(Ct);
        await _pictures.Fetching;
    }

    [Fact]
    public async Task A_sync_fetches_what_is_missing_once_and_then_it_shows_offline()
    {
        _server.Pictures[NameA] = A;
        _server.Pictures[NameB] = B;
        await SyncAsync($"![Skåp](bilder/{NameA})\n\n![](bilder/{NameB})");
        await SyncAsync($"![Skåp](bilder/{NameA})\n\n![](bilder/{NameB}) Ny text");
        Assert.Equal(2, _server.Requests.Count(r => r.StartsWith("GET api/pictures/")));

        _server.Down = true;
        await _kb.SyncAsync(Ct);
        Assert.Equal(A, await _pictures.GetAsync(NameA, Ct));
        Assert.Equal(B, await _pictures.GetAsync(NameB, Ct));
    }

    [Fact]
    public async Task One_the_server_lacks_or_sends_damaged_does_not_stop_the_others()
    {
        _server.Pictures[NameA] = [0x89, 0x50, 0x4E, 0x47, 99];
        _server.Pictures[NameB] = B;
        await SyncAsync($"![](bilder/{NameA}) ![](bilder/{new string('0', 32)}.png) ![](bilder/{NameB})");

        Assert.False(_store.Has(NameA));
        Assert.True(_store.Has(NameB));
        Assert.Null(await _pictures.GetAsync(NameA, Ct));
    }

    [Fact]
    public async Task Only_new_pictures_are_sent_and_one_this_device_lacks_is_left_to_the_server()
    {
        await SyncAsync("Text");
        Assert.Equal(NameA, await _pictures.AddAsync(A, Ct));
        await _pictures.AddAsync(B, Ct);

        await _pictures.SendNewAsync($"![](bilder/{NameA}) ![](bilder/{NameB}) ![](bilder/{new string('0', 32)}.png)", $"![](bilder/{NameA})", Ct);

        Assert.Equal([NameB], _server.Pictures.Keys);
    }

    [Fact]
    public async Task A_picture_that_could_not_be_sent_stops_the_save()
    {
        await SyncAsync("Text");
        await _pictures.AddAsync(A, Ct);
        _server.Down = true;
        await Assert.ThrowsAnyAsync<Exception>(() => _pictures.SendNewAsync($"![](bilder/{NameA})", null, Ct));
    }

    [Fact]
    public async Task Unused_files_are_removed_after_30_days()
    {
        await _store.SaveAsync(A, Ct);
        await _store.SaveAsync(B, Ct);
        var used = new HashSet<string> { NameA };

        _store.RemoveUnused(used, DateTime.UtcNow.AddDays(29));
        Assert.True(_store.Has(NameB));
        _store.RemoveUnused(used, DateTime.UtcNow.AddDays(31));
        Assert.True(_store.Has(NameA));
        Assert.False(_store.Has(NameB));
    }

    [Theory]
    [InlineData("bilder/0123456789abcdef0123456789abcdef.png", true)]
    [InlineData("bilder/0123456789abcdef0123456789abcdef.svg", false)]
    [InlineData("bilder/../larm.db", false)]
    [InlineData("https://x.se/bilder/0123456789abcdef0123456789abcdef.png", false)]
    [InlineData("bilder/0123456789abcdef0123456789abcdef.png\n", false)]
    public void Only_our_own_addresses_are_pictures(string url, bool expected)
        => Assert.Equal(expected, PictureStore.NameInUrl(url) is not null);

    private sealed class Network : INetworkStatus
    {
        public bool HasNetwork => true;
        public event EventHandler? Changed { add { } remove { } }
    }

    private sealed class Server : HttpMessageHandler
    {
        public string Content { get; set; } = "";
        public bool Down { get; set; }
        public Dictionary<string, byte[]> Pictures { get; } = [];
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("down");
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            Requests.Add($"{request.Method} {path}");
            if (path == "api/pictures")
            {
                var content = await request.Content!.ReadAsByteArrayAsync(ct);
                Pictures[PictureStore.NameOf(content)!] = content;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (path.StartsWith("api/pictures/"))
                return Pictures.TryGetValue(path["api/pictures/".Length..], out var picture)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(picture) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);

            var snapshot = TestData.Snapshot();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(snapshot with { Solutions = [snapshot.Solutions[0] with { Content = Content }] })
            };
        }
    }
}
