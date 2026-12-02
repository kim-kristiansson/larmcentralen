namespace Larmcentralen.Application.DTOs;

// From the operators: votes, synpunkter and förslag. Anyone with a key may send them (the "Contribute" permission);
// only admins read them. Operators never get counts back.

/// <summary>"Hjälpte instruktionen?" Ja (true) or Nej (false).</summary>
public record CreateVoteDto(bool Helped);

/// <summary>
/// A synpunkt after Nej. <see cref="Reason"/> is one of StepFailed, Unclear, MissingStep, WrongForUnit, or null;
/// <see cref="Text"/> is optional. At least one of them.
/// </summary>
public record CreateFeedbackDto(string? Reason, string? Text);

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
/// Ja, Nej and synpunkter for one instruktion since its current version (<see cref="Since"/>).
/// <see cref="NeedsReview"/>: at least <see cref="FeedbackRules.MinNo"/> Nej and more Nej than Ja.
/// </summary>
public record SolutionReviewDto(
    int SolutionId,
    string Title,
    DateTime Since,
    int Yes,
    int No,
    int Feedback,
    int UnreadFeedback,
    int PendingSuggestions,
    bool NeedsReview);

/// <summary>A synpunkt. Only the date (Swedish time), never the time of day, so nobody can tell whose shift it was.</summary>
public record FeedbackItemDto(int Id, string? Reason, string? Text, DateOnly CreatedOn, bool IsRead);

public record SolutionReviewDetailDto(SolutionReviewDto Review, List<FeedbackItemDto> Feedback, List<SuggestionDto> PendingSuggestions);

/// <summary>For the admin menu's badges.</summary>
public record FeedbackCountsDto(int PendingSuggestions, int NeedsReview);

public static class FeedbackRules
{
    /// <summary>An instruktion is listed under "Behöver ses över" from this many Nej (and more Nej than Ja).</summary>
    public const int MinNo = 3;

    public static bool NeedsReview(int yes, int no) => no >= MinNo && no > yes;
}
