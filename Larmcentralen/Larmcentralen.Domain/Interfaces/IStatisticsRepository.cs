namespace Larmcentralen.Domain.Interfaces;

/// <summary>An alarm event as Statistik counts it: which alarm, when, and its priority when it came in.</summary>
public record StatisticsEvent(int AlarmId, DateTime ReceivedAt, string Severity);

/// <summary>An alarm as it is now in the knowledge base, with its unit, avdelning and how many åtgärder it has.</summary>
public record StatisticsAlarm(int AlarmId, string Title, string Severity, string? AlarmCode, int EquipmentId,
    string EquipmentTitle, string? EquipmentType, string AreaTitle, int SolutionCount);

/// <summary>Read-only queries over the alarm events (kept a year) for Statistik.</summary>
public interface IStatisticsRepository
{
    /// <summary>
    /// Events received from <paramref name="from"/> (inclusive) to <paramref name="to"/> (exclusive). Only events whose
    /// alarm is still in the knowledge base: alarms in the bin (Papperskorg) or erased are left out.
    /// <paramref name="areaId"/> keeps one avdelning. <paramref name="equipmentTypes"/> keeps units whose type is one
    /// of the names; <paramref name="includeUntyped"/> also keeps units without a type (they count as Övrigt).
    /// </summary>
    Task<List<StatisticsEvent>> GetEventsAsync(DateTime from, DateTime to, int? areaId,
        IReadOnlyCollection<string>? equipmentTypes, bool includeUntyped);

    /// <summary>The alarms with these ids that are not in the bin.</summary>
    Task<List<StatisticsAlarm>> GetAlarmsAsync(IReadOnlyCollection<int> alarmIds);

    /// <summary>When the oldest kept event came in, whatever its alarm; null when there are none.</summary>
    Task<DateTime?> GetOldestEventAtAsync();
}
