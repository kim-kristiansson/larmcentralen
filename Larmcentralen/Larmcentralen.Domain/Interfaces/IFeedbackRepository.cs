using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

/// <summary>How many Ja or Nej one version of an instruktion got.</summary>
public record VoteCount(int SolutionId, DateTime SolutionVersion, bool Helped, int Count);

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

    /// <summary>Votes grouped by instruktion, version and answer.</summary>
    Task<List<VoteCount>> GetVoteCountsAsync();

    /// <summary>Synpunkter, newest first; for one instruktion when <paramref name="solutionId"/> is set.</summary>
    Task<List<SolutionFeedback>> GetFeedbackAsync(int? solutionId);

    /// <summary>Marks every unread synpunkt on the instruktion as read. Returns how many.</summary>
    Task<int> MarkFeedbackReadAsync(int solutionId, DateTime at);

    Task SaveChangesAsync();
}
