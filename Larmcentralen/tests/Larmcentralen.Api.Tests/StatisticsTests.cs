using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// GET /api/statistics: counted from the alarm events, per alarm (unit + code), compared with the previous period of
/// the same length. Each test works in its own avdelning (areaId filter), since the tests share one database.
/// </summary>
public sealed class StatisticsTests : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record Totals(int Total, int HighOrCritical, int WithSolution);
    private record Row(int AlarmId, string EquipmentTitle, string? AlarmCode, string Title, string Severity, string? EquipmentType,
        string AreaTitle, int Count, int? PreviousCount, int SolutionCount, DateTime FirstAt, DateTime LastAt, string? Trend);
    private record Unit(int EquipmentId, string Title, int Count);
    private record UnitGroup(string EquipmentType, string Label, int Total, List<Unit> Units);
    private record Stats(int Days, DateTime From, DateTime To, bool HasPrevious, DateTime? DataSince, Totals Current, Totals? Previous,
        List<JsonElement> Weeks, List<int> Heatmap, List<Row> TopAlarms, List<UnitGroup> UnitGroups, List<Row> MissingSolution,
        int MissingSolutionAlarmCount, List<Row> NewAndRising);

    private readonly ApiFactory _factory;

    public StatisticsTests(ApiFactory factory) => _factory = factory;

    /// <summary>
    /// An event 200 days back in an avdelning of its own, so the kept events cover the previous period of 30 and 90
    /// days and the comparisons are made.
    /// </summary>
    public async ValueTask InitializeAsync()
    {
        using var c = _factory.ClientWithKey(ApiFactory.AdminKey);
        var area = await PostAsync(c, "api/areas", new { title = Unique("Gammalt ") });
        var unit = await PostAsync(c, "api/equipment", new { title = Unique("G"), areaId = area });
        var alarm = await PostAsync(c, "api/alarms", new { title = "Gammalt larm", alarmCode = "M1.0", severity = "Låg", equipmentId = unit });
        await RecordAsync(alarm, DaysAgo(200));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Unique(string prefix) => $"{prefix}{Random.Shared.Next(100000, 999999)}";

    private static DateTime DaysAgo(double days) => DateTime.UtcNow.AddDays(-days);

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    private async Task RecordAsync(int alarmId, DateTime at, string severity = "Låg", int times = 1)
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IAlarmEventService>();
        for (var i = 0; i < times; i++)
            await service.RecordAsync(alarmId, severity, "-", "-", "-", null, at.AddSeconds(-i));
    }

    private async Task<Stats> GetAsync(string query, string key = ApiFactory.ReadKey)
    {
        using var c = _factory.ClientWithKey(key);
        using var response = await c.GetAsync($"api/statistics?{query}", Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Stats>(Json, Ct))!;
    }

    private sealed record Setup(HttpClient Admin, int Area, int Unit);

    private async Task<Setup> AreaWithUnitAsync(string? equipmentType = null)
    {
        var c = _factory.ClientWithKey(ApiFactory.AdminKey);
        var area = await PostAsync(c, "api/areas", new { title = Unique("Stat ") });
        var unit = await PostAsync(c, "api/equipment", new { title = Unique("S"), areaId = area, equipmentType });
        return new Setup(c, area, unit);
    }

    private static Task<int> AlarmAsync(Setup s, string code, string severity = "Låg", int? unit = null)
        => PostAsync(s.Admin, "api/alarms", new { title = $"Larm {code}", alarmCode = code, severity, equipmentId = unit ?? s.Unit });

    private static Task<int> SolutionAsync(Setup s, int alarmId)
        => PostAsync(s.Admin, "api/solutions", new { title = "Gör så här", content = "Steg 1", sortOrder = 10, alarmId });

    [Fact]
    public async Task Counts_the_period_per_alarm_and_compares_with_the_previous_period()
    {
        var s = await AreaWithUnitAsync();
        var high = await AlarmAsync(s, "M200.1", "Hög");
        var low = await AlarmAsync(s, "M200.2");
        await SolutionAsync(s, high);
        await RecordAsync(high, DaysAgo(1), "Hög", times: 3);
        await RecordAsync(low, DaysAgo(2), times: 2);
        await RecordAsync(high, DaysAgo(40), "Hög");          // previous period
        await RecordAsync(low, DaysAgo(70));                  // before both: not counted

        var stats = await GetAsync($"days=30&areaId={s.Area}");

        Assert.Equal(30, stats.Days);
        Assert.True(stats.HasPrevious);
        Assert.Equal(new Totals(5, 3, 3), stats.Current);
        Assert.Equal(new Totals(1, 1, 1), stats.Previous);
        Assert.Equal([high, low], stats.TopAlarms.Select(r => r.AlarmId));
        var top = stats.TopAlarms[0];
        Assert.Equal((3, 1, 1, "M200.1", "Hög"), (top.Count, top.PreviousCount, top.SolutionCount, top.AlarmCode, top.Severity));
        Assert.Null(top.Trend);
        Assert.Equal((2, 0), (stats.TopAlarms[1].Count, stats.TopAlarms[1].PreviousCount));
        Assert.Equal(5, stats.Heatmap.Sum());
        Assert.Equal(168, stats.Heatmap.Count);
    }

    [Fact]
    public async Task The_same_code_on_two_units_is_two_alarms()
    {
        var s = await AreaWithUnitAsync();
        var other = await PostAsync(s.Admin, "api/equipment", new { title = Unique("S"), areaId = s.Area });
        var first = await AlarmAsync(s, "M300.0");
        var second = await AlarmAsync(s, "M300.0", unit: other);
        await RecordAsync(first, DaysAgo(1), times: 2);
        await RecordAsync(second, DaysAgo(1));

        var stats = await GetAsync($"days=7&areaId={s.Area}");

        Assert.Equal([(first, 2), (second, 1)], stats.TopAlarms.Select(r => (r.AlarmId, r.Count)));
        Assert.Equal(2, stats.UnitGroups.Single().Units.Count);
    }

    [Fact]
    public async Task Alarms_without_atgard_that_came_in_are_listed_most_often_first()
    {
        var s = await AreaWithUnitAsync();
        var documented = await AlarmAsync(s, "M400.0");
        var rare = await AlarmAsync(s, "M400.1", "Kritisk");
        var often = await AlarmAsync(s, "M400.2");
        var quiet = await AlarmAsync(s, "M400.3");               // no åtgärd, but never came in
        await SolutionAsync(s, documented);
        await RecordAsync(documented, DaysAgo(1), times: 4);
        await RecordAsync(rare, DaysAgo(1), "Kritisk");
        await RecordAsync(often, DaysAgo(3), times: 3);

        var stats = await GetAsync($"days=30&areaId={s.Area}");

        Assert.Equal([often, rare], stats.MissingSolution.Select(r => r.AlarmId));
        Assert.Equal(2, stats.MissingSolutionAlarmCount);
        Assert.DoesNotContain(quiet, stats.MissingSolution.Select(r => r.AlarmId));
        Assert.Equal(new Totals(8, 1, 4), stats.Current);
        // Kvitteringslarm are not on main yet; when they land they must count as documented here (IsDocumented).
    }

    [Fact]
    public async Task New_means_none_the_previous_period_and_rising_means_at_least_5_more_and_50_percent_more()
    {
        var s = await AreaWithUnitAsync();
        var fresh = await AlarmAsync(s, "M500.0");     // 0 → 1: new
        var rising = await AlarmAsync(s, "M500.1");    // 4 → 9: +5 and ×2.25
        var small = await AlarmAsync(s, "M500.2");     // 10 → 14: only +4
        var slow = await AlarmAsync(s, "M500.3");      // 20 → 29: +9 but only ×1.45
        var falling = await AlarmAsync(s, "M500.4");   // 6 → 2
        await RecordAsync(fresh, DaysAgo(1));
        await RecordAsync(rising, DaysAgo(40), times: 4);
        await RecordAsync(rising, DaysAgo(1), times: 9);
        await RecordAsync(small, DaysAgo(40), times: 10);
        await RecordAsync(small, DaysAgo(1), times: 14);
        await RecordAsync(slow, DaysAgo(40), times: 20);
        await RecordAsync(slow, DaysAgo(1), times: 29);
        await RecordAsync(falling, DaysAgo(40), times: 6);
        await RecordAsync(falling, DaysAgo(1), times: 2);

        var stats = await GetAsync($"days=30&areaId={s.Area}");

        Assert.Equal([(rising, "rising"), (fresh, "new")], stats.NewAndRising.Select(r => (r.AlarmId, r.Trend!)));
        Assert.Equal((9, 4), (stats.NewAndRising[0].Count, stats.NewAndRising[0].PreviousCount));
        Assert.Null(stats.TopAlarms.Single(r => r.AlarmId == slow).Trend);
    }

    [Fact]
    public async Task Without_events_covering_the_previous_period_nothing_is_compared()
    {
        var s = await AreaWithUnitAsync();
        var alarm = await AlarmAsync(s, "M600.0");
        await RecordAsync(alarm, DaysAgo(1));

        // Events are kept a year, so 12 months never has a previous period to compare with.
        var stats = await GetAsync($"days=365&areaId={s.Area}");

        Assert.False(stats.HasPrevious);
        Assert.Null(stats.Previous);
        Assert.Empty(stats.NewAndRising);
        Assert.Null(stats.TopAlarms.Single().PreviousCount);
        Assert.NotNull(stats.DataSince);
        Assert.True(stats.Weeks.Count >= 52);
    }

    [Fact]
    public async Task Filters_keep_one_avdelning_and_one_unit_type()
    {
        using var admin = _factory.ClientWithKey(ApiFactory.AdminKey);
        var typeName = Unique("Härdugn");
        var type = await PostAsync(admin, "api/equipment-types", new { name = typeName, pluralName = typeName + "ar" });
        var s = await AreaWithUnitAsync(typeName);
        var untyped = await PostAsync(s.Admin, "api/equipment", new { title = Unique("S"), areaId = s.Area });
        var typed = await AlarmAsync(s, "M700.0");
        var plain = await AlarmAsync(s, "M700.1", unit: untyped);
        var elsewhere = await AreaWithUnitAsync(typeName);
        var away = await AlarmAsync(elsewhere, "M700.0");
        await RecordAsync(typed, DaysAgo(1), times: 2);
        await RecordAsync(plain, DaysAgo(1));
        await RecordAsync(away, DaysAgo(1));

        var byArea = await GetAsync($"days=7&areaId={s.Area}");
        Assert.Equal([typed, plain], byArea.TopAlarms.Select(r => r.AlarmId));
        Assert.Equal([(typeName, typeName + "ar"), ("Övrigt", "Övrigt")], byArea.UnitGroups.Select(g => (g.EquipmentType, g.Label)));

        var byType = await GetAsync($"days=7&equipmentTypeId={type}");
        Assert.Equal([typed, away], byType.TopAlarms.Select(r => r.AlarmId));

        var both = await GetAsync($"days=7&areaId={s.Area}&equipmentTypeId={type}");
        Assert.Equal([typed], both.TopAlarms.Select(r => r.AlarmId));
        Assert.Equal(2, both.Current.Total);
        Assert.Equal(2, both.Weeks[^1].GetProperty("count").GetInt32() + both.Weeks[^2].GetProperty("count").GetInt32());
        Assert.True(both.Weeks[^1].GetProperty("inProgress").GetBoolean());

        // Övrigt is every unit without one of the other types.
        var types = await admin.GetFromJsonAsync<List<JsonElement>>("api/equipment-types", Json, Ct);
        var other = types!.Single(t => t.GetProperty("name").GetString() == "Övrigt").GetProperty("id").GetInt32();
        var byOther = await GetAsync($"days=7&areaId={s.Area}&equipmentTypeId={other}");
        Assert.Equal([plain], byOther.TopAlarms.Select(r => r.AlarmId));
    }

    [Fact]
    public async Task Events_of_alarms_in_the_bin_are_left_out()
    {
        var s = await AreaWithUnitAsync();
        var kept = await PostAsync(s.Admin, "api/equipment", new { title = Unique("S"), areaId = s.Area });
        var binned = await AlarmAsync(s, "M800.0");
        var stays = await AlarmAsync(s, "M800.1", unit: kept);
        await RecordAsync(binned, DaysAgo(1), times: 3);
        await RecordAsync(stays, DaysAgo(1));
        using (var delete = await s.Admin.DeleteAsync($"api/equipment/{s.Unit}", Ct)) Assert.True(delete.IsSuccessStatusCode);

        var stats = await GetAsync($"days=7&areaId={s.Area}");

        Assert.Equal([stays], stats.TopAlarms.Select(r => r.AlarmId));
        Assert.Equal(1, stats.Current.Total);
    }

    [Fact]
    public async Task Weekday_and_hour_are_Swedish_time()
    {
        var s = await AreaWithUnitAsync();
        var alarm = await AlarmAsync(s, "M900.0");
        var at = DaysAgo(2);
        await RecordAsync(alarm, at);
        var local = TimeZoneInfo.ConvertTimeFromUtc(at, TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));

        var stats = await GetAsync($"days=7&areaId={s.Area}");

        var index = ((int)local.DayOfWeek + 6) % 7 * 24 + local.Hour;
        Assert.Equal(1, stats.Heatmap[index]);
        Assert.Equal(1, stats.Heatmap.Sum());
    }

    [Fact]
    public async Task The_read_key_may_read_but_no_key_may_not_and_bad_input_is_refused()
    {
        using var reader = _factory.ClientWithKey(ApiFactory.ReadKey);
        using var anonymous = _factory.ClientWithKey(null);

        using var read = await reader.GetAsync("api/statistics", Ct);
        using var refused = await anonymous.GetAsync("api/statistics", Ct);
        using var tooLong = await reader.GetAsync("api/statistics?days=366", Ct);
        using var noType = await reader.GetAsync("api/statistics?equipmentTypeId=999999", Ct);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(30, (await read.Content.ReadFromJsonAsync<Stats>(Json, Ct))!.Days);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noType.StatusCode);
    }
}
