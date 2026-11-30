using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Api.Realtime;
using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Storage;
using Larmcentralen.Client.Core.Sync;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// The live taps (LarmHub): the same keys as the REST API, "the data changed" after an admin write or an SMS that
/// added something, "an alarm came in" for every alarm SMS. And the app's LiveUpdates against the real API: it syncs
/// when it connects and when it is tapped, and refreshes Aviseringar when an alarm comes in.
/// The phone numbers are fictional.
/// </summary>
public sealed class LiveUpdatesTests : IClassFixture<ApiFactory>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private const string ElksNumber = "+46766860001";
    private const string Sender = "+46701110001";

    private record Created(int Id);

    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _appDbPath = Path.Combine(Path.GetTempPath(), $"larm-live-app-{Guid.NewGuid():N}.db");

    public LiveUpdatesTests(ApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(b => b.UseSetting("Elks:FetchIntervalSeconds", "0"));
        _factory.CreateClient().Dispose(); // starts the server
    }

    private TestServer Server => _factory.Server;

    private HttpClient Client(string? key)
    {
        var client = _factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    /// <summary>A bare hub connection, as the app makes it, but over the in-memory server.</summary>
    private HubConnection Hub(string? key) => new HubConnectionBuilder()
        .WithUrl(new Uri(Server.BaseAddress, "hubs/larm"), o => Configure(o, key))
        .Build();

    private void Configure(Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions o, string? key)
    {
        o.HttpMessageHandlerFactory = _ => Server.CreateHandler();
        o.Transports = HttpTransportType.LongPolling;
        if (key is not null) o.Headers["X-Api-Key"] = key;
    }

    private static string Unique(string prefix) => $"{prefix}{Random.Shared.Next(100000, 999999)}";

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    private async Task SetUpSmsAsync(HttpClient admin)
    {
        using var response = await admin.PutAsJsonAsync("api/settings/sms", new { elksNumber = ElksNumber, senderNumbers = new[] { Sender } }, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    /// <summary>A unit with a Hög alarm M206.6. Returns the unit's title.</summary>
    private static async Task<string> SeedUnitAsync(HttpClient admin)
    {
        var area = await PostAsync(admin, "api/areas", new { title = Unique("Live ") });
        var unit = Unique("L");
        var equipment = await PostAsync(admin, "api/equipment", new { title = unit, areaId = area });
        await PostAsync(admin, "api/alarms", new { title = "Ingen svarssignal tändbrännare", alarmCode = "M206.6", severity = "Hög", equipmentId = equipment });
        return unit;
    }

    private async Task SmsAsync(string message)
    {
        using var client = Client(null);
        using var response = await client.PostAsync($"api/webhooks/sms?secret={ApiFactory.WebhookSecret}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["from"] = Sender, ["to"] = ElksNumber, ["message"] = message, ["direction"] = "incoming", ["id"] = "s" + Guid.NewGuid().ToString("N"),
        }), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-key")]
    public async Task The_hub_turns_away_a_missing_or_wrong_key(string? key)
    {
        await using var hub = Hub(key);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task An_admin_write_taps_every_app_once_even_the_read_key()
    {
        await using var hub = Hub(ApiFactory.ReadKey);
        var taps = 0;
        var tapped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On(LarmHub.DataChanged, () =>
        {
            Interlocked.Increment(ref taps);
            tapped.TrySetResult();
        });
        await hub.StartAsync(Ct);

        // Three writes close together: merged into one tap.
        using var admin = Client(ApiFactory.AdminKey);
        await SeedUnitAsync(admin);

        await tapped.Task.WaitAsync(Wait, Ct);
        await Task.Delay(SignalRLiveNotifier.MergeWindow + TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(1, taps);
    }

    [Fact]
    public async Task A_read_or_a_refused_write_does_not_tap()
    {
        await using var hub = Hub(ApiFactory.ReadKey);
        var taps = 0;
        hub.On(LarmHub.DataChanged, () => Interlocked.Increment(ref taps));
        await hub.StartAsync(Ct);

        using var reader = Client(ApiFactory.ReadKey);
        using (var read = await reader.GetAsync("api/sync", Ct)) Assert.True(read.IsSuccessStatusCode);
        using (var refused = await reader.PostAsJsonAsync("api/areas", new { title = Unique("Nej ") }, Ct))
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using var admin = Client(ApiFactory.AdminKey);
        using (var bad = await admin.PostAsJsonAsync("api/alarms", new { title = "x", equipmentId = -1 }, Ct))
            Assert.False(bad.IsSuccessStatusCode);

        await Task.Delay(SignalRLiveNotifier.MergeWindow + TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(0, taps);
    }

    [Fact]
    public async Task An_alarm_sms_sends_the_alarm_at_once()
    {
        using var admin = Client(ApiFactory.AdminKey);
        await SetUpSmsAsync(admin);
        var unit = await SeedUnitAsync(admin);
        await Task.Delay(SignalRLiveNotifier.MergeWindow + TimeSpan.FromSeconds(1), Ct); // let the seeding's tap go by

        await using var hub = Hub(ApiFactory.ReadKey);
        var received = new TaskCompletionSource<AlarmEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dataTaps = 0;
        hub.On<AlarmEvent>(LarmHub.AlarmReceived, e => received.TrySetResult(e));
        hub.On(LarmHub.DataChanged, () => Interlocked.Increment(ref dataTaps));
        await hub.StartAsync(Ct);

        await SmsAsync($"06:56 / T10-T7 Line : {unit} : M206.6 Ingen svarssignal tändbrännare ytterlucka");

        var alarm = await received.Task.WaitAsync(Wait, Ct);
        Assert.Equal(unit, alarm.EquipmentTitle);
        Assert.Equal("M206.6", alarm.AlarmCode);
        Assert.Equal("Hög", alarm.Severity);
        Assert.True(alarm.Id > 0);
        // Nothing was added, so the knowledge base is the same: no sync needed.
        await Task.Delay(SignalRLiveNotifier.MergeWindow + TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(0, dataTaps);
    }

    [Fact]
    public async Task An_sms_that_adds_an_alarm_also_says_the_data_changed()
    {
        using var admin = Client(ApiFactory.AdminKey);
        await SetUpSmsAsync(admin);
        var unit = await SeedUnitAsync(admin);
        await Task.Delay(SignalRLiveNotifier.MergeWindow + TimeSpan.FromSeconds(1), Ct); // let the seeding's tap go by

        await using var hub = Hub(ApiFactory.ReadKey);
        var tapped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On(LarmHub.DataChanged, () => tapped.TrySetResult());
        await hub.StartAsync(Ct);

        // A code the unit doesn't have yet: the alarm is added from the SMS, not through a controller.
        await SmsAsync($"07:10 / T10-T7 Line : {unit} : M299.9 Ny larmtext");

        await tapped.Task.WaitAsync(Wait, Ct);
    }

    [Fact]
    public async Task The_app_syncs_when_it_connects_and_when_tapped_and_refreshes_aviseringar_on_an_alarm()
    {
        using var admin = Client(ApiFactory.AdminKey);
        await SetUpSmsAsync(admin);

        var http = Client(ApiFactory.ReadKey);
        var api = new LarmApiClient(http);
        var store = new LocalStore(_appDbPath);
        var kb = new KnowledgeBase(store, api, new AlwaysOnlineNetworkStatus(), NullLogger<KnowledgeBase>.Instance);
        var feed = new AlarmFeed(kb, api, store, NullLogger<AlarmFeed>.Instance);
        var options = new ApiClientOptions { BaseAddress = Server.BaseAddress, ApiKey = ApiFactory.ReadKey };
        await using (kb)
        using (feed)
        await using (var live = new LiveUpdates(kb, feed, options, NullLogger<LiveUpdates>.Instance, o => Configure(o, null)))
        {
            await kb.InitializeAsync(Ct);
            await feed.InitializeAsync(Ct);
            Assert.Null(kb.LastSyncedAt);

            live.Start();
            Assert.True(await live.WaitUntilConnectedAsync(Wait));
            Assert.True(await Until(() => kb.LastSyncedAt is not null), "no sync on connect");

            // An admin adds a unit elsewhere: the app has it without waiting for its 5-minute sync.
            var unit = await SeedUnitAsync(admin);
            Assert.True(await Until(() => kb.Index.Equipment.Any(e => e.Title == unit)), "the new unit never arrived");

            // An alarm SMS: Aviseringar has it at once.
            var heard = new TaskCompletionSource<AlarmEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            live.AlarmReceived += (_, e) => heard.TrySetResult(e);
            await SmsAsync($"06:56 / T10-T7 Line : {unit} : M206.6 Ingen svarssignal");
            Assert.Equal(unit, (await heard.Task.WaitAsync(Wait, Ct)).EquipmentTitle);
            Assert.True(await Until(() => feed.Events.Any(e => e.EquipmentTitle == unit)), "Aviseringar never got the alarm");
        }
    }

    private static async Task<bool> Until(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Wait;
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(50, Ct);
        return condition();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _appDbPath, _appDbPath + "-wal", _appDbPath + "-shm" })
            if (File.Exists(file)) File.Delete(file);
    }
}
