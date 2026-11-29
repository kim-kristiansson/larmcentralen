namespace Larmcentralen.Client.Core.Models;

/// <summary>One line in "Ändra även på": what saving would do to that unit's alarm. <see cref="Changes"/> false: it already has it.</summary>
public record FieldChange(string Text, bool Changes);

/// <summary>
/// What was changed in Redigera larm, compared with the alarm as it was loaded: only these fields are copied to the
/// same code on other units ("Ändra även på"). Prioritet, Kvitteringslarm and Beskrivning only; the text, code and unit
/// are each alarm's own and never copied. Null (or <see cref="DescriptionChanged"/> false): unchanged, not copied.
/// </summary>
public sealed record AlarmFieldEdit(string? Severity, bool? IsAcknowledgeOnly, bool DescriptionChanged, string? Description)
{
    /// <summary>The changes from <paramref name="loaded"/> to the form's values. Descriptions are compared trimmed, empty as none.</summary>
    public static AlarmFieldEdit From(Alarm loaded, string severity, bool isAcknowledgeOnly, string? description)
    {
        var newDescription = Clean(description);
        return new AlarmFieldEdit(
            severity == loaded.Severity ? null : severity,
            isAcknowledgeOnly == loaded.IsAcknowledgeOnly ? null : isAcknowledgeOnly,
            newDescription != Clean(loaded.Description),
            newDescription);
    }

    /// <summary>True when there is anything to copy.</summary>
    public bool Any => Severity is not null || IsAcknowledgeOnly is not null || DescriptionChanged;

    public CopyAlarmFieldsRequest ToRequest(IReadOnlyList<int> alarmIds)
        => new(alarmIds, Severity, IsAcknowledgeOnly, DescriptionChanged, DescriptionChanged ? Description : null);

    /// <summary>
    /// What saving would do to <paramref name="target"/>: "Prioritet Hög → Kritisk", "Kvitteringslarm av → på",
    /// "Beskrivning ändras"; a field it already has is "Prioritet redan Kritisk" (<see cref="FieldChange.Changes"/> false).
    /// </summary>
    public IReadOnlyList<FieldChange> ChangesFor(Alarm target)
    {
        var list = new List<FieldChange>();
        if (Severity is { } severity)
            list.Add(target.Severity == severity
                ? new FieldChange($"Prioritet redan {severity}", false)
                : new FieldChange($"Prioritet {target.Severity} → {severity}", true));
        if (IsAcknowledgeOnly is { } ack)
            list.Add(target.IsAcknowledgeOnly == ack
                ? new FieldChange($"Kvitteringslarm redan {OnOff(ack)}", false)
                : new FieldChange($"Kvitteringslarm {OnOff(target.IsAcknowledgeOnly)} → {OnOff(ack)}", true));
        if (DescriptionChanged)
        {
            var current = Clean(target.Description);
            list.Add(current == Description
                ? new FieldChange(Description is null ? "Beskrivning redan tom" : "Beskrivning redan densamma", false)
                : new FieldChange(Description is null ? "Beskrivningen tas bort" : "Beskrivning ändras", true));
        }
        return list;
    }

    private static string OnOff(bool on) => on ? "på" : "av";

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>"T101", "T101 och T102", "T102, T101 och T103".</summary>
    public static string JoinSwedish(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} och {items[^1]}"
    };
}
