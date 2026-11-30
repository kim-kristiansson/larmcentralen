using System.Globalization;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>
/// Statistik from the alarm events (<see cref="AlarmEvent"/>, kept a year). Rows are per alarm id: an alarm is a unit +
/// code, so M200.1 on T101 and M200.1 on T102 are two rows, and alarm texts are never compared. Events whose alarm is in
/// the bin (Papperskorg) or erased are left out: there is nothing to open or document for them any more.
/// </summary>
public class StatisticsService(IStatisticsRepository repo, IEquipmentTypeRepository types) : IStatisticsService
{
    public const int MaxDays = 365;
    public const int TopCount = 10;
    public const int MissingSolutionCount = 10;
    public const int NewAndRisingCount = 10;
    public const int UnitsPerType = 5;

    /// <summary>The weekly chart shows at least this many weeks, and more when the period is longer.</summary>
    public const int MinWeeks = 12;

    /// <summary>"Ökar" (rising): the alarm came in at least this many more times than the previous period ...</summary>
    public const int RisingMinIncrease = 5;

    /// <summary>... and at least this many times as often (1.5 = +50 %). Both must hold, so 1 → 3 or 40 → 46 is no rise.</summary>
    public const double RisingMinRatio = 1.5;

    public const string TrendNew = "new";
    public const string TrendRising = "rising";

    private static readonly TimeZoneInfo Swedish = FindSwedishTimeZone();

    public async Task<StatisticsDto?> GetAsync(int days, int? areaId, int? equipmentTypeId, DateTime? now = null)
    {
        days = Math.Clamp(days, 1, MaxDays);
        var to = now ?? DateTime.UtcNow;
        var from = to.AddDays(-days);
        var previousFrom = from.AddDays(-days);

        var allTypes = await types.GetAllAsync();
        List<string>? typeNames = null;
        var other = false;
        if (equipmentTypeId is { } typeId)
        {
            var type = allTypes.FirstOrDefault(t => t.Id == typeId);
            if (type is null) return null;
            // Övrigt is every unit without one of the other types, as in the apps' filter.
            other = type.IsOther;
            typeNames = other ? allTypes.Where(t => !t.IsOther).Select(t => t.Name).ToList() : [type.Name];
        }

        var weeks = WeekStarts(to, days);
        var fetchFrom = weeks[0] < previousFrom ? weeks[0] : previousFrom;
        var events = await repo.GetEventsAsync(fetchFrom, to, areaId, typeNames, other);

        var oldest = await repo.GetOldestEventAtAsync();
        // Only compare with a previous period the events fully cover; otherwise everything would look new.
        var hasPrevious = oldest is { } o && o <= previousFrom;

        var current = events.Where(e => e.ReceivedAt >= from).ToList();
        var previous = events.Where(e => e.ReceivedAt >= previousFrom && e.ReceivedAt < from).ToList();

        var alarms = (await repo.GetAlarmsAsync(events.Select(e => e.AlarmId).Distinct().ToList()))
            .ToDictionary(a => a.AlarmId);
        var previousCounts = previous.GroupBy(e => e.AlarmId).ToDictionary(g => g.Key, g => g.Count());

        var rows = current.GroupBy(e => e.AlarmId)
            .Where(g => alarms.ContainsKey(g.Key))
            .Select(g => ToRow(alarms[g.Key], g.ToList(), hasPrevious ? previousCounts.GetValueOrDefault(g.Key) : null))
            .OrderByDescending(r => r.Count).ThenByDescending(r => SeverityRank(r.Severity))
            .ThenBy(r => r.EquipmentTitle, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.AlarmCode, StringComparer.Ordinal)
            .ToList();

        var missing = rows.Where(r => !IsDocumented(alarms[r.AlarmId])).ToList();

        var newAndRising = hasPrevious
            ? rows.Where(r => r.Trend is not null)
                .OrderByDescending(r => r.Count - (r.PreviousCount ?? 0)).ThenByDescending(r => r.Count)
                .Take(NewAndRisingCount).ToList()
            : [];

        return new StatisticsDto(
            days, from, to, hasPrevious, oldest,
            Totals(current, alarms),
            hasPrevious ? Totals(previous, alarms) : null,
            Weeks(weeks, events),
            Heatmap(current),
            rows.Take(TopCount).ToList(),
            UnitGroups(rows, alarms, allTypes),
            missing.Take(MissingSolutionCount).ToList(),
            missing.Count,
            newAndRising);
    }

    /// <summary>The unit's own most frequent codes compared with the other units of its type.</summary>
    public const int SameCodeCount = 5;

    /// <summary>The sparkline in the unit's alarm table covers this many weeks.</summary>
    public const int SparklineWeeks = 12;

