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
                .GroupBy(v => new { v.SolutionId, v.AlarmId, v.SolutionVersion, v.Helped })
                .Select(g => new { g.Key.SolutionId, g.Key.AlarmId, g.Key.SolutionVersion, g.Key.Helped, Count = g.Count() })
                .ToListAsync())
            .Select(x => new VoteCount(x.SolutionId, x.AlarmId, x.SolutionVersion, x.Helped, x.Count))
            .ToList();

    public async Task<List<SolutionFeedback>> GetFeedbackAsync(int? solutionId)
        => await db.SolutionFeedback.AsNoTracking()
            .Where(f => solutionId == null || f.SolutionId == solutionId)
            .OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id)
            .ToListAsync();

    public Task<int> MarkFeedbackReadAsync(int solutionId, int? alarmId, DateTime at)
        => db.SolutionFeedback
            .Where(f => f.SolutionId == solutionId && f.ReadAt == null && (alarmId == null || f.AlarmId == alarmId))
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.ReadAt, at));

    public async Task MoveToCopyAsync(int alarmId, int fromSolutionId, DateTime fromVersion, int toSolutionId, DateTime toVersion)
    {
        await db.SolutionVotes
            .Where(v => v.SolutionId == fromSolutionId && v.AlarmId == alarmId && v.SolutionVersion == fromVersion)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.SolutionId, toSolutionId).SetProperty(v => v.SolutionVersion, toVersion));
        await db.SolutionFeedback
            .Where(f => f.SolutionId == fromSolutionId && f.AlarmId == alarmId && f.SolutionVersion == fromVersion)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.SolutionId, toSolutionId).SetProperty(f => f.SolutionVersion, toVersion));
    }

    public Task SaveChangesAsync() => db.SaveChangesAsync();
}
