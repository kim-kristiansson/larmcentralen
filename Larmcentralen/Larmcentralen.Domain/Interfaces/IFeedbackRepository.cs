using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

/// <summary>How many Ja or Nej one version of an instruktion got on one larm (null: from before votes were per larm).</summary>
public record VoteCount(int SolutionId, int? AlarmId, DateTime SolutionVersion, bool Helped, int Count);

/// <summary>Votes, synpunkter and förslag from operators.</summary>
public interface IFeedbackRepository
{
    Task AddVoteAsync(SolutionVote vote);
    Task AddFeedbackAsync(SolutionFeedback feedback);
    Task AddSuggestionAsync(SolutionSuggestion suggestion);

    /// <summary>Tracked, so it can be approved or rejected.</summary>
    Task<SolutionSuggestion?> GetSuggestionAsync(int id);

    /// <summary>Newest first; all when <paramref name="status"/> is null.</summary>
    Task<List<SolutionSuggestion>> GetSuggestionsAsync(SuggestionStatus? status);

    Task<int> CountPendingSuggestionsAsync();

    /// <summary>Votes grouped by instruktion, larm, version and answer.</summary>
    Task<List<VoteCount>> GetVoteCountsAsync();

    /// <summary>Synpunkter, newest first; for one instruktion when <paramref name="solutionId"/> is set.</summary>
    Task<List<SolutionFeedback>> GetFeedbackAsync(int? solutionId);

    /// <summary>
    /// Marks unread synpunkter on the instruktion as read: those written on <paramref name="alarmId"/>, or all when it is
    /// null. Returns how many.
    /// </summary>
    Task<int> MarkFeedbackReadAsync(int solutionId, int? alarmId, DateTime at);

    /// <summary>
    /// After a larm got its own copy of a shared instruktion: moves the votes and synpunkter given on that larm for the
    /// current version to the copy, so they count for the copy. Saves at once.
    /// </summary>
    Task MoveToCopyAsync(int alarmId, int fromSolutionId, DateTime fromVersion, int toSolutionId, DateTime toVersion);

    Task SaveChangesAsync();
}
