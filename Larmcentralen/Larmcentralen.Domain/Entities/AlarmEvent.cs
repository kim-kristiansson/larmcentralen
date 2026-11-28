namespace Larmcentralen.Domain.Entities;

/// <summary>
/// An alarm that came in by SMS. The apps list them under Aviseringar (and will notify phones), and Statistik
/// counts them. Kept <see cref="KeptFor"/>: older ones are pruned whenever one is added. The alarm's details are
/// copied as they were when it came in, so a later change or removal doesn't change the history.
/// </summary>
public class AlarmEvent
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(365);

    /// <summary>Only grows, so an app asks for everything after the last id it has seen.</summary>
    public int Id { get; set; }

    /// <summary>The alarm in the knowledge base. No foreign key: the alarm may be removed while the event is kept.</summary>
    public int AlarmId { get; set; }

    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The alarm's priority when it came in.</summary>
    public string Severity { get; set; } = "Låg";

    /// <summary>The unit's title (T102).</summary>
    public string EquipmentTitle { get; set; } = string.Empty;

    /// <summary>The alarm code (M206.6).</summary>
    public string AlarmCode { get; set; } = string.Empty;

    /// <summary>The alarm's title in the knowledge base.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The text from the SMS after the code.</summary>
    public string? Description { get; set; }
}
