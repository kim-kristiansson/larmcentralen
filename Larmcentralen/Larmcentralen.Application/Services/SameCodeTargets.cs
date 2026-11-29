using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>
/// Which alarms a one-time copy from an alarm may go to ("Ändra även på", "Använd samma ordning på andra …"): the same
/// alarm code on other units of the same type. Never across types, never on "Övrigt" units, never for an alarm without
/// a code. Every target must pass, or nothing is copied.
/// </summary>
public static class SameCodeTargets
{
    /// <summary>
    /// The source alarm and the target alarms (tracked, with their units), or why not. Null source: the alarm doesn't
    /// exist (or is in the bin). Binned targets are hidden by the query filters, so they count as missing.
    /// </summary>
    public static async Task<(Alarm? Source, List<Alarm> Targets, string? Error)> ResolveAsync(
        IAlarmRepository alarms, int sourceId, IReadOnlyList<int>? targetIds)
    {
        var source = await alarms.GetByIdWithDetailsAsync(sourceId);
        if (source is null) return (null, [], null);

        var ids = targetIds ?? [];
        if (ids.Count == 0) return (source, [], "Välj minst ett larm att kopiera till.");
        if (ids.Distinct().Count() != ids.Count) return (source, [], "Samma larm står två gånger.");
        if (ids.Contains(sourceId)) return (source, [], "Larmet kan inte kopieras till sig självt.");

        var type = AlarmText.TypeFor(source.Equipment.EquipmentType);
        if (source.AlarmCodeId is null || type == AlarmText.OtherType)
            return (source, [], "Det här larmet har inga larm med samma kod på andra enheter av samma typ.");

        var targets = await alarms.GetByIdsAsync(ids.ToList());
        if (targets.Count != ids.Count)
            return (source, [], "Ett av larmen finns inte längre. Ladda om sidan.");
        foreach (var target in targets)
        {
            if (target.AlarmCodeId != source.AlarmCodeId)
                return (source, [], $"{target.Equipment.Title} har inte samma larmkod.");
            if (target.EquipmentId == source.EquipmentId
                || !string.Equals(AlarmText.TypeFor(target.Equipment.EquipmentType), type, StringComparison.CurrentCultureIgnoreCase))
                return (source, [], $"{target.Equipment.Title} är inte samma typ av enhet.");
        }
        return (source, targets, null);
    }
}
