using System.Net;
using System.Net.Http.Json;
using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Storage;
using Larmcentralen.Client.Core.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>
/// Aviseringar: the latest incoming alarms are fetched after a sync and on request, kept locally so the page works
/// offline. And the device's own choices (start page, notified priorities) stay on the device.
/// </summary>
public sealed class AlarmFeedTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime At = new(2026, 11, 28, 6, 56, 0, DateTimeKind.Utc);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"larm-feed-test-{Guid.NewGuid():N}.db");
    private readonly FakeHandler _handler = new();
    private readonly FakeNetwork _network = new();

    private static readonly List<AlarmEvent> Latest =
    [
        new(12, 101, At.AddMinutes(5), Severity.Critical, "T102", "M206.6", "Ingen svarssignal tändbrännare", "ytterlucka"),
        new(11, 103, At, Severity.Low, "W2", "M202.1", "Temperatur tvättbadets nivå låg", null),
    ];

    private (KnowledgeBase Kb, AlarmFeed Feed) Create()
    {
        var store = new LocalStore(_dbPath);
        var api = new LarmApiClient(new HttpClient(_handler) { BaseAddress = new Uri("https://api.test/") });
        var kb = new KnowledgeBase(store, api, _network, NullLogger<KnowledgeBase>.Instance);
        return (kb, new AlarmFeed(kb, api, store, NullLogger<AlarmFeed>.Instance));
    }

    private HttpResponseMessage Respond(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/api/alarm-events" => JsonResponse(new AlarmEventPage(Latest, 12)),
        "/api/me" => JsonResponse(new AccessInfo("User", false)),
        _ => JsonResponse(TestData.Snapshot())
    };

    [Fact]
    public async Task Refresh_asks_for_the_latest_and_keeps_them_newest_first_for_offline()
    {
        _handler.Respond = Respond;
        var (kb, feed) = Create();
        await using (kb)
        using (feed)
        {
            await kb.InitializeAsync(Ct);
            await feed.InitializeAsync(Ct);
            Assert.Empty(feed.Events);
            Assert.Null(feed.FetchedAt);

            Assert.True(await feed.RefreshAsync(Ct));

            Assert.Contains($"GET api/alarm-events?latest={AlarmFeed.Count}", _handler.Requests);
            Assert.Equal([12, 11], feed.Events.Select(e => e.Id));
            Assert.NotNull(feed.FetchedAt);
        }

        // Restart offline: the page shows what was kept, with Swedish text and UTC times unchanged.
        _network.HasNetwork = false;
        _handler.Respond = _ => throw new HttpRequestException("no network");
        var (offlineKb, offline) = Create();
        await using (offlineKb)
        using (offline)
        {
            await offlineKb.InitializeAsync(Ct);
            await offline.InitializeAsync(Ct);

            Assert.False(await offline.RefreshAsync(Ct));
            Assert.True(offline.LastRefreshFailed);
            Assert.Equal([12, 11], offline.Events.Select(e => e.Id));
            var first = offline.Events[0];
            Assert.Equal("Ingen svarssignal tändbrännare", first.Title);
            Assert.Equal(At.AddMinutes(5), first.ReceivedAt);
            Assert.Equal(DateTimeKind.Utc, first.ReceivedAt.Kind);
            Assert.NotNull(offline.FetchedAt);
        }
    }

    [Fact]
    public async Task A_sync_also_fetches_the_latest_alarm_events()
    {
        _handler.Respond = Respond;
        var (kb, feed) = Create();
        await using var _ = kb;
        using var __ = feed;
        await kb.InitializeAsync(Ct);
        await feed.InitializeAsync(Ct);

        Assert.True(await kb.SyncAsync(Ct));

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (feed.Events.Count == 0 && DateTime.UtcNow < deadline) await Task.Delay(20, Ct);
        Assert.Equal([12, 11], feed.Events.Select(e => e.Id));
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_old_list()
    {
        _handler.Respond = Respond;
        var (kb, feed) = Create();
        await using var _ = kb;
        using var __ = feed;
        await kb.InitializeAsync(Ct);
        await feed.InitializeAsync(Ct);
        await feed.RefreshAsync(Ct);

        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        Assert.False(await feed.RefreshAsync(Ct));

        Assert.True(feed.LastRefreshFailed);
        Assert.Equal(2, feed.Events.Count);
    }

    [Fact]
    public async Task Home_mode_and_notified_priorities_start_unset_and_are_kept_on_the_device()
    {
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        var prefs = new DevicePreferences(store);
        await prefs.InitializeAsync(Ct);
        Assert.Null(prefs.HomeMode);
        Assert.Empty(prefs.NotifySeverities);

        await prefs.SetHomeModeAsync(HomeMode.Alerts, Ct);
        await prefs.SetNotifySeveritiesAsync([Severity.High, "Okänd", Severity.Critical], Ct);

        var reloaded = new DevicePreferences(new LocalStore(_dbPath));
        await reloaded.InitializeAsync(Ct);
        Assert.Equal(HomeMode.Alerts, reloaded.HomeMode);
        Assert.Equal([Severity.High, Severity.Critical], reloaded.NotifySeverities.Order());
        Assert.Equal("Hög,Kritisk", await store.GetSettingAsync("NotifySeverities", Ct));

        await reloaded.SetNotifySeveritiesAsync([], Ct);
        Assert.Empty(reloaded.NotifySeverities);
    }

    [Fact]
    public async Task A_sync_leaves_the_kept_alarm_events_alone()
    {
        _handler.Respond = Respond;
        var store = new LocalStore(_dbPath);
        await store.InitializeAsync(Ct);
        await store.ReplaceAlarmEventsAsync(Latest, DateTimeOffset.UtcNow, Ct);

        await store.ReplaceAllAsync(TestData.Snapshot(), DateTimeOffset.UtcNow, Ct);

        Assert.Equal(2, (await store.LoadAlarmEventsAsync(Ct)).Events.Count);
    }

    private static HttpResponseMessage JsonResponse<T>(T value)
        => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            if (File.Exists(file)) File.Delete(file);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery.TrimStart('/')}");
            return Task.FromResult(Respond(request));
        }
    }

    private sealed class FakeNetwork : Sync.INetworkStatus
    {
        public bool HasNetwork { get; set; } = true;
        public event EventHandler? Changed { add { } remove { } }
    }
}
