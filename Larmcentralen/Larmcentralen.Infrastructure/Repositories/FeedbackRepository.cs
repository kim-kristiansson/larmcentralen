using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class FeedbackRepository(AppDbContext db) : IFeedbackRepository
{
    public async Task AddVoteAsync(SolutionVote vote)
    {
        db.SolutionVotes.Add(vote);
        await db.SaveChangesAsync();
    }

    public async Task AddFeedbackAsync(SolutionFeedback feedback)
    {
        db.SolutionFeedback.Add(feedback);
        await db.SaveChangesAsync();
    }

    public async Task AddSuggestionAsync(SolutionSuggestion suggestion)
    {
        db.SolutionSuggestions.Add(suggestion);
        await db.SaveChangesAsync();
    }

    public Task<SolutionSuggestion?> GetSuggestionAsync(int id)
        => db.SolutionSuggestions.FirstOrDefaultAsync(s => s.Id == id);

    public async Task<List<SolutionSuggestion>> GetSuggestionsAsync(SuggestionStatus? status)
        => await db.SolutionSuggestions.AsNoTracking()
            .Where(s => status == null || s.Status == status)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .ToListAsync();

    public Task<int> CountPendingSuggestionsAsync()
        => db.SolutionSuggestions.CountAsync(s => s.Status == SuggestionStatus.Pending);

    public async Task<List<VoteCount>> GetVoteCountsAsync()
        => (await db.SolutionVotes.AsNoTracking()
                .GroupBy(v => new { v.SolutionId, v.SolutionVersion, v.Helped })
                .Select(g => new { g.Key.SolutionId, g.Key.SolutionVersion, g.Key.Helped, Count = g.Count() })
                .ToListAsync())
            .Select(x => new VoteCount(x.SolutionId, x.SolutionVersion, x.Helped, x.Count))
            .ToList();

    public async Task<List<SolutionFeedback>> GetFeedbackAsync(int? solutionId)
        => await db.SolutionFeedback.AsNoTracking()
            .Where(f => solutionId == null || f.SolutionId == solutionId)
            .OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id)
            .ToListAsync();

    public Task<int> MarkFeedbackReadAsync(int solutionId, DateTime at)
        => db.SolutionFeedback.Where(f => f.SolutionId == solutionId && f.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.ReadAt, at));

    public Task SaveChangesAsync() => db.SaveChangesAsync();
}
