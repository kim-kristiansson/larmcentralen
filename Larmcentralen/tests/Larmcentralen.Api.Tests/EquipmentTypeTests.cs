using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// Unit types (Enhetstyper): the seeded list, the letter rules that pick a new unit's type, renaming and removing a
/// type, the built-in Övrigt, admin-only writes and the sync. The test numbers are fictional.
/// </summary>
public sealed class EquipmentTypeTests : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record Problem(string? Detail);
    private record TypeRow(int Id, string Name, string? PluralName, string? Prefix, int UnitCount, bool IsBuiltIn);
    private record Unit(int Id, string Title, string? EquipmentType, int AreaId);
    private record SyncType(int Id, string Name, string? PluralName, string? Prefix);
    private record SyncUnit(int Id, string Title, string? EquipmentType);
    private record Snapshot(List<SyncUnit> Equipment, List<SyncType>? EquipmentTypes);
    private record Area(int Id, string Title);
    private record Deleted(int MovedUnits);

    private readonly WebApplicationFactory<Program> _factory;

    public EquipmentTypeTests(ApiFactory factory)
    {
        // No fetching from 46elks in the background.
        _factory = factory.WithWebHostBuilder(b => b.UseSetting("Elks:FetchIntervalSeconds", "0"));
    }

    private HttpClient Client(string? key)
    {
        var client = _factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    private HttpClient Admin() => Client(ApiFactory.AdminKey);

    private static string Unique(string prefix) => $"{prefix}{Random.Shared.Next(100000, 999999)}";

    /// <summary>A prefix no other test uses: letters only.</summary>
    private static string UniqueLetters(string start)
        => start + new string(Enumerable.Range(0, 5).Select(_ => (char)('A' + Random.Shared.Next(26))).ToArray());

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    private static async Task<List<TypeRow>> TypesAsync(HttpClient c)
        => (await c.GetFromJsonAsync<List<TypeRow>>("api/equipment-types", Json, Ct))!;

    private static async Task<Unit> UnitAsync(HttpClient c, int id)
        => (await c.GetFromJsonAsync<Unit>($"api/equipment/{id}", Json, Ct))!;

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<Problem>(Json, Ct))?.Detail;

    private static async Task<int> AreaAsync(HttpClient c) => await PostAsync(c, "api/areas", new { title = Unique("Avdelning ") });

    [Fact]
    public async Task The_migration_seeds_the_plant_types_with_their_letters_and_Övrigt_last()
    {
        using var c = Admin();
        var types = await TypesAsync(c);

        Assert.Contains(types, t => t is { Name: "Härdugn", PluralName: "härdugnar", Prefix: "T", IsBuiltIn: false });
        Assert.Contains(types, t => t is { Name: "Anlöpningsugn", PluralName: "anlöpningsugnar", Prefix: "A" });
        Assert.Contains(types, t => t is { Name: "Tvätt", PluralName: "tvättar", Prefix: "W" });
        var other = types[^1];
        Assert.Equal(("Övrigt", null, true), (other.Name, other.Prefix, other.IsBuiltIn));
    }

    [Theory]
    [InlineData("T105", "Härdugn")]
    [InlineData("t106", "Härdugn")]
    [InlineData("A11", "Anlöpningsugn")]
    [InlineData("W4", "Tvätt")]
    [InlineData("TELEALARM", "Övrigt")]
    [InlineData("MAIN", "Övrigt")]
    [InlineData("Unilader", "Övrigt")]
    [InlineData("N1", "Övrigt")]
    [InlineData("TA12", "Övrigt")]
    [InlineData("12T", "Övrigt")]
    public async Task A_new_unit_without_a_type_gets_it_from_the_letter_rules(string title, string expected)
    {
        using var c = Admin();
        var area = await AreaAsync(c);
        var id = await PostAsync(c, "api/equipment", new { title, areaId = area });
        Assert.Equal(expected, (await UnitAsync(c, id)).EquipmentType);
    }

    [Fact]
    public async Task A_rule_for_more_letters_matches_only_those_letters()
    {
        using var c = Admin();
        var prefix = UniqueLetters("T");
        var name = Unique("Torn ");
        await PostAsync(c, "api/equipment-types", new { name, prefix = prefix.ToLowerInvariant() });
        Assert.Equal(prefix, (await TypesAsync(c)).Single(t => t.Name == name).Prefix);

        var area = await AreaAsync(c);
        var longer = await PostAsync(c, "api/equipment", new { title = $"{prefix}12", areaId = area });
        var shorter = await PostAsync(c, "api/equipment", new { title = "T12", areaId = area });
        Assert.Equal(name, (await UnitAsync(c, longer)).EquipmentType);
        Assert.Equal("Härdugn", (await UnitAsync(c, shorter)).EquipmentType);
    }

    [Fact]
    public async Task A_type_that_is_given_wins_over_the_rules_and_must_exist()
    {
        using var c = Admin();
        var area = await AreaAsync(c);
        var id = await PostAsync(c, "api/equipment", new { title = "T107", areaId = area, equipmentType = "tvätt" });
        Assert.Equal("Tvätt", (await UnitAsync(c, id)).EquipmentType);

        using var unknown = await c.PostAsJsonAsync("api/equipment", new { title = "T108", areaId = area, equipmentType = "Raket" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Contains("Enhetstyper", await DetailAsync(unknown));
    }

    [Fact]
    public async Task Changing_the_designation_or_a_rule_never_changes_the_type_of_an_existing_unit()
    {
        using var c = Admin();
        var area = await AreaAsync(c);
        var id = await PostAsync(c, "api/equipment", new { title = "T109", areaId = area });

        using (var put = await c.PutAsJsonAsync($"api/equipment/{id}", new { title = "W109", areaId = area }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.Equal("Härdugn", (await UnitAsync(c, id)).EquipmentType);

        // An empty type makes it Övrigt.
        using (var put = await c.PutAsJsonAsync($"api/equipment/{id}", new { title = "W109", areaId = area, equipmentType = "" }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.Equal("Övrigt", (await UnitAsync(c, id)).EquipmentType);
    }

    [Fact]
    public async Task Renaming_a_type_renames_it_on_its_units()
    {
        using var c = Admin();
        var prefix = UniqueLetters("R");
        var name = Unique("Robot ");
        var typeId = await PostAsync(c, "api/equipment-types", new { name, pluralName = "robotar", prefix });
        var area = await AreaAsync(c);
        var first = await PostAsync(c, "api/equipment", new { title = $"{prefix}1", areaId = area });
        var second = await PostAsync(c, "api/equipment", new { title = $"{prefix}2", areaId = area });
        Assert.Equal(2, (await TypesAsync(c)).Single(t => t.Id == typeId).UnitCount);

        var renamed = Unique("Robotarm ");
        using (var put = await c.PutAsJsonAsync($"api/equipment-types/{typeId}", new { name = renamed, pluralName = "robotarmar", prefix }, Ct))
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        Assert.Equal(renamed, (await UnitAsync(c, first)).EquipmentType);
        Assert.Equal(renamed, (await UnitAsync(c, second)).EquipmentType);
        var row = (await TypesAsync(c)).Single(t => t.Id == typeId);
        Assert.Equal((renamed, "robotarmar", 2), (row.Name, row.PluralName, row.UnitCount));
    }

    [Fact]
    public async Task Removing_a_type_moves_its_units_to_Övrigt()
    {
        using var c = Admin();
        var prefix = UniqueLetters("K");
        var typeId = await PostAsync(c, "api/equipment-types", new { name = Unique("Kran "), prefix });
        var area = await AreaAsync(c);
        var unit = await PostAsync(c, "api/equipment", new { title = $"{prefix}3", areaId = area });
        var otherBefore = (await TypesAsync(c)).Single(t => t.IsBuiltIn).UnitCount;

        using (var delete = await c.DeleteAsync($"api/equipment-types/{typeId}", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
            Assert.Equal(1, (await delete.Content.ReadFromJsonAsync<Deleted>(Json, Ct))!.MovedUnits);
        }

        Assert.Equal("Övrigt", (await UnitAsync(c, unit)).EquipmentType);
        var types = await TypesAsync(c);
        Assert.DoesNotContain(types, t => t.Id == typeId);
        Assert.Equal(otherBefore + 1, types.Single(t => t.IsBuiltIn).UnitCount);
        // With the rule gone, a new unit with those letters is Övrigt.
        var next = await PostAsync(c, "api/equipment", new { title = $"{prefix}4", areaId = area });
        Assert.Equal("Övrigt", (await UnitAsync(c, next)).EquipmentType);
    }

    [Fact]
    public async Task Övrigt_cannot_be_removed_renamed_or_given_letters()
    {
        using var c = Admin();
        var other = (await TypesAsync(c)).Single(t => t.IsBuiltIn);

        using (var delete = await c.DeleteAsync($"api/equipment-types/{other.Id}", Ct))
            Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        using (var rename = await c.PutAsJsonAsync($"api/equipment-types/{other.Id}", new { name = "Annat" }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        using (var prefix = await c.PutAsJsonAsync($"api/equipment-types/{other.Id}", new { name = "Övrigt", prefix = "X" }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, prefix.StatusCode);

        var after = (await TypesAsync(c)).Single(t => t.IsBuiltIn);
        Assert.Equal(("Övrigt", (string?)null), (after.Name, after.Prefix));
    }

    [Fact]
    public async Task Names_and_letters_are_unique_ignoring_case_and_letters_are_letters_only()
    {
        using var c = Admin();
        using (var sameName = await c.PostAsJsonAsync("api/equipment-types", new { name = "HÄRDUGN" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, sameName.StatusCode);
            Assert.Contains("Härdugn", await DetailAsync(sameName));
        }
        using (var samePrefix = await c.PostAsJsonAsync("api/equipment-types", new { name = Unique("Ugn "), prefix = "t" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, samePrefix.StatusCode);
            Assert.Contains("Härdugn", await DetailAsync(samePrefix));
        }
        using (var digits = await c.PostAsJsonAsync("api/equipment-types", new { name = Unique("Ugn "), prefix = "T1" }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, digits.StatusCode);
        using (var blank = await c.PostAsJsonAsync("api/equipment-types", new { name = "  " }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        // Å, Ä and Ö are letters.
        await PostAsync(c, "api/equipment-types", new { name = Unique("Ånga "), prefix = UniqueLetters("Å") });
    }

    [Fact]
    public async Task Everyone_reads_the_types_but_only_admins_change_them()
    {
        using var reader = Client(ApiFactory.ReadKey);
        Assert.NotEmpty(await TypesAsync(reader));

        using (var post = await reader.PostAsJsonAsync("api/equipment-types", new { name = Unique("Pump ") }, Ct))
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        var first = (await TypesAsync(reader))[0];
        using (var put = await reader.PutAsJsonAsync($"api/equipment-types/{first.Id}", new { name = first.Name }, Ct))
            Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        using (var delete = await reader.DeleteAsync($"api/equipment-types/{first.Id}", Ct))
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);

        using var nobody = Client(null);
        using (var get = await nobody.GetAsync("api/equipment-types", Ct))
            Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
    }

    [Fact]
    public async Task The_sync_includes_the_types_with_their_rules()
    {
        using var c = Client(ApiFactory.ReadKey);
        var snapshot = (await c.GetFromJsonAsync<Snapshot>("api/sync", Json, Ct))!;
        Assert.NotNull(snapshot.EquipmentTypes);
        Assert.Contains(snapshot.EquipmentTypes, t => t is { Name: "Härdugn", PluralName: "härdugnar", Prefix: "T" });
        Assert.Equal("Övrigt", snapshot.EquipmentTypes[^1].Name);
    }

    [Fact]
    public async Task A_unit_added_by_an_alarm_SMS_gets_its_type_from_the_rules()
    {
        const string elksNumber = "+46766860001";
        const string sender = "+46701110001";
        using var c = Admin();
        using (var put = await c.PutAsJsonAsync("api/settings/sms", new { elksNumber, senderNumbers = new[] { sender } }, Ct))
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync(Ct));
        var areas = (await c.GetFromJsonAsync<List<Area>>("api/areas", Json, Ct))!;
        var area = areas.FirstOrDefault(a => a.Title == "SQ-linan (OCSS)")?.Id
                   ?? await PostAsync(c, "api/areas", new { title = "SQ-linan (OCSS)" });
        await PostAsync(c, "api/equipment", new { title = "T101", category = "OCSS", areaId = area });
        // A designation no other test in this class uses (they share a database).
        var title = Unique("T");

        using (var anonymous = _factory.CreateClient())
        using (var sms = await anonymous.PostAsync($"api/webhooks/sms?secret={ApiFactory.WebhookSecret}", new FormUrlEncodedContent(
                   new Dictionary<string, string> { ["from"] = sender, ["to"] = elksNumber, ["message"] = $"06:56 / T10-T7 Line : {title} : M777.5 Tändbrännare ur funktion" }), Ct))
            Assert.Equal(HttpStatusCode.OK, sms.StatusCode);

        var units = (await c.GetFromJsonAsync<List<Unit>>($"api/equipment?areaId={area}", Json, Ct))!;
        Assert.Equal("Härdugn", units.Single(u => u.Title == title).EquipmentType);
    }
}
