namespace Larmcentralen.Domain.Entities;

/// <summary>
/// An alarm that just came in by SMS, so the apps can show a notification. Not an alarm log: only the last
/// <see cref="KeptFor"/> and at most <see cref="MaxKept"/> are kept, pruned whenever one is added. The alarm's
/// details are copied as they were when it came in, so a later change or removal doesn't change the notification.
/// </summary>
public class AlarmEvent
{
    public const int MaxKept = 500;
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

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
