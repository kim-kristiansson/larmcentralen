namespace Larmcentralen.Domain.Interfaces;

/// <summary>An alarm event as Statistik counts it: which alarm, when, and its priority when it came in.</summary>
public record StatisticsEvent(int AlarmId, DateTime ReceivedAt, string Severity);

/// <summary>An alarm as it is now in the knowledge base, with its unit, avdelning and how many åtgärder it has,
/// and whether it is a kvitteringslarm (acknowledged on the panel first).</summary>
public record StatisticsAlarm(int AlarmId, string Title, string Severity, string? AlarmCode, int EquipmentId,
    string EquipmentTitle, string? EquipmentType, string AreaTitle, int SolutionCount, bool IsAcknowledgeOnly = false);

/// <summary>Read-only queries over the alarm events (kept a year) for Statistik.</summary>
public interface IStatisticsRepository
{
    /// <summary>
    /// Events received from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive). Only events whose
    /// alarm is still in the knowledge base: alarms in the bin (Papperskorg) or erased are left out.
    /// <paramref name="areaId"/> keeps one avdelning. <paramref name="equipmentTypes"/> keeps units whose type is one of
    /// the names, or with <paramref name="otherThan"/> the units whose type is none of them or missing (Övrigt).
    /// </summary>
    Task<List<StatisticsEvent>> GetEventsAsync(DateTime from, DateTime to, int? areaId,
        IReadOnlyCollection<string>? equipmentTypes, bool otherThan);

    /// <summary>The alarms with these ids that are not in the bin.</summary>
    Task<List<StatisticsAlarm>> GetAlarmsAsync(IReadOnlyCollection<int> alarmIds);

    /// <summary>Events from <paramref name="from"/> to <paramref name="to"/> on alarms of these units (none in the bin).</summary>
    Task<List<StatisticsEvent>> GetEventsForUnitsAsync(DateTime from, DateTime to, IReadOnlyCollection<int> equipmentIds);

    /// <summary>When the oldest kept event came in, whatever its alarm; null when there are none.</summary>
    Task<DateTime?> GetOldestEventAtAsync();

    /// <summary>The unit; null when there is none or it is in the bin.</summary>
    Task<StatisticsUnitInfo?> GetUnitAsync(int equipmentId);

    /// <summary>Every unit that is not in the bin.</summary>
    Task<List<StatisticsUnitInfo>> GetUnitsAsync();
}

/// <summary>A unit as Statistik shows it: designation, type name (as stored on the unit) and avdelning.</summary>
public record StatisticsUnitInfo(int EquipmentId, string Title, string? EquipmentType, int AreaId, string AreaTitle);
