using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Larmcentralen.Api.Tests;

/// <summary>Kvitteringslarm (Alarm.IsAcknowledgeOnly): set by admins, kept by older apps, carried by /api/sync.</summary>
public sealed class AcknowledgeOnlyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record AlarmRow(int Id, bool IsAcknowledgeOnly);
    private record Snapshot(List<AlarmRow> Alarms);

    private static string Unique(string prefix) => $"{prefix} {Random.Shared.Next(100000, 999999)}";

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    private async Task<bool> SyncedFlagAsync(int alarmId)
    {
        using var reader = factory.ClientWithKey(ApiFactory.ReadKey);
        var snapshot = await reader.GetFromJsonAsync<Snapshot>("api/sync", Json, Ct);
        return snapshot!.Alarms.Single(a => a.Id == alarmId).IsAcknowledgeOnly;
    }

    [Fact]
    public async Task The_flag_is_set_changed_and_synced_and_an_older_app_that_does_not_send_it_keeps_it()
    {
        using var c = factory.ClientWithKey(ApiFactory.AdminKey);
        var area = await PostAsync(c, "api/areas", new { title = Unique("Avdelning") });
        var unit = await PostAsync(c, "api/equipment", new { title = Unique("T"), areaId = area });

        var plain = await PostAsync(c, "api/alarms", new { title = "Dörr öppen", severity = "Låg", equipmentId = unit });
        var ack = await PostAsync(c, "api/alarms", new { title = "Nödstopp", severity = "Kritisk", equipmentId = unit, isAcknowledgeOnly = true });
        Assert.False(await SyncedFlagAsync(plain));
        Assert.True(await SyncedFlagAsync(ack));
        Assert.True((await c.GetFromJsonAsync<AlarmRow>($"api/alarms/{ack}", Json, Ct))!.IsAcknowledgeOnly);

        // An app from before kvitteringslarm sends no flag: the saved value stays.
        using (var put = await c.PutAsJsonAsync($"api/alarms/{ack}", new { title = "Nödstopp intryckt", severity = "Kritisk", equipmentId = unit }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.True(await SyncedFlagAsync(ack));

        using (var put = await c.PutAsJsonAsync($"api/alarms/{ack}", new { title = "Nödstopp intryckt", severity = "Kritisk", equipmentId = unit, isAcknowledgeOnly = false }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.False(await SyncedFlagAsync(ack));
    }

    [Fact]
    public async Task An_explicit_null_on_create_is_an_ordinary_alarm()
    {
        using var c = factory.ClientWithKey(ApiFactory.AdminKey);
        var area = await PostAsync(c, "api/areas", new { title = Unique("Avdelning") });
        var unit = await PostAsync(c, "api/equipment", new { title = Unique("T"), areaId = area });
        var alarm = await PostAsync(c, "api/alarms", new { title = "Dörr", severity = "Låg", equipmentId = unit, isAcknowledgeOnly = (bool?)null });
        Assert.False(await SyncedFlagAsync(alarm));
    }
}
