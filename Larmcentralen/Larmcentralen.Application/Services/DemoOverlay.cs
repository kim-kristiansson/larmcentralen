using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Application.Services;

/// <summary>
/// Mock data on top of a COPY of a real database (<c>Larmcentralen.Api --seed-demo-overlay</c>, see scripts/demo.ps1),
/// so the demo shows the real alarms with everything else filled in. It adds about a year of alarm events for the
/// alarms that are there, marks some alarms as kvitteringslarm (unless some already are), and, when the copy has no
/// contacts, invented people (070-174 06 xx, the range set aside for fiction) with a Kontaktordning per avdelning
/// and a unit and an alarm with their own order. It never writes åtgärder, and keeps contacts and orders that exist.
/// It clears the SMS settings so the demo can never send anything. Everything goes through the normal services.
/// Nothing real is in this file: it only works with what it finds in the copy. Whether the target is a copy is
/// checked by <see cref="DemoGuard"/> before this runs.
/// </summary>
public class DemoOverlay(
    ISyncService sync,
    IAlarmService alarms,
    IContactService contacts,
    IContactOrderService orders,
    IAlarmEventService events,
    ISmsSettingsService sms)
{
    public const int RandomSeed = 20261130;

    public sealed record Result(bool Ok, string Message, int Events = 0, int Acknowledge = 0, int Contacts = 0);

    private static readonly (string Name, string Phone, string Role, string? Note)[] People =
    [
        ("Anna Exempelsson", "070-174 06 11", "Teamledare", "dagtid, vardagar 06–15"),
        ("Erik Testberg", "070-174 06 12", "Underhåll el", null),
        ("Johan Påhittad", "070-174 06 13", "Underhåll mek", "jour varannan vecka"),
        ("Lena Provlund", "070-174 06 14", "Teamledare", "kvällsskift"),
        ("Mats Fiktivsson", "070-174 06 15", "Underhåll el", null),
        ("Karin Låtsas", "070-174 06 16", "Teamledare", null),
        ("Sara Demodotter", "070-174 06 17", "Produktionschef", "ring bara vid stopp på hela linjen"),
        ("Olle Prövare", "070-174 06 18", "Jour", "nätter och helger"),
    ];

    public async Task<Result> ApplyAsync(DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        var random = new Random(RandomSeed);

        // Never send anything from the demo: no 46elks login, no numbers, no alert recipient.
        var cleared = await sms.UpdateAsync(new UpdateSmsSettingsDto("", [], ElksUsername: "", AlertRecipient: ""));
        if (cleared.Status != WriteStatus.Ok) return new Result(false, $"SMS-inställningarna kunde inte tömmas: {cleared.Error}");

        var snapshot = await sync.GetSnapshotAsync();
        if (snapshot.Alarms.Count == 0) return new Result(false, "Kopian har inga larm att lägga demodata på.");
        var units = snapshot.Equipment.ToDictionary(e => e.Id);

        var acknowledge = await MarkAcknowledgeAsync(snapshot, random);
        var people = await AddContactsAsync(snapshot, random);
        var eventCount = await AddEventsAsync(snapshot, units, random, at);

        return new Result(true,
            $"Demodata ovanpå kopian: {eventCount} larmhändelser, {acknowledge} nya kvitteringslarm, {people} påhittade kontakter. "
            + "SMS-inställningarna är tömda.", eventCount, acknowledge, people);
    }

    /// <summary>About one alarm in eight becomes a kvitteringslarm, mostly lower priorities. Skipped if the copy has any already.</summary>
    private async Task<int> MarkAcknowledgeAsync(SyncSnapshotDto snapshot, Random random)
    {
        if (snapshot.Alarms.Any(a => a.IsAcknowledgeOnly)) return 0;
        var count = 0;
        foreach (var a in snapshot.Alarms.OrderBy(a => a.Id))
        {
            var chance = a.Severity switch { "Låg" => 25, "Medel" => 12, "Hög" => 6, _ => 4 };
            if (random.Next(100) >= chance) continue;
            var result = await alarms.UpdateAsync(a.Id, new UpdateAlarmDto(a.Title, a.AlarmCode, a.Severity, a.Description, a.EquipmentId,
                a.AlarmCodeId, IsAcknowledgeOnly: true));
            if (result.Status == WriteStatus.Ok) count++;
        }
        return count;
    }

    /// <summary>Invented people and orders, only when the copy has no contacts and no roles (real ones are kept as they are).</summary>
    private async Task<int> AddContactsAsync(SyncSnapshotDto snapshot, Random random)
    {
        if ((await contacts.GetContactsAsync()).Count > 0 || (await contacts.GetRolesAsync()).Count > 0) return 0;

        var roleIds = new Dictionary<string, int>();
        foreach (var role in People.Select(p => p.Role).Distinct())
            if ((await contacts.CreateRoleAsync(new SaveContactRoleDto(role))).Value is { } created) roleIds[role] = created.Id;
        var ids = new List<int>();
        foreach (var p in People)
            if (roleIds.TryGetValue(p.Role, out var roleId)
                && (await contacts.CreateContactAsync(new SaveContactDto(p.Name, p.Phone, roleId, p.Note))).Value is { } person)
                ids.Add(person.Id);
        if (ids.Count == 0) return 0;

        // Every avdelning: two to four people, a teamledare first where there is one.
        foreach (var area in snapshot.Areas.OrderBy(a => a.Id))
        {
            var order = ids.OrderBy(_ => random.Next()).Take(random.Next(2, 5)).ToList();
            await orders.SetAsync(ContactScope.Area, area.Id, order);
        }

        // One unit and one alarm with their own order: the unit with the most alarms, and its most severe alarm.
        var busiest = snapshot.Alarms.GroupBy(a => a.EquipmentId).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First();
        await orders.SetAsync(ContactScope.Equipment, busiest.Key, ids.OrderBy(_ => random.Next()).Take(2).ToList());
        var severe = busiest.OrderByDescending(a => Rank(a.Severity)).ThenBy(a => a.Id).First();
        await orders.SetAsync(ContactScope.Alarm, severe.Id, ids.OrderBy(_ => random.Next()).Take(3).ToList());
        return ids.Count;
    }

    /// <summary>
    /// About a year of incoming alarms, Swedish time: more on weekdays and the day shift, more for higher priorities,
    /// and some units and alarms far busier than others, as in a real plant.
    /// </summary>
    private async Task<int> AddEventsAsync(SyncSnapshotDto snapshot, Dictionary<int, SyncEquipmentDto> units, Random random, DateTime now)
    {
        var unitFactor = units.Keys.Order().ToDictionary(id => id, _ => 0.4 + random.NextDouble() * 1.6);
        var weighted = snapshot.Alarms.OrderBy(a => a.Id)
            .Select(a => (Alarm: a, Weight: (1 + Rank(a.Severity)) * unitFactor.GetValueOrDefault(a.EquipmentId, 1) * Math.Pow(random.NextDouble(), 2) * 10))
            .ToList();
        var total = weighted.Sum(w => w.Weight);
        if (total <= 0) return 0;

        var count = 0;
        var today = StatisticsService.ToLocal(now).Date;
        for (var day = today.AddDays(-363); day <= today; day = day.AddDays(1))
        {
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var times = Enumerable.Range(0, random.Next(weekend ? 0 : 3, weekend ? 5 : 14))
                .Select(_ => DemoSeeder.SwedishToUtc(day.AddHours(DemoSeeder.Hour(random)).AddMinutes(random.Next(60)).AddSeconds(random.Next(60))))
                .Where(t => t <= now)
                .Order()
                .ToList();
            foreach (var t in times)
            {
                var pick = random.NextDouble() * total;
                var chosen = weighted.First(w => (pick -= w.Weight) < 0 || w == weighted[^1]).Alarm;
                var unit = units.GetValueOrDefault(chosen.EquipmentId)?.Title ?? "";
                await events.RecordAsync(chosen.Id, chosen.Severity, unit, chosen.AlarmCode ?? "", chosen.Title, chosen.Description, t);
                count++;
            }
        }
        return count;
    }

    private static int Rank(string severity) => severity switch { "Låg" => 0, "Medel" => 1, "Hög" => 2, "Kritisk" => 3, _ => 1 };
}

/// <summary>
/// The safety checks for the demo modes: only in Development, and the overlay only on a copy in the temp folder,
/// never the real database.
/// </summary>
public static class DemoGuard
{
    /// <summary>Why the demo must not run here (Swedish), or null when it may.</summary>
    public static string? Refusal(string environmentName, string? targetPath, string? realPath, string tempFolder, bool overlay)
    {
        if (!string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase))
            return "Demodata läggs bara in med ASPNETCORE_ENVIRONMENT=Development, mot en testdatabas.";
        if (!overlay) return null;
        if (string.IsNullOrWhiteSpace(targetPath)) return "Ingen databas angiven för demot.";

        var target = Path.GetFullPath(targetPath);
        if (realPath is not null && string.Equals(target, Path.GetFullPath(realPath), StringComparison.OrdinalIgnoreCase))
            return "Demodata läggs aldrig i den riktiga databasen, bara i en kopia.";
        var temp = Path.GetFullPath(tempFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(temp, StringComparison.OrdinalIgnoreCase))
            return $"Demots databas måste ligga under {temp} (en kopia), inte {target}.";
        return null;
    }
}
