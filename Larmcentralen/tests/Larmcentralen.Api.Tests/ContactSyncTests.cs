using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Application.Services;
using Larmcentralen.Domain.Entities;
using AppModels = Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// Contacts reach every app through /api/sync (operators need "Ring" offline), and the app's offline rule for who to
/// call gives the same answer as the server's. Names and numbers are invented.
/// </summary>
public sealed class ContactSyncTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record SyncContact(int Id, string Name, string Phone, int RoleId, string RoleName, string? Note);
    private record SyncOrder(int ContactId, int? AreaId, int? EquipmentId, int? AlarmId, int Position);
    private record Snapshot(List<SyncContact>? Contacts, List<SyncOrder>? ContactOrders);

    private static string Unique(string prefix) => $"{prefix} {Random.Shared.Next(100000, 999999)}";

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    [Fact]
    public async Task The_read_key_gets_contacts_and_orders_in_the_sync_but_still_cannot_use_the_contact_api()
    {
        using var admin = factory.ClientWithKey(ApiFactory.AdminKey);
        var area = await PostAsync(admin, "api/areas", new { title = Unique("Avdelning") });
        var unit = await PostAsync(admin, "api/equipment", new { title = Unique("T"), areaId = area });
        var binned = await PostAsync(admin, "api/equipment", new { title = Unique("T"), areaId = area });
        var role = await PostAsync(admin, "api/contact-roles", new { name = Unique("Teamledare") });
        var anna = await PostAsync(admin, "api/contacts", new { name = Unique("Anna Exempel"), phone = $"07000{Random.Shared.Next(10000, 99999)}", roleId = role, note = "vardagar 07–16" });
        var erik = await PostAsync(admin, "api/contacts", new { name = Unique("Erik Prov"), phone = $"07000{Random.Shared.Next(10000, 99999)}", roleId = role });
        using (await admin.PutAsJsonAsync($"api/contact-orders/areas/{area}", new { contactIds = new[] { erik, anna } }, Ct)) { }
        using (await admin.PutAsJsonAsync($"api/contact-orders/equipment/{binned}", new { contactIds = new[] { anna } }, Ct)) { }
        using (await admin.DeleteAsync($"api/equipment/{binned}", Ct)) { }

        using var reader = factory.ClientWithKey(ApiFactory.ReadKey);
        var snapshot = (await reader.GetFromJsonAsync<Snapshot>("api/sync", Json, Ct))!;

        var synced = snapshot.Contacts!.Single(c => c.Id == anna);
        Assert.Equal(("vardagar 07–16", true), (synced.Note, synced.Phone.StartsWith("+46", StringComparison.Ordinal)));
        Assert.False(string.IsNullOrEmpty(synced.RoleName));
        Assert.Equal([(erik, 0), (anna, 1)], snapshot.ContactOrders!.Where(o => o.AreaId == area).OrderBy(o => o.Position).Select(o => (o.ContactId, o.Position)));
        // The binned unit's order stays on the server for a restore, but no app gets it.
        Assert.DoesNotContain(snapshot.ContactOrders!, o => o.EquipmentId == binned);
        Assert.DoesNotContain(snapshot.ContactOrders!, o => o.EquipmentId == unit);

        using var contacts = await reader.GetAsync("api/contacts", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, contacts.StatusCode);
    }

    // The same cases through the server's rule (ContactOrderService.Resolve) and the app's (ContactResolver.Resolve).

    public static TheoryData<string, int[], int[], int[], int[]> Cases => new()
    {
        // case, alarm order, unit order, avdelning order, expected contact ids
        { "alarm wins", [3, 1], [2], [1, 2], [3, 1] },
        { "unit when the alarm has none", [], [2, 3], [1], [2, 3] },
        { "avdelning when neither has", [], [], [1, 2, 3], [1, 2, 3] },
        { "nobody anywhere", [], [], [], [] },
        { "alarm over avdelning without unit", [2], [], [1], [2] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_app_and_the_server_pick_the_same_people_in_the_same_order(string name, int[] alarm, int[] unit, int[] area, int[] expected)
    {
        _ = name;
        const int alarmId = 30, unitId = 20, areaId = 10;
        var people = new[] { 1, 2, 3 }.ToDictionary(id => id, id => new Contact
        {
            Id = id, Name = $"Person {id}", Phone = $"+4670000000{id}", Role = new ContactRole { Name = "Roll" }
        });

        List<ContactOrderEntry> Server(int[] ids, Func<int, int, ContactOrderEntry> make)
            => ids.Select((id, i) => { var e = make(id, i); e.Contact = people[id]; return e; }).ToList();
        var server = ContactOrderService.Resolve(
        [
            (ContactScope.Alarm, alarmId, "Larm", Server(alarm, (id, i) => ContactOrderEntry.For(ContactScope.Alarm, alarmId, id, i))),
            (ContactScope.Equipment, unitId, "T101", Server(unit, (id, i) => ContactOrderEntry.For(ContactScope.Equipment, unitId, id, i))),
            (ContactScope.Area, areaId, "SQ", Server(area, (id, i) => ContactOrderEntry.For(ContactScope.Area, areaId, id, i))),
        ]);

        // The app gets the rows as the sync sends them, in no particular order.
        var entries = alarm.Select((id, i) => new AppModels.ContactOrderEntry(id, null, null, alarmId, i))
            .Concat(unit.Select((id, i) => new AppModels.ContactOrderEntry(id, null, unitId, null, i)))
            .Concat(area.Select((id, i) => new AppModels.ContactOrderEntry(id, areaId, null, null, i)))
            .Reverse()
            .ToList();
        var contacts = people.Values.ToDictionary(p => p.Id, p => new AppModels.Contact(p.Id, p.Name, p.Phone, 1, "Roll", null));
        var app = AppModels.ContactResolver.Resolve(alarmId, unitId, areaId, entries, contacts);

        Assert.Equal(expected, server.Contacts.Select(c => c.ContactId));
        Assert.Equal(expected, app.Select(c => c.Id));
    }
}
