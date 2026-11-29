using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services;
using Larmcentralen.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Larmcentralen.Api.Tests;

/// <summary>
/// The demo overlay (--seed-demo-overlay): mock data on top of a copy of a real database. These tests only ever use
/// invented data; the overlay itself only works with what it finds.
/// </summary>
public sealed class DemoOverlayTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);
    private static readonly string Temp = Path.GetTempPath();

    [Fact]
    public void It_only_runs_in_development_on_a_copy_under_the_temp_folder()
    {
        var copy = Path.Combine(Temp, "larm-demo", "db", "larmcentralen.db");
        var real = Path.Combine("C:", "app", "data", "larmcentralen.db");

        Assert.Null(DemoGuard.Refusal("Development", copy, real, Temp, overlay: true));
        Assert.NotNull(DemoGuard.Refusal("Production", copy, real, Temp, overlay: true));
        Assert.NotNull(DemoGuard.Refusal("Staging", copy, real, Temp, overlay: false));
        Assert.Contains("riktiga", DemoGuard.Refusal("Development", real, real, Temp, overlay: true));
        Assert.Contains("under", DemoGuard.Refusal("Development", Path.Combine("C:", "other", "x.db"), real, Temp, overlay: true));
        // The real database is refused even if it happens to live under the temp folder.
        Assert.Contains("riktiga", DemoGuard.Refusal("Development", copy, copy, Temp, overlay: true));
        // The fully invented plant only needs Development.
        Assert.Null(DemoGuard.Refusal("Development", real, real, Temp, overlay: false));
    }

    private sealed record Plant(int Area, int Unit, List<int> Alarms, int Solution);

    /// <summary>An invented "copy": one avdelning, one unit, a dozen alarms, one åtgärd, SMS settings, no contacts.</summary>
    private static async Task<Plant> PlantAsync(IServiceProvider services)
    {
        var area = (await services.GetRequiredService<IAreaService>().CreateAsync(new("Påhittad avdelning", null, null, null))).Value!.Id;
        var unit = (await services.GetRequiredService<IEquipmentService>().CreateAsync(new("X1", null, null, null, area))).Value!.Id;
        var alarmService = services.GetRequiredService<IAlarmService>();
        var alarms = new List<int>();
        for (var i = 0; i < 12; i++)
            alarms.Add((await alarmService.CreateAsync(new($"Påhittat larm {i}", $"X{i}.0", i % 3 == 0 ? "Hög" : "Låg", null, unit))).Alarm!.Id);
        var solution = (await services.GetRequiredService<ISolutionService>().CreateAsync(
            new CreateSolutionDto("Påhittad åtgärd", "1. Gör så här", 10, null, AlarmIds: [alarms[0]]))).Solution!.Id;
        await services.GetRequiredService<ISmsSettingsService>()
            .UpdateAsync(new("070-174 06 19", ["070-174 06 20"]));
        return new Plant(area, unit, alarms, solution);
    }

    [Fact]
    public async Task It_adds_events_contacts_and_kvitteringslarm_keeps_the_atgarder_and_sets_invented_sms_numbers()
    {
        await using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var s = scope.ServiceProvider;
        var plant = await PlantAsync(s);

        var result = await s.GetRequiredService<DemoOverlay>().ApplyAsync(Now);

        Assert.True(result.Ok, result.Message);
        Assert.InRange(result.Events, 1000, 4000);
        Assert.Equal(8, result.Contacts);
        Assert.True(result.Acknowledge > 0);

        var solution = await s.GetRequiredService<ISolutionService>().GetByIdAsync(plant.Solution);
        Assert.Equal(("Påhittad åtgärd", "1. Gör så här"), (solution!.Title, solution.Content));

        var sms = await s.GetRequiredService<ISmsSettingsService>().GetAsync();
        Assert.Equal(("+46701740690", 1, (string?)null), (sms.ElksNumber, sms.SenderNumbers.Count, sms.ElksUsername));
        var incoming = (await s.GetRequiredService<ISmsSettingsService>().GetIncomingAsync(200))!;
        Assert.True(incoming.Accepted > 0);
        Assert.Equal("Accepted", incoming.Items[0].Result);

        var orders = s.GetRequiredService<IContactOrderService>();
        Assert.NotEmpty((await orders.GetAsync(ContactScope.Area, plant.Area))!.Contacts);
        Assert.NotEmpty((await orders.GetAsync(ContactScope.Equipment, plant.Unit))!.Contacts);
        Assert.Contains(plant.Alarms, id => orders.GetAsync(ContactScope.Alarm, id).Result!.Contacts.Count > 0);
        Assert.All((await s.GetRequiredService<IContactService>().GetContactsAsync()), c => Assert.StartsWith("+467017406", c.Phone));

        var stats = await s.GetRequiredService<IStatisticsService>().GetAsync(365, null, null, Now);
        Assert.Equal(result.Events, stats!.Current.Total);
    }

    [Fact]
    public async Task Contacts_orders_and_kvitteringslarm_that_exist_are_kept()
    {
        await using var factory = new ApiFactory();
        using var scope = factory.Services.CreateScope();
        var s = scope.ServiceProvider;
        // The invented plant stands in for a copy that already has contacts, orders and kvitteringslarm.
        await s.GetRequiredService<DemoSeeder>().SeedAsync(Now);
        var contactsBefore = (await s.GetRequiredService<IContactService>().GetContactsAsync()).Select(c => (c.Id, c.Name)).ToList();
        var snapshotBefore = await s.GetRequiredService<ISyncService>().GetSnapshotAsync();

        var result = await s.GetRequiredService<DemoOverlay>().ApplyAsync(Now);

        Assert.True(result.Ok, result.Message);
        Assert.Equal((0, 0), (result.Contacts, result.Acknowledge));
        Assert.True(result.Events > 0);
        Assert.Equal(contactsBefore, (await s.GetRequiredService<IContactService>().GetContactsAsync()).Select(c => (c.Id, c.Name)).ToList());
        var snapshotAfter = await s.GetRequiredService<ISyncService>().GetSnapshotAsync();
        Assert.Equal(snapshotBefore.ContactOrders!.Select(o => (o.ContactId, o.AreaId, o.EquipmentId, o.AlarmId, o.Position)),
            snapshotAfter.ContactOrders!.Select(o => (o.ContactId, o.AreaId, o.EquipmentId, o.AlarmId, o.Position)));
        Assert.Equal(snapshotBefore.Solutions.Select(x => (x.Id, x.Title, x.Content)), snapshotAfter.Solutions.Select(x => (x.Id, x.Title, x.Content)));
        Assert.Equal(snapshotBefore.Alarms.Select(a => (a.Id, a.IsAcknowledgeOnly)), snapshotAfter.Alarms.Select(a => (a.Id, a.IsAcknowledgeOnly)));
    }
}
