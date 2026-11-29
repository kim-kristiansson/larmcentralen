namespace Larmcentralen.Domain.Entities;

/// <summary>
/// Settings for incoming alarm SMS (one row, <see cref="SingletonId"/>). The plant's alarm system (OCSS) sends its
/// alarms by SMS to a 46elks number, and the API fetches them from 46elks (or 46elks posts them to the webhook). Only SMS from one of
/// <see cref="Senders"/> to <see cref="ElksNumber"/> are acted on. Numbers are stored in international form
/// (<see cref="SwedishPhoneNumber.Normalise"/>).
///
/// Not an alarm log: only the last SMS is kept, so an admin can see that SMS arrive and why one was turned away.
/// </summary>
public class SmsSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>The 46elks number the alarms are sent to. Null until set: then every SMS is turned away.</summary>
    public string? ElksNumber { get; set; }

    /// <summary>The numbers the alarm system sends from, each with a name. Empty: every SMS is turned away.</summary>
    public List<SmsSender> Senders { get; set; } = [];

    /// <summary>The sender with this number (international form), or null.</summary>
    public SmsSender? SenderFor(string? number) => number is null ? null : Senders.FirstOrDefault(s => s.Number == number);

    /// <summary>
    /// The company's own 46elks API username (best a subaccount's). The only 46elks login: until it is set, nothing
    /// is fetched from 46elks.
    /// </summary>
    public string? ElksUsername { get; set; }

    /// <summary>
    /// Its API password, encrypted by the API (ASP.NET Data Protection). Never sent to the app, never synced.
    /// </summary>
    public string? ElksPasswordProtected { get; set; }

    /// <summary>When the 46elks login was last saved or changed.</summary>
    public DateTime? LoginChangedAt { get; set; }

    /// <summary>
    /// The last "Testa anslutningen": when, whether it worked and what it said (Swedish). Cleared when the login or the
    /// 46elks number changes, since it no longer says anything about them.
    /// </summary>
    public DateTime? LastTestAt { get; set; }
    public bool LastTestOk { get; set; }
    public List<string> LastTestMessages { get; set; } = [];

    public DateTime? UpdatedAt { get; set; }

    /// <summary>When the last SMS came in.</summary>
    public DateTime? LastSmsAt { get; set; }

    /// <summary>Who sent it, as 46elks gave it.</summary>
    public string? LastSmsFrom { get; set; }

    /// <summary>What happened to it, in Swedish (shown to admins).</summary>
    public string? LastSmsResult { get; set; }

    /// <summary>Whether it was accepted (from a known sender, to the right number).</summary>
    public bool LastSmsAccepted { get; set; }

    /// <summary>
    /// Fetching from 46elks' SMS history: incoming SMS created after this (UTC, 46elks' clock) are new. Null until
    /// the first fetch, which only sets it, so old SMS in the history are never acted on.
    /// </summary>
    public DateTime? FetchedUntil { get; set; }

    /// <summary>When the API last asked 46elks for new SMS.</summary>
    public DateTime? LastFetchAt { get; set; }

    /// <summary>Why the last fetch failed (Swedish), or null when it worked.</summary>
    public string? LastFetchError { get; set; }
}

/// <summary>A number the alarm system sends from, with a name for people ("OCSS SQ-linjen"). Kept as JSON in SmsSettings.</summary>
public class SmsSender
{
    public const int MaxNameLength = 60;

    public string Name { get; set; } = string.Empty;

    /// <summary>International form (+46…).</summary>
    public string Number { get; set; } = string.Empty;
}
