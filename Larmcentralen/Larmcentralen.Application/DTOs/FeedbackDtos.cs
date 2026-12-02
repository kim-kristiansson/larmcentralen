namespace Larmcentralen.Application.DTOs;

// From the operators: votes, synpunkter and förslag. Anyone with a key may send them (the "Contribute" permission);
// only admins read them. Operators never get counts back.

/// <summary>
/// "Hjälpte instruktionen?" Ja (true) or Nej (false), answered on the larm <see cref="AlarmId"/> (required: votes are
/// counted per larm, so per enhet).
/// </summary>
public record CreateVoteDto(bool Helped, int? AlarmId);

/// <summary>
/// A synpunkt after Nej. <see cref="Reason"/> is one of StepFailed, Unclear, MissingStep, WrongForUnit, or null;
/// <see cref="Text"/> is optional. At least one of them. <see cref="AlarmId"/>: the larm it was written on (required).
/// </summary>
public record CreateFeedbackDto(string? Reason, string? Text, int? AlarmId);

/// <summary>
/// A förslag. <see cref="Kind"/> "New" (a new instruktion for <see cref="AlarmId"/>, needs a title) or "Change"
/// (a new text for <see cref="SolutionId"/>, opened from <see cref="AlarmId"/>).
/// </summary>
public record CreateSuggestionDto(
    string Kind,
    int AlarmId,
    int? SolutionId,
    string? Title,
    string? Content,
    string? Note,
    string? AuthorName);

public record SuggestionDto(
    int Id,
    string Kind,
    string Status,
    int AlarmId,
    int? SolutionId,
    string Title,
    string? Content,
    string? Note,
    string? AuthorName,
    DateTime CreatedAt,
    DateTime? ReviewedAt,
    string? RejectReason,
    int? ResultingSolutionId);

/// <summary>
/// Approves a förslag, optionally as edited by the admin ("Redigera och godkänn"). Fields left out keep what the
/// förslag (title, content) or the instruktion (order, time, links) has; an empty <see cref="EstimatedTime"/> clears it.
/// </summary>
public record ApproveSuggestionDto(
    string? Title = null,
    string? Content = null,
    int? SortOrder = null,
    string? EstimatedTime = null,
    List<int>? AlarmIds = null);

public record RejectSuggestionDto(string? Reason);

/// <summary>
/// Ja, Nej and synpunkter for one instruktion on one larm (so one enhet) since the instruktion's current version
/// (<see cref="Since"/>). A shared instruktion has one of these per larm: it can work on one unit and not on another.
/// <see cref="AlarmId"/> null: answers from before they were counted per larm ("okänd enhet").
/// <see cref="NeedsReview"/>: at least <see cref="FeedbackRules.MinNo"/> Nej and more Nej than Ja, on this larm.
/// <see cref="PendingSuggestions"/> counts the förslag for the instruktion as a whole.
/// </summary>
public record SolutionReviewDto(
    int SolutionId,
    int? AlarmId,
    string Title,
    DateTime Since,
    int Yes,
    int No,
    int Feedback,
    int UnreadFeedback,
    int PendingSuggestions,
    bool NeedsReview);

/// <summary>A synpunkt. Only the date (Swedish time), never the time of day, so nobody can tell whose shift it was.</summary>
public record FeedbackItemDto(int Id, int? AlarmId, string? Reason, string? Text, DateOnly CreatedOn, bool IsRead);

/// <summary>
/// One instruktion: a row per larm it is on (<see cref="Units"/>, the same rows as the list), every synpunkt on its
/// current version with the larm it came from, and the förslag waiting for it.
/// </summary>
public record SolutionReviewDetailDto(List<SolutionReviewDto> Units, List<FeedbackItemDto> Feedback, List<SuggestionDto> PendingSuggestions);

/// <summary>For the admin menu's badges. <see cref="NeedsReview"/> counts rows (instruktion on one larm).</summary>
public record FeedbackCountsDto(int PendingSuggestions, int NeedsReview);

public static class FeedbackRules
{
    /// <summary>An instruktion is listed under "Behöver ses över" for a larm from this many Nej there (and more Nej than Ja).</summary>
    public const int MinNo = 3;

    public static bool NeedsReview(int yes, int no) => no >= MinNo && no > yes;
}
