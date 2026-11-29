namespace Larmcentralen.Domain.Entities;

/// <summary>What became of an incoming SMS.</summary>
public enum IncomingSmsResult
{
    /// <summary>From the alarm system, in the alarm format: handled as an alarm (or why it couldn't be).</summary>
    Accepted,

    /// <summary>From the alarm system but not in the alarm format: kept word for word so the format can be added.</summary>
    Unrecognised,

    /// <summary>Turned away: an unknown sender, another number, or the numbers aren't set yet.</summary>
    Rejected,
}

/// <summary>
/// Every SMS that reached the server (fetched from 46elks or through the webhook), for the "Inkomna SMS" list under
/// SMS-larm. Kept <see cref="KeptFor"/> like the alarm events; of the <see cref="IncomingSmsResult.Unrecognised"/>
/// ones only the latest <see cref="MaxUnrecognised"/>. Admin only, not synced. Nothing secret is stored.
/// </summary>
public class IncomingSms
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(365);
    public const int MaxUnrecognised = 200;

    public int Id { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The sender, as 46elks gave it.</summary>
    public string? From { get; set; }

    /// <summary>The exact text.</summary>
    public string Message { get; set; } = string.Empty;

    public IncomingSmsResult Result { get; set; }

    /// <summary>What happened, in Swedish (the same text as the last-SMS line on the admin page).</summary>
    public string ResultText { get; set; } = string.Empty;

    /// <summary>For an alarm: the unit (T102), the code (M206.6) and the alarm's title in the knowledge base.</summary>
    public string? EquipmentTitle { get; set; }
    public string? AlarmCode { get; set; }
    public string? AlarmTitle { get; set; }

    /// <summary>For an alarm: the alarm in the knowledge base (no foreign key, like the alarm events).</summary>
    public int? AlarmId { get; set; }
}
