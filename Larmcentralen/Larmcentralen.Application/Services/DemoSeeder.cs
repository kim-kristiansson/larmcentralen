using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Application.Services;

/// <summary>
/// Fills an EMPTY database with an invented plant, for trying the app and taking screenshots
/// (<c>Larmcentralen.Api --seed-demo</c>, see scripts/demo.ps1). Everything is made up: avdelningar, units, alarm
/// texts, people, and phone numbers from the range set aside for fiction (070-174 06 xx). Goes through the normal
/// services, so every rule applies. The same every time (fixed random seed); only the event dates follow today.
/// Refuses a database that already has anything in it.
/// </summary>
public class DemoSeeder(
    IAreaService areas,
    IEquipmentService equipment,
    IAlarmService alarms,
    ISolutionService solutions,
    IContactService contacts,
    IContactOrderService orders,
    IAlarmEventService events,
    ITrashService trash,
    ISmsSettingsService sms)
{
    /// <summary>The fixed seed: the same plant and the same event pattern every time.</summary>
    public const int RandomSeed = 20261129;

    public enum Outcome { Seeded, NotEmpty, Failed }

    public sealed record Result(Outcome Outcome, string Message, int Areas = 0, int Units = 0, int Alarms = 0,
        int Solutions = 0, int Contacts = 0, int Events = 0);

    /// <summary>
    /// True when there is nothing to lose: no avdelningar, nothing in the bin, no contacts or roles, no alarm events and
    /// no SMS settings. The built-in unit types don't count.
    /// </summary>
    public async Task<bool> IsEmptyAsync()
    {
        if ((await areas.GetAllAsync()).Count > 0 || (await trash.GetAllAsync()).Count > 0) return false;
        if ((await contacts.GetContactsAsync()).Count > 0 || (await contacts.GetRolesAsync()).Count > 0) return false;
        if ((await events.GetLatestAsync(1)).Events.Count > 0) return false;
        var smsSettings = await sms.GetAsync();
        return smsSettings.ElksNumber is null && smsSettings.SenderNumbers.Count == 0 && smsSettings.ElksUsername is null
               && smsSettings.AlertRecipient is null;
    }

    public async Task<Result> SeedAsync(DateTime? now = null)
    {
        if (!await IsEmptyAsync())
            return new Result(Outcome.NotEmpty, "Databasen har redan innehåll. Demodata läggs bara i en tom databas.");
        try
        {
            return await SeedCoreAsync(now ?? DateTime.UtcNow);
        }
        catch (SeedException ex)
        {
            return new Result(Outcome.Failed, ex.Message);
        }
    }

    private sealed class SeedException(string message) : Exception(message);

    private static T Ok<T>(WriteResult<T> result, string what)
        => result.Status == WriteStatus.Ok ? result.Value! : throw new SeedException($"{what}: {result.Error ?? result.Status.ToString()}");

    // The plant. Names say (demo) so nobody mistakes it for a real line.

    private sealed record Unit(string Title, string DisplayName, string Type, string Area);

    private static readonly string[] AreaNames = ["Nordlinjen (demo)", "Sydlinjen (demo)", "Tvätthallen (demo)"];

    private static readonly Unit[] Units =
    [
        new("T901", "Härdugn 1", "Härdugn", "Nordlinjen (demo)"),
        new("T902", "Härdugn 2", "Härdugn", "Nordlinjen (demo)"),
        new("A901", "Anlöpningsugn 1", "Anlöpningsugn", "Nordlinjen (demo)"),
        new("T903", "Härdugn 3", "Härdugn", "Sydlinjen (demo)"),
        new("T904", "Härdugn 4", "Härdugn", "Sydlinjen (demo)"),
        new("A902", "Anlöpningsugn 2", "Anlöpningsugn", "Sydlinjen (demo)"),
        new("A903", "Anlöpningsugn 3", "Anlöpningsugn", "Sydlinjen (demo)"),
        new("W901", "Tvätt 1", "Tvätt", "Tvätthallen (demo)"),
        new("W902", "Tvätt 2", "Tvätt", "Tvätthallen (demo)"),
        new("L901", "Laddvagn", "Övrigt", "Nordlinjen (demo)"),
        new("KV901", "Kylvattencentral", "Övrigt", "Tvätthallen (demo)"),
        new("PLC901", "Styrsystem", "Övrigt", "Sydlinjen (demo)"),
    ];

    /// <summary>
    /// An alarm as it exists on every unit of a type (same code, own row per unit). <see cref="Solution"/> is shared by
    /// all those units; <see cref="OnlyOn"/> limits the alarm to some units.
    /// </summary>
    private sealed record Template(string Type, string? Code, string Text, string Severity, bool Acknowledge = false,
        string? Solution = null, string[]? OnlyOn = null, int Weight = 1);

    private static readonly Template[] Templates =
    [
        // Härdugnar
        new("Härdugn", "M200.0", "Nödstopp aktiverat", Severity.Critical, Acknowledge: true, Solution: "nodstopp-ugn"),
        new("Härdugn", "M200.1", "Temperatur zon 1 för hög", Severity.High, Solution: "temp-hog", Weight: 9),
        new("Härdugn", "M200.2", "Temperatur zon 2 för hög", Severity.High, Solution: "temp-hog", Weight: 6),
        new("Härdugn", "M200.4", "Termoelement brott zon 1", Severity.Medium, Solution: "termoelement", Weight: 4),
        new("Härdugn", "M201.0", "Säkringsautomat utlöst", Severity.Medium, Solution: "sakring", Weight: 3),
        new("Härdugn", "M202.1", "Gasflöde lågt", Severity.High, Solution: "gasflode", Weight: 5),
        new("Härdugn", "M202.3", "Ingen flamsignal tändbrännare", Severity.Critical, Solution: "flamma", Weight: 2),
        new("Härdugn", "M203.0", "Dörr ej stängd", Severity.Low, Acknowledge: true, Weight: 12),
        new("Härdugn", "M204.2", "Kylvattenflöde lågt", Severity.High, Weight: 3),
        new("Härdugn", "M205.0", "Kolpotential utanför gräns", Severity.Medium, Weight: 4),
        new("Härdugn", "M206.1", "Cirkulationsfläkt stannat", Severity.High, Solution: "flakt", Weight: 2),
        // Anlöpningsugnar
        new("Anlöpningsugn", "M300.0", "Nödstopp aktiverat", Severity.Critical, Acknowledge: true),
        new("Anlöpningsugn", "M300.1", "Temperatur över gräns", Severity.High, Solution: "anlop-temp", Weight: 6),
        new("Anlöpningsugn", "M300.2", "Temperatur under gräns", Severity.Medium, Solution: "anlop-temp", Weight: 4),
        new("Anlöpningsugn", "M301.0", "Fläktmotor överlast", Severity.High, Solution: "flakt", Weight: 2),
        new("Anlöpningsugn", "M302.1", "Dörr öppnad under cykel", Severity.Low, Acknowledge: true, Solution: "dorr-cykel", Weight: 7),
        new("Anlöpningsugn", "M303.0", "Kommunikationsfel temperaturgivare", Severity.Medium, Weight: 3),
        // Tvättar
        new("Tvätt", "M400.0", "Nödstopp aktiverat", Severity.Critical, Acknowledge: true),
        new("Tvätt", "M400.1", "Badnivå låg", Severity.Medium, Solution: "badniva", Weight: 8),
        new("Tvätt", "M400.2", "Badtemperatur låg", Severity.Low, Solution: "badtemp", Weight: 6),
        new("Tvätt", "M401.0", "Spraypump stannat", Severity.High, Solution: "pump", Weight: 3),
        new("Tvätt", "M402.1", "Oljeavskiljare full", Severity.Medium, Weight: 2),
        // Övrigt
        new("Övrigt", "M500.0", "Kollisionsskydd löst ut", Severity.High, Solution: "laddvagn", OnlyOn: ["L901"], Weight: 3),
        new("Övrigt", "M500.1", "Position okänd", Severity.Medium, OnlyOn: ["L901"], Weight: 2),
        new("Övrigt", "M510.0", "Kylvattentryck lågt", Severity.Critical, Solution: "kylvatten", OnlyOn: ["KV901"], Weight: 2),
        new("Övrigt", "M510.1", "Kylvattentemperatur hög", Severity.High, Solution: "kylvatten", OnlyOn: ["KV901"], Weight: 3),
        new("Övrigt", "M520.0", "UPS i batteridrift", Severity.Medium, OnlyOn: ["PLC901"]),
        new("Övrigt", "M520.1", "Nätverksfel mot överordnat system", Severity.High, Acknowledge: true, OnlyOn: ["PLC901"], Weight: 2),
        new("Övrigt", null, "Lampa trasig i manöverpanel", Severity.Low, OnlyOn: ["PLC901"]),
    ];

    /// <summary>Åtgärder in Markdown, with the Fara, Varning and Info boxes (GitHub alerts).</summary>
    private static readonly Dictionary<string, (string Title, string? Time, string Content)> SolutionTexts = new()
    {
        ["nodstopp-ugn"] = ("Om nödstoppet inte går att återställa", "15 min", """
            > [!CAUTION]
            > Gå aldrig in i ugnsrummet förrän orsaken till nödstoppet är känd.

            1. Ta reda på vilken nödstoppsknapp som är intryckt (lampan i knappen lyser).
            2. Dra ut knappen och tryck **Återställ** på panelen.
            3. Går det inte: ring teamledaren.
            """),
        ["temp-hog"] = ("Sänk temperaturen och kontrollera regleringen", "20 min", """
            > [!WARNING]
            > Chargen kan bli kasserad om temperaturen ligger över gränsen i mer än 10 minuter.

            1. Kontrollera att börvärdet i receptet stämmer.
            2. Titta på regulatorns utsignal: står den på 100 %?
            3. Sänk börvärdet 10 °C och följ kurvan i fem minuter.

            > [!NOTE]
            > Larmet kommer ofta efter ett receptbyte. Det är normalt att det går över av sig själv.
            """),
        ["termoelement"] = ("Byt termoelement", "45 min", """
            > [!CAUTION]
            > Ugnen är het. Använd värmeskyddshandskar och visir.

            1. Lås ugnen i **Manuell** och sätt zonen i vänteläge.
            2. Skruva loss kontakten och dra ut termoelementet.
            3. Sätt i ett nytt av samma typ (typ K, 600 mm).
            4. Kontrollera att temperaturen visas rimligt innan ugnen går i drift igen.
            """),
        ["sakring"] = ("Återställ säkringsautomaten", "10 min", """
            1. Öppna elskåpet vid ugnen (nyckel hos teamledaren).
            2. Leta upp automaten som står i nedfällt läge.
            3. Fäll upp den en gång.

            > [!WARNING]
            > Löser den ut igen direkt: fäll inte upp den en gång till. Ring Underhåll el.
            """),
        ["gasflode"] = ("Kontrollera gastillförseln", "15 min", """
            1. Kontrollera trycket på manometern vid gasramp (ska vara 40–60 mbar).
            2. Kontrollera att huvudventilen är helt öppen.
            3. Läs av flödet på panelen igen.

            > [!CAUTION]
            > Känner du gaslukt: lämna rummet och larma enligt instruktionen vid dörren.
            """),
        ["flamma"] = ("Starta om tändningen", "10 min", """
            1. Kvittera larmet.
            2. Starta brännaren igen från panelen.
            3. Tänder den inte efter två försök: ring Underhåll el.
            """),
        ["flakt"] = ("Kontrollera fläktmotorn", "20 min", """
            > [!CAUTION]
            > Bryt arbetsbrytaren och lås den innan du rör fläkten.

            1. Lyssna efter missljud och känn efter värme på motorn.
            2. Kontrollera motorskyddet i elskåpet.
            3. Återställ motorskyddet och starta fläkten igen.
            """),
        ["anlop-temp"] = ("Kontrollera temperaturregleringen", "15 min", """
            1. Jämför visad temperatur med den handhållna termometern.
            2. Skiljer det mer än 5 °C: givaren kan vara fel. Ring Underhåll el.
            3. Annars: justera börvärdet enligt receptet.

            > [!NOTE]
            > Efter en dörröppning tar det upp till 15 minuter innan temperaturen är stabil igen.
            """),
        ["dorr-cykel"] = ("Om larmet kommer tillbaka", "5 min", """
            1. Stäng dörren helt och kontrollera att gränslägesgivaren slår till (gul lampa).
            2. Larmar det ändå: torka av givaren och kontrollera att den sitter fast.
            """),
        ["badniva"] = ("Fyll på badet", "10 min", """
            1. Öppna påfyllningsventilen tills nivån når markeringen.
            2. Kontrollera att avtappningsventilen är stängd.

            > [!WARNING]
            > Kör inte tvätten med för låg nivå: pumpen kan skadas.
            """),
        ["badtemp"] = ("Kontrollera värmaren", "10 min", """
            1. Kontrollera att värmaren är på i panelen.
            2. Vänta 20 minuter och läs av temperaturen igen.
            """),
        ["pump"] = ("Starta om spraypumpen", "10 min", """
            1. Kontrollera badnivån först (se Badnivå låg).
            2. Återställ motorskyddet och starta pumpen.
            3. Går den inte: ring Underhåll mek.
            """),
        ["laddvagn"] = ("Backa ur och kontrollera banan", "10 min", """
            > [!CAUTION]
            > Gå aldrig in på banan medan laddvagnen är i automatik.

            1. Sätt vagnen i manuellt läge.
            2. Backa en meter och kontrollera att inget ligger på banan.
            3. Återställ kollisionsskyddet på vagnens panel.
            """),
        ["kylvatten"] = ("Kontrollera kylvattencentralen", "20 min", """
            1. Kontrollera att båda pumparna går.
            2. Läs av tryck och temperatur på centralens panel.
            3. Byt till reservpump om den ena står still.

            > [!NOTE]
            > Kylvattenlarm påverkar alla ugnar på linjen. Meddela teamledaren.
            """),
    };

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

    private async Task<Result> SeedCoreAsync(DateTime now)
    {
        var random = new Random(RandomSeed);

        var areaIds = new Dictionary<string, int>();
        foreach (var name in AreaNames)
            areaIds[name] = Ok(await areas.CreateAsync(new CreateAreaDto(name, null, null, null)), $"Avdelningen {name}").Id;

        var unitIds = new Dictionary<string, int>();
        foreach (var u in Units)
            unitIds[u.Title] = Ok(await equipment.CreateAsync(new CreateEquipmentDto(u.Title, u.DisplayName, null, null, areaIds[u.Area], u.Type)),
                $"Enheten {u.Title}").Id;

        // One alarm row per unit and template. Priorities vary a little between units, as they do in a real list.
        var created = new List<(int Id, Template Template, Unit Unit, string Severity)>();
        foreach (var t in Templates)
        foreach (var u in Units.Where(u => u.Type == t.Type && (t.OnlyOn is null || t.OnlyOn.Contains(u.Title))))
        {
            var severity = random.Next(10) == 0 ? Nudge(t.Severity) : t.Severity;
            var result = await alarms.CreateAsync(new CreateAlarmDto(t.Text, t.Code, severity, null, unitIds[u.Title],
                IsAcknowledgeOnly: t.Acknowledge));
            if (result.Status != WriteStatus.Ok) throw new SeedException($"Larmet {t.Code} på {u.Title}: {result.Error}");
            created.Add((result.Alarm!.Id, t, u, severity));
        }

        // Åtgärder: one per key, shared by every alarm row that uses it (the same fault on several units of a type).
        var solutionCount = 0;
        foreach (var (key, text) in SolutionTexts)
        {
            var alarmIds = created.Where(c => c.Template.Solution == key).Select(c => c.Id).ToList();
            if (alarmIds.Count == 0) continue;
            var result = await solutions.CreateAsync(new CreateSolutionDto(text.Title, text.Content, 10, text.Time, AlarmIds: alarmIds));
            if (result.Status != WriteStatus.Ok) throw new SeedException($"Åtgärden {text.Title}: {result.Error}");
            solutionCount++;
        }
        // A second åtgärd on one alarm only, so the numbered list and an unshared åtgärd show too.
        var t901Temp = created.First(c => c.Unit.Title == "T901" && c.Template.Code == "M200.1").Id;
        var extra = await solutions.CreateAsync(new CreateSolutionDto("Byt regulatorns säkring", """
            1. Regulatorn sitter i skåp **U3**.
            2. Byt säkringen F12 (2 A trög). Reservsäkringar finns i skåpdörren.
            """, 20, "10 min", AlarmIds: [t901Temp]));
        if (extra.Status != WriteStatus.Ok) throw new SeedException($"Extra åtgärd: {extra.Error}");
        solutionCount++;

        // Contacts, roles and Kontaktordning, with a unit and an alarm that have their own order.
        var roleIds = new Dictionary<string, int>();
        foreach (var role in People.Select(p => p.Role).Distinct())
            roleIds[role] = Ok(await contacts.CreateRoleAsync(new SaveContactRoleDto(role)), $"Rollen {role}").Id;
        var personIds = new Dictionary<string, int>();
        foreach (var p in People)
            personIds[p.Name] = Ok(await contacts.CreateContactAsync(new SaveContactDto(p.Name, p.Phone, roleIds[p.Role], p.Note)), p.Name).Id;
        int P(string name) => personIds[name];

        await SetOrderAsync(ContactScope.Area, areaIds["Nordlinjen (demo)"], [P("Anna Exempelsson"), P("Erik Testberg"), P("Johan Påhittad")]);
        await SetOrderAsync(ContactScope.Area, areaIds["Sydlinjen (demo)"], [P("Lena Provlund"), P("Mats Fiktivsson"), P("Johan Påhittad"), P("Olle Prövare")]);
        await SetOrderAsync(ContactScope.Area, areaIds["Tvätthallen (demo)"], [P("Karin Låtsas"), P("Johan Påhittad")]);
        await SetOrderAsync(ContactScope.Equipment, unitIds["T903"], [P("Mats Fiktivsson"), P("Lena Provlund")]);
        var flame = created.First(c => c.Unit.Title == "T901" && c.Template.Code == "M202.3").Id;
        await SetOrderAsync(ContactScope.Alarm, flame, [P("Erik Testberg"), P("Sara Demodotter"), P("Anna Exempelsson")]);

        // About a year of incoming alarms: more on weekdays and the day shift, some alarms far more often than others.
        // Days and hours are Swedish time, as Statistik shows them; stored in UTC like real events.
        var eventCount = 0;
        var today = StatisticsService.ToLocal(now).Date;
        var totalWeight = created.Sum(c => c.Template.Weight);
        for (var day = today.AddDays(-363); day <= today; day = day.AddDays(1))
        {
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var count = random.Next(weekend ? 0 : 2, weekend ? 4 : 10);
            var times = Enumerable.Range(0, count)
                .Select(_ => SwedishToUtc(day.AddHours(Hour(random)).AddMinutes(random.Next(60)).AddSeconds(random.Next(60))))
                .Where(at => at <= now)
                .Order()
                .ToList();
            foreach (var at in times)
            {
                var pick = random.Next(totalWeight);
                var alarm = created.First(c => (pick -= c.Template.Weight) < 0);
                await events.RecordAsync(alarm.Id, alarm.Severity, alarm.Unit.Title, alarm.Template.Code ?? "", alarm.Template.Text, null, at);
                eventCount++;
            }
        }

        return new Result(Outcome.Seeded,
            $"Demodata klar: {AreaNames.Length} avdelningar, {Units.Length} enheter, {created.Count} larm, {solutionCount} åtgärder, "
            + $"{People.Length} kontakter och {eventCount} larmhändelser.",
            AreaNames.Length, Units.Length, created.Count, solutionCount, People.Length, eventCount);
    }

    private async Task SetOrderAsync(ContactScope scope, int id, int[] contactIds)
        => Ok(await orders.SetAsync(scope, id, contactIds), $"Kontaktordningen ({scope} {id})");

    /// <summary>One step more or less severe, for variety between units.</summary>
    private static string Nudge(string severity) => severity switch
    {
        Severity.Low => Severity.Medium,
        Severity.Medium => Severity.High,
        Severity.High => Severity.Medium,
        _ => severity
    };

    /// <summary>A Swedish clock time in UTC. A time skipped by the spring clock change moves an hour on.</summary>
    internal static DateTime SwedishToUtc(DateTime local)
    {
        try { return StatisticsService.ToUtc(local); }
        catch (ArgumentException) { return StatisticsService.ToUtc(local.AddHours(1)); }
    }

    /// <summary>Most alarms on the day shift (06–15, peaks at 07 and 14), fewer in the evening, few at night.</summary>
    internal static int Hour(Random random)
    {
        var r = random.Next(100);
        return r switch
        {
            < 12 => 7,
            < 22 => 14,
            < 65 => random.Next(6, 16),
            < 90 => random.Next(16, 23),
            _ => random.Next(0, 6)
        };
    }

    /// <summary>The severities as the app writes them.</summary>
    private static class Severity
    {
        public const string Low = "Låg";
        public const string Medium = "Medel";
        public const string High = "Hög";
        public const string Critical = "Kritisk";
    }
}
