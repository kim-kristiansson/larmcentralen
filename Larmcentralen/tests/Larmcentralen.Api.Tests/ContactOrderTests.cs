using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Application.Services;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// "Vem ringer man?": orders per avdelning (the default), unit and alarm; the most specific one with people wins.
/// Names and numbers are invented test data.
/// </summary>
public sealed class ContactOrderTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record Person(int ContactId, string Name, string RoleName, string Phone, string? Note);
    private record Source(string Scope, int ScopeId, string Title, List<Person> Contacts);
    private record Order(string Scope, int ScopeId, string Title, List<Person> Contacts, Source? Inherited);
    private record Resolved(string? Scope, int? ScopeId, string? Title, List<Person> Contacts);
    private record Usage(string Scope, int ScopeId, string Title, int Position, string? NextName, string? UnitTitle);
    private record Problem(string? Detail);

    private HttpClient Admin() => factory.ClientWithKey(ApiFactory.AdminKey);

    private static string Unique(string prefix) => $"{prefix} {Random.Shared.Next(100000, 999999)}";

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    /// <summary>An avdelning with one unit and one alarm on it, and three people (A, B, C) with a role.</summary>
    private sealed record Plant(int Area, int Unit, int Alarm, int A, int B, int C, string UnitTitle);

    private static async Task<Plant> PlantAsync(HttpClient c)
    {
        var area = await PostAsync(c, "api/areas", new { title = Unique("Avdelning") });
        var unitTitle = Unique("T");
        var unit = await PostAsync(c, "api/equipment", new { title = unitTitle, areaId = area });
        var alarm = await PostAsync(c, "api/alarms", new { title = "Temperatur för hög", severity = "Hög", equipmentId = unit });
        var role = await PostAsync(c, "api/contact-roles", new { name = Unique("Teamledare") });
        var phone = () => $"07000{Random.Shared.Next(10000, 99999)}";
        var a = await PostAsync(c, "api/contacts", new { name = Unique("Anna Exempel"), phone = phone(), roleId = role });
        var b = await PostAsync(c, "api/contacts", new { name = Unique("Erik Prov"), phone = phone(), roleId = role });
        var cc = await PostAsync(c, "api/contacts", new { name = Unique("Sara Test"), phone = phone(), roleId = role });
        return new Plant(area, unit, alarm, a, b, cc, unitTitle);
    }

    private static async Task<Order> SetAsync(HttpClient c, string scope, int id, params int[] contactIds)
    {
        using var response = await c.PutAsJsonAsync($"api/contact-orders/{scope}/{id}", new { contactIds }, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Order>(Json, Ct))!;
    }

    private static async Task<Order> GetAsync(HttpClient c, string scope, int id)
        => (await c.GetFromJsonAsync<Order>($"api/contact-orders/{scope}/{id}", Json, Ct))!;

    private static async Task<Resolved> ResolveAsync(HttpClient c, int alarmId)
        => (await c.GetFromJsonAsync<Resolved>($"api/contact-orders/alarms/{alarmId}/resolved", Json, Ct))!;

    private static int[] Ids(IEnumerable<Person> people) => people.Select(p => p.ContactId).ToArray();

    [Fact]
    public async Task An_avdelning_order_can_be_set_reordered_added_to_and_removed_from()
    {
        using var c = Admin();
        var p = await PlantAsync(c);

        var order = await SetAsync(c, "areas", p.Area, p.A, p.B);
        Assert.Equal([p.A, p.B], Ids(order.Contacts));
        Assert.Null(order.Inherited);

        order = await SetAsync(c, "areas", p.Area, p.B, p.A);
        Assert.Equal([p.B, p.A], Ids(order.Contacts));

        // "Kontakt för" ticked: last in the list; ticking again changes nothing.
        using (var add = await c.PostAsync($"api/contact-orders/areas/{p.Area}/contacts/{p.C}", null, Ct))
            Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        using (await c.PostAsync($"api/contact-orders/areas/{p.Area}/contacts/{p.C}", null, Ct)) { }
        Assert.Equal([p.B, p.A, p.C], Ids((await GetAsync(c, "areas", p.Area)).Contacts));

        // Unticked: the ones after move up.
        using (var remove = await c.DeleteAsync($"api/contact-orders/areas/{p.Area}/contacts/{p.B}", Ct))
            Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        Assert.Equal([p.A, p.C], Ids((await GetAsync(c, "areas", p.Area)).Contacts));
    }

    [Fact]
    public async Task A_person_twice_an_unknown_person_or_an_unknown_place_is_refused()
    {
        using var c = Admin();
        var p = await PlantAsync(c);

        using (var twice = await c.PutAsJsonAsync($"api/contact-orders/areas/{p.Area}", new { contactIds = new[] { p.A, p.A } }, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
            Assert.Equal("Samma person kan bara stå en gång i ordningen.", (await twice.Content.ReadFromJsonAsync<Problem>(Json, Ct))?.Detail);
        }
        using (var unknown = await c.PutAsJsonAsync($"api/contact-orders/areas/{p.Area}", new { contactIds = new[] { 999999 } }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        foreach (var url in new[] { "api/contact-orders/areas/999999", "api/contact-orders/equipment/999999", "api/contact-orders/alarms/999999" })
            using (var missing = await c.GetAsync(url, Ct))
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var other = await c.GetAsync($"api/contact-orders/units/{p.Unit}", Ct))
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task The_most_specific_order_with_people_wins_and_an_empty_one_falls_back()
    {
        using var c = Admin();
        var p = await PlantAsync(c);

        // Nothing anywhere: nobody, no scope.
        var resolved = await ResolveAsync(c, p.Alarm);
        Assert.Null(resolved.Scope);
        Assert.Empty(resolved.Contacts);

        await SetAsync(c, "areas", p.Area, p.A, p.B);
        resolved = await ResolveAsync(c, p.Alarm);
        Assert.Equal(("Area", p.Area), (resolved.Scope, resolved.ScopeId));
        Assert.Equal([p.A, p.B], Ids(resolved.Contacts));

        // The unit inherits the avdelning's order until it has its own.
        var unit = await GetAsync(c, "equipment", p.Unit);
        Assert.Empty(unit.Contacts);
        Assert.Equal(("Area", p.Area), (unit.Inherited!.Scope, unit.Inherited.ScopeId));
        Assert.Equal([p.A, p.B], Ids(unit.Inherited.Contacts));

        await SetAsync(c, "equipment", p.Unit, p.B);
        resolved = await ResolveAsync(c, p.Alarm);
        Assert.Equal(("Equipment", p.Unit, p.UnitTitle), (resolved.Scope, resolved.ScopeId, resolved.Title));
        Assert.Equal([p.B], Ids(resolved.Contacts));
        var alarm = await GetAsync(c, "alarms", p.Alarm);
        Assert.Equal(("Equipment", p.Unit), (alarm.Inherited!.Scope, alarm.Inherited.ScopeId));

        await SetAsync(c, "alarms", p.Alarm, p.C, p.A);
        resolved = await ResolveAsync(c, p.Alarm);
        Assert.Equal(("Alarm", p.Alarm), (resolved.Scope, resolved.ScopeId));
        Assert.Equal([p.C, p.A], Ids(resolved.Contacts));

        // Back to "Ärv": an empty list is no order of its own.
        await SetAsync(c, "alarms", p.Alarm);
        Assert.Equal("Equipment", (await ResolveAsync(c, p.Alarm)).Scope);
        await SetAsync(c, "equipment", p.Unit);
        Assert.Equal("Area", (await ResolveAsync(c, p.Alarm)).Scope);
        Assert.Equal(("Area", p.Area), ((await GetAsync(c, "alarms", p.Alarm)).Inherited!.Scope, p.Area));
    }

    [Fact]
    public async Task Usage_lists_every_place_and_removing_the_contact_takes_it_out_everywhere()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        await SetAsync(c, "areas", p.Area, p.A, p.B);
        await SetAsync(c, "equipment", p.Unit, p.C, p.A);
        await SetAsync(c, "alarms", p.Alarm, p.A);

        var usage = (await c.GetFromJsonAsync<List<Usage>>($"api/contact-orders/contacts/{p.A}", Json, Ct))!;
        Assert.Equal(["Area", "Equipment", "Alarm"], usage.Select(u => u.Scope));
        Assert.Equal([1, 2, 1], usage.Select(u => u.Position));
        // Who moves up when A goes: B in the avdelning; nobody after A on the unit or the alarm.
        var bName = (await GetAsync(c, "areas", p.Area)).Contacts.Single(x => x.ContactId == p.B).Name;
        Assert.Equal([bName, null, null], usage.Select(u => u.NextName));
        Assert.Equal(p.UnitTitle, usage[2].UnitTitle);

        using (var delete = await c.DeleteAsync($"api/contacts/{p.A}", Ct))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        Assert.Equal([p.B], Ids((await GetAsync(c, "areas", p.Area)).Contacts));
        Assert.Equal([p.C], Ids((await GetAsync(c, "equipment", p.Unit)).Contacts));
        // The alarm's own list is empty now, so it inherits the unit's again.
        var alarm = await GetAsync(c, "alarms", p.Alarm);
        Assert.Empty(alarm.Contacts);
        Assert.Equal("Equipment", alarm.Inherited!.Scope);
        Assert.Equal([p.C], Ids(alarm.Inherited.Contacts));
    }

    [Fact]
    public async Task Binning_keeps_the_order_for_a_restore_and_erasing_removes_it()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        await SetAsync(c, "equipment", p.Unit, p.A, p.B);
        await SetAsync(c, "alarms", p.Alarm, p.C);

        using var bin = await c.DeleteAsync($"api/equipment/{p.Unit}", Ct);
        var batch = (await bin.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
        using (var gone = await c.GetAsync($"api/contact-orders/equipment/{p.Unit}", Ct))
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        // A binned place is not listed as somewhere the person is called from.
        Assert.DoesNotContain((await c.GetFromJsonAsync<List<Usage>>($"api/contact-orders/contacts/{p.A}", Json, Ct))!, u => u.ScopeId == p.Unit);

        using (var restore = await c.PostAsync($"api/trash/{batch}/restore", null, Ct))
            Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal([p.A, p.B], Ids((await GetAsync(c, "equipment", p.Unit)).Contacts));
        Assert.Equal([p.C], Ids((await GetAsync(c, "alarms", p.Alarm)).Contacts));

        using var binAgain = await c.DeleteAsync($"api/equipment/{p.Unit}", Ct);
        var batchAgain = (await binAgain.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
        using (var erase = await c.DeleteAsync($"api/trash/{batchAgain}", Ct))
            Assert.Equal(HttpStatusCode.NoContent, erase.StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<Usage>>($"api/contact-orders/contacts/{p.A}", Json, Ct))!);
        Assert.Empty((await c.GetFromJsonAsync<List<Usage>>($"api/contact-orders/contacts/{p.C}", Json, Ct))!);
        // The contacts themselves stay.
        using (var still = await c.GetAsync($"api/contacts/{p.A}", Ct))
            Assert.Equal(HttpStatusCode.OK, still.StatusCode);
    }

    [Fact]
    public async Task Deleting_an_alarm_removes_its_own_order()
    {
        using var c = Admin();
        var p = await PlantAsync(c);
        await SetAsync(c, "alarms", p.Alarm, p.A);

        using (var delete = await c.DeleteAsync($"api/alarms/{p.Alarm}", Ct))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<Usage>>($"api/contact-orders/contacts/{p.A}", Json, Ct))!);
    }

    [Theory]
    [InlineData("GET", "api/contact-orders/areas/1")]
    [InlineData("PUT", "api/contact-orders/equipment/1")]
    [InlineData("POST", "api/contact-orders/areas/1/contacts/1")]
    [InlineData("DELETE", "api/contact-orders/alarms/1/contacts/1")]
    [InlineData("GET", "api/contact-orders/alarms/1/resolved")]
    [InlineData("GET", "api/contact-orders/contacts/1")]
    public async Task Read_key_can_neither_see_nor_change_orders(string method, string url)
    {
        using var client = factory.ClientWithKey(ApiFactory.ReadKey);
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "PUT") request.Content = JsonContent.Create(new { contactIds = new[] { 1 } });
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Resolution on its own, without a database.

    private static List<ContactOrderEntry> People(params string[] names)
        => names.Select((n, i) => new ContactOrderEntry
        {
            ContactId = i + 1, Position = i,
            Contact = new Contact { Id = i + 1, Name = n, Phone = "+46700000000", Role = new ContactRole { Name = "Roll" } }
        }).ToList();

    [Fact]
    public void Resolve_takes_the_alarm_then_the_unit_then_the_avdelning()
    {
        var resolved = ContactOrderService.Resolve(
        [
            (ContactScope.Alarm, 3, "M1", People("Larm-Anna")),
            (ContactScope.Equipment, 2, "T101", People("Enhet-Erik")),
            (ContactScope.Area, 1, "SQ", People("Avd-Sara")),
        ]);
        Assert.Equal(("Alarm", 3, "Larm-Anna"), (resolved.Scope, resolved.ScopeId, resolved.Contacts.Single().Name));

        resolved = ContactOrderService.Resolve(
        [
            (ContactScope.Alarm, 3, "M1", People()),
            (ContactScope.Equipment, 2, "T101", People("Enhet-Erik", "Enhet-Olle")),
            (ContactScope.Area, 1, "SQ", People("Avd-Sara")),
        ]);
        Assert.Equal("Equipment", resolved.Scope);
        Assert.Equal(["Enhet-Erik", "Enhet-Olle"], resolved.Contacts.Select(x => x.Name));

        resolved = ContactOrderService.Resolve(
        [
            (ContactScope.Alarm, 3, "M1", People()),
            (ContactScope.Equipment, 2, "T101", People()),
            (ContactScope.Area, 1, "SQ", People("Avd-Sara")),
        ]);
        Assert.Equal("Area", resolved.Scope);

        resolved = ContactOrderService.Resolve([(ContactScope.Alarm, 3, "M1", People()), (ContactScope.Area, 1, "SQ", People())]);
        Assert.Equal((null, 0), (resolved.Scope, resolved.Contacts.Count));
    }

    [Fact]
    public void Resolve_keeps_the_stored_order_by_position()
    {
        var entries = People("Först", "Andra", "Tredje");
        entries[0].Position = 2;
        entries[2].Position = 0;
        var resolved = ContactOrderService.Resolve([(ContactScope.Area, 1, "SQ", entries)]);
        Assert.Equal(["Tredje", "Andra", "Först"], resolved.Contacts.Select(x => x.Name));
    }

    [Fact]
    public async Task The_database_allows_exactly_one_place_per_row_and_a_person_once_per_order()
    {
        var path = Path.Combine(Path.GetTempPath(), $"larm-order-{Guid.NewGuid():N}.db");
        try
        {
            await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options))
            {
                await db.Database.MigrateAsync(Ct);
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO Areas (Id, Title, CreatedAt) VALUES (1, 'SQ', '2026-01-01 00:00:00');
                    INSERT INTO Equipment (Id, Title, AreaId, CreatedAt) VALUES (2, 'T101', 1, '2026-01-01 00:00:00');
                    INSERT INTO ContactRoles (Id, Name, CreatedAt) VALUES (1, 'Teamledare', '2026-01-01 00:00:00');
                    INSERT INTO Contacts (Id, Name, Phone, RoleId, CreatedAt) VALUES (1, 'Anna Exempel', '+46700000001', 1, '2026-01-01 00:00:00');
                    INSERT INTO ContactOrderEntries (ContactId, AreaId, Position) VALUES (1, 1, 0);
                    """, Ct);
                await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO ContactOrderEntries (ContactId, AreaId, EquipmentId, Position) VALUES (1, 1, 2, 0)", Ct));
                await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO ContactOrderEntries (ContactId, Position) VALUES (1, 0)", Ct));
                await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO ContactOrderEntries (ContactId, AreaId, Position) VALUES (1, 1, 1)", Ct));
                // The same person in the unit's order is another order, so it is fine.
                await db.Database.ExecuteSqlRawAsync("INSERT INTO ContactOrderEntries (ContactId, EquipmentId, Position) VALUES (1, 2, 0)", Ct);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
