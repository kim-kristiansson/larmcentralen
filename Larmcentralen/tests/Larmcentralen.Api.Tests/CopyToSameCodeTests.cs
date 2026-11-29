using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// One-time copies from an alarm to the same code on other units of the same type: "Ändra även på" in Redigera larm,
/// and "Använd samma ordning på andra …" for "Vem ringer man?". Names and numbers are invented test data.
/// </summary>
public sealed class CopyToSameCodeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record Alarm(int Id, string Title, string? AlarmCode, int? AlarmCodeId, string Severity, string? Description,
        int EquipmentId, DateTime? UpdatedAt, bool IsAcknowledgeOnly);
    private record Person(int ContactId, string Name);
    private record Order(string Scope, int ScopeId, List<Person> Contacts);
    private record Problem(string? Detail);

    private HttpClient Admin() => factory.ClientWithKey(ApiFactory.AdminKey);

    private static string Unique(string prefix) => $"{prefix} {Random.Shared.Next(100000, 999999)}";
    private static string NewCode() => $"C{Random.Shared.Next(100000, 999999)}.{Random.Shared.Next(0, 8)}";

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    /// <summary>
    /// Härdugnar T101–T103 with the same code (each its own text), a Tvätt W1 with that code too, an "Övrigt" unit X1 with
    /// it, and on T101 an alarm with another code.
    /// </summary>
    private sealed record Plant(string Code, int T101, int T102, int T103, int Washer, int Other, int OtherCode, int T103Unit);

    private static async Task<Plant> PlantAsync(HttpClient c)
    {
        var area = await PostAsync(c, "api/areas", new { title = Unique("Avdelning") });
        var unit = (string title, string? type) => PostAsync(c, "api/equipment", new { title, areaId = area, equipmentType = type });
        var t101 = await unit("T101", "Härdugn");
        var t102 = await unit("T102", "Härdugn");
        var t103 = await unit("T103", "Härdugn");
        var w1 = await unit("W1", "Tvätt");
        var x1 = await unit("X1", null);
        var code = NewCode();
        var alarm = (string title, int equipmentId, string severity, string? description, bool ack, string? alarmCode) =>
            PostAsync(c, "api/alarms", new { title, alarmCode, severity, description, equipmentId, isAcknowledgeOnly = ack });
        return new Plant(code,
            await alarm("Temperatur för hög", t101, "Hög", "Gammal", false, code),
            await alarm("Temp. hög zon 1", t102, "Hög", "Egen T102", false, code),
            await alarm("Övertemperatur", t103, "Medel", null, false, code),
            await alarm("Tvätt temp", w1, "Låg", null, false, code),
            await alarm("Övrigt temp", x1, "Låg", null, false, code),
            await alarm("Annat fel", t101, "Låg", null, false, NewCode()),
            t103);
    }

    private static async Task<Alarm> GetAsync(HttpClient c, int id)
        => (await c.GetFromJsonAsync<Alarm>($"api/alarms/{id}", Json, Ct))!;

    private static Task<HttpResponseMessage> CopyAsync(HttpClient c, int source, object body)
        => c.PostAsJsonAsync($"api/alarms/{source}/copy-to", body, Ct);

    [Fact]
    public async Task Only_the_given_fields_are_copied_and_the_text_and_code_stay()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        var before = await GetAsync(c, p.T102);

        using (var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T102, p.T103 }, severity = "Kritisk" }))
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var t102 = await GetAsync(c, p.T102);
        var t103 = await GetAsync(c, p.T103);
        Assert.Equal(("Kritisk", "Kritisk"), (t102.Severity, t103.Severity));
        // Not given: left alone. Never copied: text, code, unit.
        Assert.Equal("Egen T102", t102.Description);
        Assert.False(t102.IsAcknowledgeOnly);
        Assert.Equal(("Temp. hög zon 1", before.AlarmCodeId, before.EquipmentId), (t102.Title, t102.AlarmCodeId, t102.EquipmentId));
        Assert.Equal("Övertemperatur", t103.Title);
        Assert.NotNull(t102.UpdatedAt);
        // The source itself is not touched by the copy.
        Assert.Equal("Hög", (await GetAsync(c, p.T101)).Severity);

        // Kvitteringslarm and a cleared description (CopyDescription), severity left as it is.
        using (var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T102 }, isAcknowledgeOnly = true, copyDescription = true, description = (string?)null }))
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        t102 = await GetAsync(c, p.T102);
        Assert.True(t102.IsAcknowledgeOnly);
        Assert.Null(t102.Description);
        Assert.Equal("Kritisk", t102.Severity);

        using (var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T103 }, copyDescription = true, description = " Ny beskrivning " }))
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Ny beskrivning", (await GetAsync(c, p.T103)).Description);
    }

    [Fact]
    public async Task Another_type_another_code_Ovrigt_or_a_missing_target_rejects_the_whole_copy()
    {
        using var c = Admin();
        var p = await PlantAsync(c);

        foreach (var bad in new[] { p.Washer, p.Other, p.OtherCode, 999999, p.T101 })
        {
            using var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T102, bad }, severity = "Kritisk" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
        // Nothing was copied, not even to the good target.
        Assert.Equal("Hög", (await GetAsync(c, p.T102)).Severity);
        Assert.Equal("Låg", (await GetAsync(c, p.Washer)).Severity);

        // An Övrigt alarm is never a source either, and nothing given is refused.
        using (var r = await CopyAsync(c, p.Other, new { alarmIds = new[] { p.T102 }, severity = "Kritisk" }))
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using (var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T102 } }))
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using (var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T102 }, severity = "Jättehög" }))
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using (var r = await CopyAsync(c, 999999, new { alarmIds = new[] { p.T102 }, severity = "Kritisk" }))
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task A_target_in_the_bin_is_refused()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        using (var bin = await c.DeleteAsync($"api/equipment/{p.T103Unit}", Ct))
            Assert.True(bin.IsSuccessStatusCode);

        using var r = await CopyAsync(c, p.T101, new { alarmIds = new[] { p.T102, p.T103 }, severity = "Kritisk" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Hög", (await GetAsync(c, p.T102)).Severity);
    }

    [Fact]
    public async Task A_read_only_key_may_not_copy()
    {
        using var admin = Admin();
        var p = await PlantAsync(admin);
        using var reader = factory.ClientWithKey(ApiFactory.ReadKey);

        using (var r = await CopyAsync(reader, p.T101, new { alarmIds = new[] { p.T102 }, severity = "Kritisk" }))
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        using (var r = await reader.PostAsJsonAsync($"api/contact-orders/alarms/{p.T101}/copy-to", new { alarmIds = new[] { p.T102 } }, Ct))
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("Hög", (await GetAsync(admin, p.T102)).Severity);
    }

    // "Vem ringer man?"

    private static async Task<int[]> PeopleAsync(HttpClient c)
    {
        var role = await PostAsync(c, "api/contact-roles", new { name = Unique("Jour") });
        var phone = () => $"07000{Random.Shared.Next(10000, 99999)}";
        return
        [
            await PostAsync(c, "api/contacts", new { name = Unique("Anna Exempel"), phone = phone(), roleId = role }),
            await PostAsync(c, "api/contacts", new { name = Unique("Erik Prov"), phone = phone(), roleId = role }),
            await PostAsync(c, "api/contacts", new { name = Unique("Sara Test"), phone = phone(), roleId = role }),
        ];
    }

    private static async Task SetOrderAsync(HttpClient c, int alarmId, params int[] contactIds)
    {
        using var r = await c.PutAsJsonAsync($"api/contact-orders/alarms/{alarmId}", new { contactIds }, Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    private static async Task<int[]> OrderAsync(HttpClient c, int alarmId)
        => (await c.GetFromJsonAsync<Order>($"api/contact-orders/alarms/{alarmId}", Json, Ct))!.Contacts.Select(p => p.ContactId).ToArray();

    private static Task<HttpResponseMessage> CopyOrderAsync(HttpClient c, int source, params int[] alarmIds)
        => c.PostAsJsonAsync($"api/contact-orders/alarms/{source}/copy-to", new { alarmIds }, Ct);

    [Fact]
    public async Task The_alarm_order_is_copied_and_replaces_the_targets_own()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        var people = await PeopleAsync(c);
        var (a, b, s) = (people[0], people[1], people[2]);

        await SetOrderAsync(c, p.T101, b, a);
        await SetOrderAsync(c, p.T103, s);

        using (var r = await CopyOrderAsync(c, p.T101, p.T102, p.T103))
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal([b, a], await OrderAsync(c, p.T102));
        Assert.Equal([b, a], await OrderAsync(c, p.T103));
        Assert.Equal([b, a], await OrderAsync(c, p.T101));
    }

    [Fact]
    public async Task An_order_copy_needs_an_own_order_and_valid_targets()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        var people = await PeopleAsync(c);
        await SetOrderAsync(c, p.T102, people[2]);

        // Nothing of its own to copy (it inherits).
        using (var r = await CopyOrderAsync(c, p.T101, p.T102))
        {
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("ingen egen ordning", (await r.Content.ReadFromJsonAsync<Problem>(Json, Ct))?.Detail);
        }

        await SetOrderAsync(c, p.T101, people[0], people[1]);
        foreach (var bad in new[] { p.Washer, p.Other, p.OtherCode, 999999, p.T101 })
            using (var r = await CopyOrderAsync(c, p.T101, p.T103, bad))
                Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using (var r = await CopyOrderAsync(c, p.T101))
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

        // Nothing was copied anywhere.
        Assert.Empty(await OrderAsync(c, p.T103));
        Assert.Equal([people[2]], await OrderAsync(c, p.T102));
        Assert.Empty(await OrderAsync(c, p.Washer));
    }
}
