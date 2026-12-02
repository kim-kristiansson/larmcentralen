using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>
/// What operators send about the instruktioner: "Hjälpte instruktionen?" votes, synpunkter after Nej, and förslag
/// (a new instruktion or a change). All anonymous except an optional name on a förslag. Nothing an operator sends
/// changes the knowledge base by itself: a förslag does so only when an admin approves it.
/// </summary>
public class FeedbackService(
    IFeedbackRepository repo,
    ISolutionRepository solutions,
    IAlarmRepository alarms,
    ISolutionService solutionService) : IFeedbackService
{
    public async Task<(WriteStatus Status, string? Error)> VoteAsync(int solutionId, CreateVoteDto dto, DateTime? now = null)
    {
        if (dto.AlarmId is not { } alarmId) return (WriteStatus.Invalid, MissingAlarm);
        var solution = await FindOnAlarmAsync(solutionId, alarmId);
        if (solution is null) return (WriteStatus.NotFound, null);
        await repo.AddVoteAsync(new SolutionVote
        {
            SolutionId = solutionId,
            AlarmId = alarmId,
            Helped = dto.Helped,
            CreatedAt = now ?? DateTime.UtcNow,
            SolutionVersion = solution.Version
        });
        return (WriteStatus.Ok, null);
    }

    private const string MissingAlarm = "Ange larmet som instruktionen visades på.";

    /// <summary>The instruktion, when it is (still) on that larm: votes and synpunkter are counted per larm.</summary>
    private async Task<Solution?> FindOnAlarmAsync(int solutionId, int alarmId)
        => await solutions.GetByIdWithDetailsAsync(solutionId) is { } s && s.Alarms.Any(a => a.Id == alarmId) ? s : null;

    public async Task<(WriteStatus Status, string? Error)> AddFeedbackAsync(int solutionId, CreateFeedbackDto dto, DateTime? now = null)
    {
        FeedbackReason? reason = null;
        if (!string.IsNullOrWhiteSpace(dto.Reason))
        {
            if (!Enum.TryParse<FeedbackReason>(dto.Reason.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)
                || int.TryParse(dto.Reason, out _))
                return (WriteStatus.Invalid, "Okänd anledning.");
            reason = parsed;
        }
        var text = Clean(dto.Text);
        if (reason is null && text is null) return (WriteStatus.Invalid, "Välj en anledning eller skriv vad som var fel.");
        if (text is { Length: > SolutionFeedback.MaxTextLength })
            return (WriteStatus.Invalid, $"Högst {SolutionFeedback.MaxTextLength} tecken.");

        if (dto.AlarmId is not { } alarmId) return (WriteStatus.Invalid, MissingAlarm);

        var solution = await FindOnAlarmAsync(solutionId, alarmId);
        if (solution is null) return (WriteStatus.NotFound, null);
        await repo.AddFeedbackAsync(new SolutionFeedback
        {
            SolutionId = solutionId,
            AlarmId = alarmId,
            Reason = reason,
            Text = text,
            CreatedAt = now ?? DateTime.UtcNow,
            SolutionVersion = solution.Version
        });
        return (WriteStatus.Ok, null);
    }

    public async Task<WriteResult<SuggestionDto>> SuggestAsync(CreateSuggestionDto dto, DateTime? now = null)
    {
        if (!Enum.TryParse<SuggestionKind>(dto.Kind?.Trim(), ignoreCase: true, out var kind) || !Enum.IsDefined(kind)
            || int.TryParse(dto.Kind, out _))
            return WriteResult<SuggestionDto>.Invalid("Okänd sorts förslag.");

        var title = Clean(dto.Title);
        var content = Clean(dto.Content);
        var note = Clean(dto.Note);
        var author = Clean(dto.AuthorName);

        if (content is null) return WriteResult<SuggestionDto>.Invalid("Skriv instruktionen.");
        if (title is { Length: > SolutionSuggestion.MaxTitleLength })
            return WriteResult<SuggestionDto>.Invalid($"Titeln får vara högst {SolutionSuggestion.MaxTitleLength} tecken.");
        if (content.Length > SolutionSuggestion.MaxContentLength)
            return WriteResult<SuggestionDto>.Invalid("Instruktionen är för lång.");
        if (note is { Length: > SolutionSuggestion.MaxNoteLength })
            return WriteResult<SuggestionDto>.Invalid($"”Vad har du ändrat?” får vara högst {SolutionSuggestion.MaxNoteLength} tecken.");
        if (author is { Length: > SolutionSuggestion.MaxAuthorLength })
            return WriteResult<SuggestionDto>.Invalid($"Namnet får vara högst {SolutionSuggestion.MaxAuthorLength} tecken.");

        if ((await alarms.GetByIdsAsync([dto.AlarmId])).Count == 0) return WriteResult<SuggestionDto>.NotFound();

        int? solutionId = null;
        if (kind == SuggestionKind.New)
        {
            if (title is null) return WriteResult<SuggestionDto>.Invalid("Ange en titel.");
        }
        else
        {
            if (dto.SolutionId is not { } id || await solutions.GetByIdAsync(id) is not { } solution)
                return WriteResult<SuggestionDto>.NotFound();
            solutionId = id;
            title ??= solution.Title;
        }

        var suggestion = new SolutionSuggestion
        {
            Kind = kind,
            AlarmId = dto.AlarmId,
            SolutionId = solutionId,
            Title = title!,
            Content = content,
            Note = note,
            AuthorName = author,
            CreatedAt = now ?? DateTime.UtcNow
        };
        await repo.AddSuggestionAsync(suggestion);
        return WriteResult<SuggestionDto>.Ok(ToDto(suggestion));
    }

    public async Task<List<SuggestionDto>> GetSuggestionsAsync(string? status)
    {
        SuggestionStatus? filter = Enum.TryParse<SuggestionStatus>(status, ignoreCase: true, out var s) ? s : null;
        return (await repo.GetSuggestionsAsync(filter)).Select(ToDto).ToList();
    }

    public async Task<SuggestionDto?> GetSuggestionAsync(int id)
        => await repo.GetSuggestionAsync(id) is { } s ? ToDto(s) : null;

    public async Task<SolutionWriteResult> ApproveAsync(int id, ApproveSuggestionDto dto, DateTime? now = null)
    {
        var suggestion = await repo.GetSuggestionAsync(id);
        if (suggestion is null) return SolutionWriteResult.NotFound();
        if (suggestion.Status != SuggestionStatus.Pending)
            return SolutionWriteResult.Conflict("Förslaget är redan granskat.");

        var title = Clean(dto.Title) ?? suggestion.Title;
        var content = dto.Content is null ? suggestion.Content : Clean(dto.Content);
        string? Time(string? current) => dto.EstimatedTime is null ? current : Clean(dto.EstimatedTime);

        SolutionWriteResult result;
        if (suggestion.Kind == SuggestionKind.New)
        {
            if ((await alarms.GetByIdsAsync([suggestion.AlarmId])).Count == 0)
                return SolutionWriteResult.Conflict("Larmet finns inte längre.");
            var existing = await solutions.GetByAlarmIdAsync(suggestion.AlarmId);
            var sortOrder = dto.SortOrder ?? (existing.Count == 0 ? 10 : existing.Max(s => s.SortOrder) + 10);
            result = await solutionService.CreateAsync(new CreateSolutionDto(title, content, sortOrder, Time(null),
                AlarmIds: dto.AlarmIds ?? [suggestion.AlarmId]));
        }
        else
        {
            if (suggestion.SolutionId is not { } solutionId || await solutionService.GetByIdAsync(solutionId) is not { } current)
                return SolutionWriteResult.Conflict("Instruktionen finns inte längre.");
            result = await solutionService.UpdateAsync(solutionId, new UpdateSolutionDto(title, content,
                dto.SortOrder ?? current.SortOrder, Time(current.EstimatedTime), dto.AlarmIds));
        }
        if (result.Status != WriteStatus.Ok) return result;

        suggestion.Status = SuggestionStatus.Approved;
        suggestion.ReviewedAt = now ?? DateTime.UtcNow;
        suggestion.ResultingSolutionId = result.Solution?.Id;
        await repo.SaveChangesAsync();
        return result;
    }

    public async Task<WriteResult<SuggestionDto>> RejectAsync(int id, RejectSuggestionDto dto, DateTime? now = null)
    {
        var suggestion = await repo.GetSuggestionAsync(id);
        if (suggestion is null) return WriteResult<SuggestionDto>.NotFound();
        if (suggestion.Status != SuggestionStatus.Pending)
            return WriteResult<SuggestionDto>.Conflict("Förslaget är redan granskat.");
        var reason = Clean(dto.Reason);
        if (reason is { Length: > SolutionSuggestion.MaxRejectReasonLength })
            return WriteResult<SuggestionDto>.Invalid($"Högst {SolutionSuggestion.MaxRejectReasonLength} tecken.");

        suggestion.Status = SuggestionStatus.Rejected;
        suggestion.RejectReason = reason;
        suggestion.ReviewedAt = now ?? DateTime.UtcNow;
        await repo.SaveChangesAsync();
        return WriteResult<SuggestionDto>.Ok(ToDto(suggestion));
    }

    /// <summary>
    /// A row per instruktion and larm (so per enhet) with its counts since the instruktion's current version; those that
    /// need review first. With <paramref name="onlyNeedsReview"/> a shared instruktion that fails on one unit only
    /// lists that unit.
    /// </summary>
    public async Task<List<SolutionReviewDto>> GetReviewsAsync(bool onlyNeedsReview)
    {
        var all = await solutions.GetAllAsync();
        var links = (await solutions.GetAllLinksAsync()).ToLookup(l => l.SolutionId, l => l.AlarmId);
        var votes = await repo.GetVoteCountsAsync();
        var feedback = await repo.GetFeedbackAsync(null);
        var pending = await repo.GetSuggestionsAsync(SuggestionStatus.Pending);

        var rows = all.SelectMany(s => Reviews(s, links[s.Id], votes, feedback, pending));
        if (onlyNeedsReview) rows = rows.Where(r => r.NeedsReview);
        return Ordered(rows);
    }

    public async Task<SolutionReviewDetailDto?> GetReviewAsync(int solutionId)
    {
        var solution = await solutions.GetByIdWithDetailsAsync(solutionId);
        if (solution is null) return null;
        var votes = await repo.GetVoteCountsAsync();
        var feedback = await repo.GetFeedbackAsync(solutionId);
        var pending = await repo.GetSuggestionsAsync(SuggestionStatus.Pending);
        var current = feedback.Where(f => f.SolutionVersion == solution.Version)
            .Select(f => new FeedbackItemDto(f.Id, f.AlarmId, f.Reason?.ToString(), f.Text, SwedishDate(f.CreatedAt), f.ReadAt is not null))
            .ToList();
        return new SolutionReviewDetailDto(Ordered(Reviews(solution, solution.Alarms.Select(a => a.Id), votes, feedback, pending)), current,
            pending.Where(p => p.SolutionId == solutionId).Select(ToDto).ToList());
    }

    public async Task<bool> MarkReadAsync(int solutionId, int? alarmId = null, DateTime? now = null)
    {
        if (await solutions.GetByIdAsync(solutionId) is null) return false;
        await repo.MarkFeedbackReadAsync(solutionId, alarmId, now ?? DateTime.UtcNow);
        return true;
    }

    public async Task<FeedbackCountsDto> GetCountsAsync()
        => new(await repo.CountPendingSuggestionsAsync(), (await GetReviewsAsync(onlyNeedsReview: true)).Count);

    private static List<SolutionReviewDto> Ordered(IEnumerable<SolutionReviewDto> rows) => rows
        .OrderByDescending(r => r.NeedsReview)
        .ThenByDescending(r => r.No - r.Yes)
        .ThenByDescending(r => r.No)
        .ThenByDescending(r => r.Feedback)
        .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
        .ThenBy(r => r.SolutionId)
        .ThenBy(r => r.AlarmId ?? int.MaxValue)
        .ToList();

    /// <summary>
    /// One row per larm the instruktion is on, plus an "okänd enhet" row (larm null) when answers without a larm exist
    /// for the current version. Answers from a larm the instruktion is no longer on are left out: they were about it
    /// there, and that larm now has another instruktion.
    /// </summary>
    private static IEnumerable<SolutionReviewDto> Reviews(Solution s, IEnumerable<int> alarmIds, List<VoteCount> votes, List<SolutionFeedback> feedback, List<SolutionSuggestion> pending)
    {
        var version = s.Version;
        var myVotes = votes.Where(v => v.SolutionId == s.Id && v.SolutionVersion == version).ToList();
        var myFeedback = feedback.Where(f => f.SolutionId == s.Id && f.SolutionVersion == version).ToList();
        var waiting = pending.Count(p => p.SolutionId == s.Id);

        SolutionReviewDto Row(int? alarmId)
        {
            int Count(bool helped) => myVotes.Where(v => v.AlarmId == alarmId && v.Helped == helped).Sum(v => v.Count);
            var yes = Count(true);
            var no = Count(false);
            var notes = myFeedback.Where(f => f.AlarmId == alarmId).ToList();
            return new SolutionReviewDto(s.Id, alarmId, s.Title, version, yes, no, notes.Count, notes.Count(f => f.ReadAt is null),
                waiting, FeedbackRules.NeedsReview(yes, no));
        }

        foreach (var alarmId in alarmIds.Distinct().Order()) yield return Row(alarmId);
        if (myVotes.Any(v => v.AlarmId is null) || myFeedback.Any(f => f.AlarmId is null)) yield return Row(null);
    }

    private static readonly TimeZoneInfo Sweden = FindSweden();

    private static TimeZoneInfo FindSweden()
    {
        foreach (var id in new[] { "Europe/Stockholm", "W. Europe Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Utc;
    }

    /// <summary>The date in Sweden. Never the time: the admin must not be able to tell whose shift it was.</summary>
    internal static DateOnly SwedishDate(DateTime utc)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Sweden));

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static SuggestionDto ToDto(SolutionSuggestion s) => new(
        s.Id, s.Kind.ToString(), s.Status.ToString(), s.AlarmId, s.SolutionId, s.Title, s.Content, s.Note, s.AuthorName,
        s.CreatedAt, s.ReviewedAt, s.RejectReason, s.ResultingSolutionId);
}
