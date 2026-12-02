namespace Larmcentralen.Domain.Entities;

/// <summary>
/// "Hjälpte instruktionen?" Ja or Nej from an operator. Anonymous: no person or device is stored. Counted per
/// version of the instruktion (<see cref="SolutionVersion"/>), so the count starts again after every edit.
/// </summary>
public class SolutionVote
{
    public int Id { get; set; }
    public int SolutionId { get; set; }

    /// <summary>
    /// The larm (so the enhet) it was answered on: a shared instruktion can work on one unit and not on another, so
    /// votes are counted per larm. Always set for new votes; null only for votes from before that (shown as "okänd
    /// enhet") or when the larm has been deleted since.
    /// </summary>
    public int? AlarmId { get; set; }

    public bool Helped { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The instruktion's <see cref="Solution.Version"/> when the vote was given.</summary>
    public DateTime SolutionVersion { get; set; }
}

/// <summary>Why an instruktion didn't help. The texts are the ones the operator taps.</summary>
public enum FeedbackReason
{
    /// <summary>Ett steg fungerade inte</summary>
    StepFailed = 1,
    /// <summary>Svår att förstå</summary>
    Unclear = 2,
    /// <summary>Saknar ett steg</summary>
    MissingStep = 3,
    /// <summary>Stämmer inte för den här enheten</summary>
    WrongForUnit = 4
}

/// <summary>
/// A synpunkt after Nej: a quick reason and/or a short text. Anonymous like the votes, and read only by admins
/// ("Behöver ses över").
/// </summary>
public class SolutionFeedback
{
    public const int MaxTextLength = 1000;

    public int Id { get; set; }
    public int SolutionId { get; set; }

    /// <summary>The larm it was written on, as for <see cref="SolutionVote.AlarmId"/>.</summary>
    public int? AlarmId { get; set; }

    public FeedbackReason? Reason { get; set; }
    public string? Text { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Set when an admin marks it as read.</summary>
    public DateTime? ReadAt { get; set; }

    /// <summary>The instruktion's <see cref="Solution.Version"/> when it was written.</summary>
    public DateTime SolutionVersion { get; set; }
}

public enum SuggestionKind
{
    /// <summary>A new instruktion for a larm (often one that has none).</summary>
    New,
    /// <summary>A new text for an existing instruktion.</summary>
    Change
}

public enum SuggestionStatus { Pending, Approved, Rejected }

/// <summary>
/// An operator's förslag: a new instruktion or a change to one. Nothing reaches the knowledge base until an admin
/// approves it. <see cref="AuthorName"/> is optional and shown only to reviewers.
/// </summary>
public class SolutionSuggestion
{
    public const int MaxTitleLength = 300;
    public const int MaxContentLength = 50_000;
    public const int MaxNoteLength = 500;
    public const int MaxAuthorLength = 100;
    public const int MaxRejectReasonLength = 500;

    public int Id { get; set; }
    public SuggestionKind Kind { get; set; }

    /// <summary>The larm it was written from. A new instruktion is linked to it when approved.</summary>
    public int AlarmId { get; set; }

    /// <summary>The instruktion to change (Change only). Null when it has been deleted since.</summary>
    public int? SolutionId { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Markdown, as from the editor.</summary>
    public string? Content { get; set; }

    /// <summary>"Vad har du ändrat?"</summary>
    public string? Note { get; set; }

    public string? AuthorName { get; set; }
    public SuggestionStatus Status { get; set; } = SuggestionStatus.Pending;
    public string? RejectReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }

    /// <summary>The instruktion it became (or changed) when approved.</summary>
    public int? ResultingSolutionId { get; set; }
}
