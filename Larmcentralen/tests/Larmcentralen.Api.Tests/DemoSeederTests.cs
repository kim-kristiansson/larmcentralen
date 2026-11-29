using System.Net.Http.Json;
using System.Text.Json;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services;
using Larmcentralen.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// The invented demo plant (--seed-demo): only into an empty database, the same every time, and through the normal
/// services so it obeys the same rules as data entered in the app.
/// </summary>
public sealed class DemoSeederTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<DemoSeeder.Result> SeedAsync(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync(Now);
    }

    [Fact]
    public async Task It_fills_an_empty_database_once_and_never_touches_one_with_data()
    {
        await using var factory = new ApiFactory();

        var first = await SeedAsync(factory);
        Assert.Equal(DemoSeeder.Outcome.Seeded, first.Outcome);
        Assert.Equal((3, 12, 8), (first.Areas, first.Units, first.Contacts));
        Assert.InRange(first.Alarms, 60, 100);
        Assert.InRange(first.Events, 1000, 3000);

        var second = await SeedAsync(factory);
        Assert.Equal(DemoSeeder.Outcome.NotEmpty, second.Outcome);
        using var scope = factory.Services.CreateScope();
        Assert.Equal(3, (await scope.ServiceProvider.GetRequiredService<IAreaService>().GetAllAsync()).Count);
    }

    [Fact]
    public async Task A_database_with_only_a_contact_role_counts_as_not_empty()
    {
        await using var factory = new ApiFactory();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IContactService>().CreateRoleAsync(new("Teamledare"));

        Assert.Equal(DemoSeeder.Outcome.NotEmpty, (await SeedAsync(factory)).Outcome);
    }

    [Fact]
    public async Task A_database_with_only_sms_settings_counts_as_not_empty()
    {
        await using var factory = new ApiFactory();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ISmsSettingsService>()
                .UpdateAsync(new("070-174 06 19", ["070-174 06 20"]));

        Assert.Equal(DemoSeeder.Outcome.NotEmpty, (await SeedAsync(factory)).Outcome);
    }

    [Fact]
    public async Task It_is_the_same_plant_every_time()
    {
        await using var a = new ApiFactory();
        await using var b = new ApiFactory();

        Assert.Equal(await SeedAsync(a), await SeedAsync(b));
        Assert.Equal(await SnapshotAsync(a), await SnapshotAsync(b));
    }

    private static async Task<string> SnapshotAsync(ApiFactory factory)
    {
        using var c = factory.ClientWithKey(ApiFactory.ReadKey);
        using var doc = JsonDocument.Parse(await c.GetStringAsync("api/sync", Ct));
        // Everything but when it was made: the snapshot time and each row's created/updated time.
        var text = string.Join("|", doc.RootElement.EnumerateObject().Where(p => p.Name != "generatedAt").Select(p => p.Value.GetRawText()));
        return System.Text.RegularExpressions.Regex.Replace(text, "\"(createdAt|updatedAt)\":(\"[^\"]*\"|null)", "");
    }

    private record AlarmRow(int Id, string? AlarmCode, int EquipmentId, bool IsAcknowledgeOnly);
    private record Link(int AlarmId, int SolutionId);
    private record ContactRow(int Id, string Phone);
    private record Snapshot(List<AlarmRow> Alarms, List<Link> AlarmSolutions, List<ContactRow> Contacts);

    [Fact]
    public async Task The_demo_shows_every_feature()
    {
        await using var factory = new ApiFactory();
        await SeedAsync(factory);
        using var c = factory.ClientWithKey(ApiFactory.ReadKey);
        var snapshot = (await c.GetFromJsonAsync<Snapshot>("api/sync", Json, Ct))!;

        // One alarm per code on each unit (the rule the service enforces), and codes reused across units.
        Assert.All(snapshot.Alarms.Where(a => a.AlarmCode is not null).GroupBy(a => (a.AlarmCode, a.EquipmentId)), g => Assert.Single(g));
        Assert.Contains(snapshot.Alarms.GroupBy(a => a.AlarmCode), g => g.Count() >= 4);
        Assert.Contains(snapshot.Alarms, a => a.AlarmCode is null);

        // Kvitteringslarm with and without åtgärder, alarms without åtgärd, and åtgärder shared by several alarms.
        var withSolution = snapshot.AlarmSolutions.Select(l => l.AlarmId).ToHashSet();
        Assert.Contains(snapshot.Alarms, a => a.IsAcknowledgeOnly && withSolution.Contains(a.Id));
        Assert.Contains(snapshot.Alarms, a => a.IsAcknowledgeOnly && !withSolution.Contains(a.Id));
        Assert.Contains(snapshot.Alarms, a => !a.IsAcknowledgeOnly && !withSolution.Contains(a.Id));
        Assert.Contains(snapshot.AlarmSolutions.GroupBy(l => l.SolutionId), g => g.Count() > 1);

        // Only numbers from the range set aside for fiction (070-174 06 xx).
        Assert.All(snapshot.Contacts, p => Assert.StartsWith("+467017406", p.Phone));

        // Every alarm gets someone to call; one alarm and one unit have their own order.
        using var scope = factory.Services.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<IContactOrderService>();
        var scopes = new List<string?>();
        foreach (var alarm in snapshot.Alarms)
        {
            var resolved = await orders.ResolveForAlarmAsync(alarm.Id);
            Assert.NotEmpty(resolved!.Contacts);
            scopes.Add(resolved.Scope);
        }
        Assert.Equal(["Alarm", "Area", "Equipment"], scopes.Distinct().Order());

        // Statistik has a year of events to show.
        var stats = await scope.ServiceProvider.GetRequiredService<IStatisticsService>().GetAsync(365, null, null, Now);
        Assert.True(stats!.Current.Total > 1000);
        Assert.NotEmpty(stats.MissingSolution);
    }
}