    public async Task<UnitStatisticsDto?> GetUnitAsync(int equipmentId, int days, DateTime? now = null)
    {
        if (await repo.GetUnitAsync(equipmentId) is not { } unit) return null;
        days = Math.Clamp(days, 1, MaxDays);
        var to = now ?? DateTime.UtcNow;
        var from = to.AddDays(-days);
        var previousFrom = from.AddDays(-days);

        var allTypes = await types.GetAllAsync();
        // Peers: units of the same type in every avdelning. A unit without a type of its own (Övrigt) has none to compare.
        var type = FindType(allTypes, unit.EquipmentType) is { IsOther: false } t ? t : null;
        var peerUnits = type is null
            ? [unit]
            : (await repo.GetUnitsAsync()).Where(u => FindType(allTypes, u.EquipmentType)?.Id == type.Id).ToList();
        var hasPeers = peerUnits.Count > 1;

        var weeks = WeekStarts(to, days);
        var fetchFrom = weeks[0] < previousFrom ? weeks[0] : previousFrom;
        var events = await repo.GetEventsForUnitsAsync(fetchFrom, to, peerUnits.Select(u => u.EquipmentId).ToList());
        var alarms = (await repo.GetAlarmsAsync(events.Select(e => e.AlarmId).Distinct().ToList())).ToDictionary(a => a.AlarmId);
        events = events.Where(e => alarms.ContainsKey(e.AlarmId)).ToList();

        var oldest = await repo.GetOldestEventAtAsync();
        var hasPrevious = oldest is { } o && o <= previousFrom;

        var own = events.Where(e => alarms[e.AlarmId].EquipmentId == unit.EquipmentId).ToList();
        var current = own.Where(e => e.ReceivedAt >= from).ToList();
        var previous = own.Where(e => e.ReceivedAt >= previousFrom && e.ReceivedAt < from).ToList();
        var previousCounts = previous.GroupBy(e => e.AlarmId).ToDictionary(g => g.Key, g => g.Count());
        var sparkWeeks = weeks.TakeLast(SparklineWeeks).ToList();

        var rows = current.GroupBy(e => e.AlarmId)
            .Select(g => new StatisticsUnitAlarmDto(
                ToRow(alarms[g.Key], g.ToList(), hasPrevious ? previousCounts.GetValueOrDefault(g.Key) : null),
                Weeks(sparkWeeks, own.Where(e => e.AlarmId == g.Key).ToList()).Select(w => w.Count).ToList()))
            .OrderByDescending(r => r.Alarm.Count).ThenByDescending(r => SeverityRank(r.Alarm.Severity))
            .ThenBy(r => r.Alarm.AlarmCode, StringComparer.Ordinal)
            .ToList();

        List<StatisticsUnitDto>? peers = null;
        StatisticsCodeMatrixDto? sameCode = null;
        if (hasPeers)
        {
            var inPeriod = events.Where(e => e.ReceivedAt >= from).ToList();
            peers = peerUnits
                .Select(u => new StatisticsUnitDto(u.EquipmentId, u.Title, inPeriod.Count(e => alarms[e.AlarmId].EquipmentId == u.EquipmentId)))
                .OrderByDescending(u => u.Count).ThenBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            // Rows: the unit's own codes, most frequent first. The same code on another unit of the type is that unit's
            // own alarm (unit + code), counted on its own.
            var codes = rows.Where(r => r.Alarm.AlarmCode is not null)
                .GroupBy(r => r.Alarm.AlarmCode!)
                .OrderByDescending(g => g.Sum(r => r.Alarm.Count)).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => g.Key).Take(SameCodeCount).ToList();
            var columns = peers.OrderBy(u => u.Title, NaturalTitleOrder.Instance).ToList();
            var counts = codes.Select(code => columns.Select(u => inPeriod.Count(e =>
                    alarms[e.AlarmId].EquipmentId == u.EquipmentId
                    && string.Equals(alarms[e.AlarmId].AlarmCode, code, StringComparison.OrdinalIgnoreCase))).ToList())
                .ToList();
            if (codes.Count > 0) sameCode = new StatisticsCodeMatrixDto(codes, columns, counts);
        }

