using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Api.Services;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// Every alarm SMS that finds (or adds) an alarm leaves an event, which the apps list under Aviseringar and count
/// under Statistik. Events are kept a year. The test numbers are fictional.
/// </summary>
public sealed class AlarmEventTests : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string ElksNumber = "+46766860000";
    private const string Sender = "+46701110000";

    private record Created(int Id);
    private record Event(int Id, int AlarmId, DateTime ReceivedAt, string Severity, string EquipmentTitle, string AlarmCode,
        string Title, string? Description);
    private record Events(List<Event> Items, int LatestId);
    private record EventsWire(List<Event> Events, int LatestId);

    private sealed class FakeAlertSender : IAlertSmsSender
    {
        public ConcurrentQueue<string> Sent { get; } = new();

        public Task<bool> SendAsync(string message, CancellationToken ct = default)
        {
            Sent.Enqueue(message);
            return Task.FromResult(true);
        }
    }

    private readonly FakeAlertSender _alerts = new();
    private readonly WebApplicationFactory<Program> _factory;

    public AlarmEventTests(ApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Elks:FetchIntervalSeconds", "0");
            b.ConfigureTestServices(s => s.AddSingleton<IAlertSmsSender>(_alerts));
        });
    }

    private HttpClient Client(string? key)
    {
        var client = _factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    private static string Unique(string prefix) => $"{prefix}{Random.Shared.Next(100000, 999999)}";

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    /// <summary>The numbers, and a unit with a Hög alarm M206.6 (id returned) and a Låg alarm M200.0.</summary>
    private async Task<(string Unit, int HighAlarm)> SetUpAsync()
    {
        using var c = Client(ApiFactory.AdminKey);
        using var put = await c.PutAsJsonAsync("api/settings/sms", new { elksNumber = ElksNumber, senderNumbers = new[] { Sender } }, Ct);
        Assert.True(put.IsSuccessStatusCode);
        var area = await PostAsync(c, "api/areas", new { title = Unique("SQ ") });
        var unit = Unique("Q");
        var equipment = await PostAsync(c, "api/equipment", new { title = unit, areaId = area });
        var high = await PostAsync(c, "api/alarms", new { title = "Ingen svarssignal tändbrännare", alarmCode = "M206.6", severity = "Hög", equipmentId = equipment });
        await PostAsync(c, "api/alarms", new { title = "Batteribortfall PLC", alarmCode = "M200.0", severity = "Låg", equipmentId = equipment });
        return (unit, high);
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

    private async Task<Events> GetEventsAsync(int? after, string key = ApiFactory.ReadKey)
    {
        using var c = Client(key);
        var wire = (await c.GetFromJsonAsync<EventsWire>(after is null ? "api/alarm-events" : $"api/alarm-events?after={after}", Json, Ct))!;
        return new Events(wire.Events, wire.LatestId);
    }

    [Fact]
    public async Task An_alarm_SMS_leaves_an_event_with_the_alarm_as_it_was()
    {
        var (unit, high) = await SetUpAsync();
        var before = (await GetEventsAsync(null)).LatestId;

        await SmsAsync($"06:56 / T10-T7 Line : {unit} : m206.6 Ingen svarssignal tändbrännare ytterlucka");

        var events = await GetEventsAsync(before);
        var e = Assert.Single(events.Items);
        Assert.Equal(high, e.AlarmId);
        Assert.Equal("Hög", e.Severity);
        Assert.Equal(unit, e.EquipmentTitle);
        Assert.Equal("M206.6", e.AlarmCode);
        Assert.Equal("Ingen svarssignal tändbrännare", e.Title);
        Assert.Equal("Ingen svarssignal tändbrännare ytterlucka", e.Description);
        Assert.Equal(e.Id, events.LatestId);
        Assert.True(DateTime.UtcNow - e.ReceivedAt < TimeSpan.FromMinutes(1));
        // The alert SMS still goes out as before.
        Assert.Single(_alerts.Sent);
    }

    [Fact]
    public async Task Minor_and_new_alarms_leave_events_too_but_an_SMS_that_is_not_an_alarm_does_not()
    {
        var (unit, _) = await SetUpAsync();
        var before = (await GetEventsAsync(null)).LatestId;

        await SmsAsync($"07:01 / T10-T7 Line : {unit} : M200.0 Batteribortfall PLC");
        await SmsAsync($"07:02 / T10-T7 Line : {unit} : M999.9 Något nytt");
        await SmsAsync("Test från OCSS");

        var events = (await GetEventsAsync(before)).Items;
        Assert.Equal(["M200.0", "M999.9"], events.Select(e => e.AlarmCode));
        Assert.Equal(["Låg", "Låg"], events.Select(e => e.Severity));
    }

    [Fact]
    public async Task After_gives_only_newer_events_oldest_first_and_no_after_gives_only_the_latest_id()
    {
        var (unit, _) = await SetUpAsync();
        var before = (await GetEventsAsync(null)).LatestId;
        await SmsAsync($"06:56 / T10-T7 Line : {unit} : M206.6 Första");
        await SmsAsync($"06:57 / T10-T7 Line : {unit} : M200.0 Andra");
        var both = (await GetEventsAsync(before)).Items;
        Assert.Equal(2, both.Count);
        Assert.True(both[0].Id < both[1].Id);

        var newer = await GetEventsAsync(both[0].Id);
        Assert.Equal([both[1].Id], newer.Items.Select(e => e.Id));

        var none = await GetEventsAsync(both[1].Id);
        Assert.Empty(none.Items);
        Assert.Equal(both[1].Id, none.LatestId);

        // A new app gets no backlog, only where to start from.
        var fresh = await GetEventsAsync(null);
        Assert.Empty(fresh.Items);
        Assert.Equal(both[1].Id, fresh.LatestId);
    }

    private async Task<int> RecordAsync(int alarmId, string unit, string title, DateTime at)
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IAlarmEventService>();
        await service.RecordAsync(alarmId, "Hög", unit, "M206.6", title, null, at);
        return (await service.GetAsync(null)).LatestId;
    }

    [Fact]
    public async Task Events_are_kept_a_year_and_older_ones_are_pruned_when_one_is_added()
    {
        var (unit, high) = await SetUpAsync();
        var tooOld = await RecordAsync(high, unit, "Över ett år", DateTime.UtcNow - AlarmEvent.KeptFor - TimeSpan.FromHours(1));
        var kept = await RecordAsync(high, unit, "Nästan ett år", DateTime.UtcNow - AlarmEvent.KeptFor + TimeSpan.FromHours(1));
        Assert.Contains(tooOld, (await GetEventsAsync(tooOld - 1)).Items.Select(e => e.Id));

        await SmsAsync($"06:56 / T10-T7 Line : {unit} : M206.6 Nytt");

        var left = (await GetEventsAsync(tooOld - 1)).Items.Select(e => e.Id).ToList();
        Assert.DoesNotContain(tooOld, left);
        Assert.Contains(kept, left);
        Assert.Contains(left, id => id > kept);
    }

    [Fact]
    public async Task Latest_gives_the_newest_first_and_at_most_100()
    {
        var (unit, high) = await SetUpAsync();
        var ids = new List<int>();
        for (var i = 0; i < 3; i++)
            ids.Add(await RecordAsync(high, unit, $"Nummer {i}", DateTime.UtcNow));

        var three = await GetLatestAsync(3);
        Assert.Equal(ids.AsEnumerable().Reverse(), three.Items.Select(e => e.Id));
        Assert.Equal(ids[^1], three.LatestId);
        Assert.Equal("Nummer 2", three.Items[0].Title);

        for (var i = 0; i < 100; i++) await RecordAsync(high, unit, $"Fler {i}", DateTime.UtcNow);
        Assert.Equal(100, (await GetLatestAsync(500)).Items.Count);
    }

    [Fact]
    public async Task After_and_latest_together_are_refused()
    {
        using var reader = Client(ApiFactory.ReadKey);

        using var response = await reader.GetAsync("api/alarm-events?after=0&latest=5", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<Events> GetLatestAsync(int count)
    {
        using var c = Client(ApiFactory.ReadKey);
        var wire = (await c.GetFromJsonAsync<EventsWire>($"api/alarm-events?latest={count}", Json, Ct))!;
        return new Events(wire.Events, wire.LatestId);
    }

    [Fact]
    public async Task The_read_key_may_read_events_but_no_key_may_not()
    {
        using var reader = Client(ApiFactory.ReadKey);
        using var anonymous = Client(null);

        using var read = await reader.GetAsync("api/alarm-events?after=0", Ct);
        using var refused = await anonymous.GetAsync("api/alarm-events", Ct);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
