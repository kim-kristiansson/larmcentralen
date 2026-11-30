namespace Larmcentralen.Application.DTOs;

/// <summary>
/// Statistik for one period (the last <see cref="Days"/> days up to <see cref="To"/>), counted from the alarm events
/// (kept a year). All blocks of the page in one answer. An alarm is always a unit + code: rows are per alarm id, never
/// grouped by text. Times are UTC; weekday, hour and week number are Swedish local time.
/// </summary>
/// <param name="HasPrevious">
/// True when the events reach back over the whole previous period of the same length, so the comparisons mean
/// something. False for 12 months (events are kept a year) and while the server has not collected events that long.
/// </param>
/// <param name="DataSince">When the oldest kept event came in; null when there are none.</param>
/// <param name="Previous">The same totals for the previous period; null when <see cref="HasPrevious"/> is false.</param>
/// <param name="Heatmap">168 counts, Monday 00–01 first, then hour by hour; index = weekday (Monday 0) × 24 + hour.</param>
/// <param name="MissingSolution">The alarms without åtgärd that came in, most often first (at most 10).</param>
/// <param name="MissingSolutionAlarmCount">How many alarms that came in have no åtgärd, also those not listed.</param>
/// <param name="NewAndRising">Empty when <see cref="HasPrevious"/> is false.</param>
public record StatisticsDto(
    int Days,
    DateTime From,
    DateTime To,
    bool HasPrevious,
    DateTime? DataSince,
    StatisticsTotalsDto Current,
    StatisticsTotalsDto? Previous,
    List<StatisticsWeekDto> Weeks,
    List<int> Heatmap,
    List<StatisticsAlarmDto> TopAlarms,
    List<StatisticsUnitGroupDto> UnitGroups,
    List<StatisticsAlarmDto> MissingSolution,
    int MissingSolutionAlarmCount,
    List<StatisticsAlarmDto> NewAndRising);

/// <param name="Total">Alarm events in the period.</param>
/// <param name="HighOrCritical">Of them, those that were Hög or Kritisk when they came in.</param>
/// <param name="WithSolution">Of them, those whose alarm has at least one åtgärd now.</param>
public record StatisticsTotalsDto(int Total, int HighOrCritical, int WithSolution);

/// <summary>An ISO week (Swedish time). <see cref="InProgress"/> for the current week, which isn't over yet.</summary>
public record StatisticsWeekDto(int Year, int Week, DateTime Start, int Count, bool InProgress);

/// <summary>One alarm (unit + code) and how often it came in during the period.</summary>
/// <param name="PreviousCount">In the previous period; null when there is no comparison.</param>
/// <param name="Trend">"new" (none the previous period), "rising" (a clear rise) or null. See StatisticsService.</param>
/// <param name="IsAcknowledgeOnly">A kvitteringslarm: pressing Kvittera is what to do, so it never counts as missing an åtgärd.</param>
public record StatisticsAlarmDto(
    int AlarmId,
    string EquipmentTitle,
    string? AlarmCode,
    string Title,
    string Severity,
    string? EquipmentType,
    string AreaTitle,
    int Count,
    int? PreviousCount,
    int SolutionCount,
    DateTime FirstAt,
    DateTime LastAt,
    string? Trend,
    bool IsAcknowledgeOnly = false);

/// <summary>The units of one type (Härdugn) with the most alarms, most first.</summary>
/// <param name="Label">What the group is called: the type's plural ("Härdugnar") when it has one, else its name.</param>
public record StatisticsUnitGroupDto(string EquipmentType, string Label, int Total, List<StatisticsUnitDto> Units);

public record StatisticsUnitDto(int EquipmentId, string Title, int Count);

/// <summary>
/// Statistik for one unit over the last <see cref="Days"/> days, compared as in <see cref="StatisticsDto"/>. Peers are the
/// other units of the same type (all avdelningar); they and <see cref="SameCode"/> are null when the unit has no type of
/// its own (Övrigt) or is the only unit of its type.
/// </summary>
/// <param name="TypeLabel">The type's plural ("härdugnar") when it has one, else its name; null without a type.</param>
/// <param name="Alarms">Every alarm on the unit that came in during the period, most often first.</param>
/// <param name="Peers">Units of the same type, this one included, with their alarms in the period, most first.</param>
public record UnitStatisticsDto(
    int EquipmentId,
    string Title,
    string? EquipmentType,
    string? TypeLabel,
    int AreaId,
    string AreaTitle,
    int Days,
    DateTime From,
    DateTime To,
    bool HasPrevious,
    DateTime? DataSince,
    StatisticsTotalsDto Current,
    StatisticsTotalsDto? Previous,
    List<StatisticsWeekDto> Weeks,
    List<int> Heatmap,
    List<StatisticsUnitAlarmDto> Alarms,
    List<StatisticsUnitDto>? Peers,
    StatisticsCodeMatrixDto? SameCode);

/// <summary>An alarm on the unit, with its count in each of the last 12 weeks (oldest first, the current week last).</summary>
public record StatisticsUnitAlarmDto(StatisticsAlarmDto Alarm, List<int> LastWeeks);

/// <summary>
/// The unit's most frequent codes (rows) on every unit of the same type (columns): Counts[row][column] is how often the
/// alarm with that code on that unit came in during the period. Same type only, never across types.
/// </summary>
public record StatisticsCodeMatrixDto(List<string> Codes, List<StatisticsUnitDto> Units, List<List<int>> Counts);