        return new UnitStatisticsDto(
            unit.EquipmentId, unit.Title, type?.Name, type is null ? null : LabelOf(type), unit.AreaId, unit.AreaTitle,
            days, from, to, hasPrevious, oldest,
            Totals(current, alarms),
            hasPrevious ? Totals(previous, alarms) : null,
            Weeks(weeks, own),
            Heatmap(current),
            rows, peers, sameCode);
    }

    private static EquipmentType? FindType(List<EquipmentType> allTypes, string? name)
        => string.IsNullOrWhiteSpace(name)
            ? null
            : allTypes.FirstOrDefault(t => string.Equals(t.Name.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    private static string LabelOf(EquipmentType type)
        => string.IsNullOrWhiteSpace(type.PluralName) ? type.Name.Trim() : type.PluralName.Trim();

    /// <summary>T2 before T10, as people read designations.</summary>
    private sealed class NaturalTitleOrder : IComparer<string>
    {
        public static readonly NaturalTitleOrder Instance = new();

        public int Compare(string? x, string? y)
            => string.Compare(x, y, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
    }

    /// <summary>
    /// Whether an operator who gets the alarm has something to go on: at least one åtgärd, or it is a kvitteringslarm
    /// (what to do is press Kvittera on the panel).
    /// </summary>
    private static bool IsDocumented(StatisticsAlarm alarm) => alarm.SolutionCount > 0 || alarm.IsAcknowledgeOnly;

    /// <summary>"new": none the previous period. "rising": see <see cref="RisingMinIncrease"/> and <see cref="RisingMinRatio"/>.</summary>
    public static string? TrendFor(int count, int previousCount)
    {
        if (count <= 0) return null;
        if (previousCount == 0) return TrendNew;
        return count - previousCount >= RisingMinIncrease && count >= previousCount * RisingMinRatio ? TrendRising : null;
    }

    private static StatisticsAlarmDto ToRow(StatisticsAlarm a, List<StatisticsEvent> events, int? previousCount)
        => new(a.AlarmId, a.EquipmentTitle, a.AlarmCode, a.Title, a.Severity, a.EquipmentType, a.AreaTitle, events.Count,
            previousCount, a.SolutionCount, events.Min(e => e.ReceivedAt), events.Max(e => e.ReceivedAt),
            previousCount is { } p ? TrendFor(events.Count, p) : null, a.IsAcknowledgeOnly);

    /// <summary>Events whose alarm is gone (binned since) are not counted, as in the rows.</summary>
    private static StatisticsTotalsDto Totals(List<StatisticsEvent> events, Dictionary<int, StatisticsAlarm> alarms)
    {
        var kept = events.Where(e => alarms.ContainsKey(e.AlarmId)).ToList();
        return new StatisticsTotalsDto(kept.Count,
            kept.Count(e => e.Severity is "Hög" or "Kritisk"),
            kept.Count(e => IsDocumented(alarms[e.AlarmId])));
    }

    /// <summary>The Monday (00:00 Swedish time, as UTC) of each week shown, oldest first; the last is the current week.</summary>
    private static List<DateTime> WeekStarts(DateTime nowUtc, int days)
    {
        var count = Math.Max(MinWeeks, (int)Math.Ceiling(days / 7.0) + 1);
        var today = ToLocal(nowUtc).Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return Enumerable.Range(0, count).Select(i => ToUtc(monday.AddDays(-7 * (count - 1 - i)))).ToList();
    }

    private static List<StatisticsWeekDto> Weeks(List<DateTime> starts, List<StatisticsEvent> events)
    {
        var result = new List<StatisticsWeekDto>(starts.Count);
        for (var i = 0; i < starts.Count; i++)
        {
            var start = starts[i];
            var end = i + 1 < starts.Count ? starts[i + 1] : DateTime.MaxValue;
            var local = ToLocal(start);
            result.Add(new StatisticsWeekDto(ISOWeek.GetYear(local), ISOWeek.GetWeekOfYear(local), start,
                events.Count(e => e.ReceivedAt >= start && e.ReceivedAt < end), i == starts.Count - 1));
        }
        return result;
    }

    private static List<int> Heatmap(List<StatisticsEvent> events)
    {
        var cells = new int[7 * 24];
        foreach (var e in events)
        {
            var local = ToLocal(e.ReceivedAt);
            cells[((int)local.DayOfWeek + 6) % 7 * 24 + local.Hour]++;
        }
        return [.. cells];
    }

    private static List<StatisticsUnitGroupDto> UnitGroups(List<StatisticsAlarmDto> rows,
        Dictionary<int, StatisticsAlarm> alarms, List<EquipmentType> allTypes)
    {
        // A unit without a known type counts as Övrigt, as in the apps.
        string TypeOf(StatisticsAlarm a)
            => FindType(allTypes, a.EquipmentType) is { IsOther: false } t ? t.Name.Trim() : EquipmentType.OtherName;

        string LabelFor(string name) => FindType(allTypes, name) is { } t ? LabelOf(t) : name;

        return rows
            .GroupBy(r => alarms[r.AlarmId].EquipmentId)
            .Select(g => (Type: TypeOf(alarms[g.First().AlarmId]),
                Unit: new StatisticsUnitDto(g.Key, g.First().EquipmentTitle, g.Sum(r => r.Count))))
            .GroupBy(u => u.Type, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new StatisticsUnitGroupDto(g.Key, LabelFor(g.Key), g.Sum(u => u.Unit.Count),
                g.Select(u => u.Unit).OrderByDescending(u => u.Count)
                    .ThenBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase).Take(UnitsPerType).ToList()))
            // Biggest type first; Övrigt last, as in the other lists.
            .OrderBy(g => EquipmentType.IsOtherName(g.EquipmentType)).ThenByDescending(g => g.Total)
            .ThenBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static int SeverityRank(string severity) => severity switch
    {
        "Låg" => 0,
        "Hög" => 2,
        "Kritisk" => 3,
        _ => 1
    };

    internal static DateTime ToLocal(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Swedish);

    internal static DateTime ToUtc(DateTime local)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Swedish);

    private static TimeZoneInfo FindSwedishTimeZone()
    {
        foreach (var id in new[] { "Europe/Stockholm", "W. Europe Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) return zone;
        return TimeZoneInfo.Local;
    }
}
