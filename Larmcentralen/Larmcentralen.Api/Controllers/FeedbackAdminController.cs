using Larmcentralen.Api.Security;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// The admin side of what operators send (Inställningar → Från operatörerna): förslag to approve or reject, and the
/// Ja/Nej counts and synpunkter per instruktion. Admin only, reads too. Not part of the sync.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.Edit)]
public class FeedbackAdminController(IFeedbackService service, ISharePointSyncService syncService) : ControllerBase
{
    /// <summary><c>?status=Pending|Approved|Rejected</c>, all when left out. Newest first.</summary>
    [HttpGet("api/suggestions")]
    public async Task<ActionResult<List<SuggestionDto>>> GetSuggestions([FromQuery] string? status)
        => Ok(await service.GetSuggestionsAsync(status));

    [HttpGet("api/suggestions/{id:int}")]
    public async Task<ActionResult<SuggestionDto>> GetSuggestion(int id)
        => await service.GetSuggestionAsync(id) is { } s ? Ok(s) : NotFound();

    /// <summary>
    /// New: creates the instruktion on the larm. Change: replaces the instruktion's title and text, on every larm it is
    /// shared with. The body may carry the admin's edited version. 409 when it was already reviewed.
    /// </summary>
    [HttpPost("api/suggestions/{id:int}/approve")]
    public async Task<IActionResult> Approve(int id, ApproveSuggestionDto? dto)
    {
        var result = await service.ApproveAsync(id, dto ?? new ApproveSuggestionDto());
        if (result.Status != WriteStatus.Ok) return this.ToError(result);
        await this.SyncAlarmsAsync(syncService, result);
        return Ok(new { solutionId = result.Solution?.Id });
    }

    [HttpPost("api/suggestions/{id:int}/reject")]
    public async Task<IActionResult> Reject(int id, RejectSuggestionDto? dto)
    {
        var result = await service.RejectAsync(id, dto ?? new RejectSuggestionDto(null));
        return result.Status == WriteStatus.Ok ? NoContent() : this.ToError(result.Status, result.Error);
    }

    /// <summary>Ja/Nej/synpunkter per instruktion since its current version. <c>?all=true</c> lists every instruktion.</summary>
    [HttpGet("api/feedback/solutions")]
    public async Task<ActionResult<List<SolutionReviewDto>>> GetReviews([FromQuery] bool all = false)
        => Ok(await service.GetReviewsAsync(onlyNeedsReview: !all));

    [HttpGet("api/feedback/solutions/{id:int}")]
    public async Task<ActionResult<SolutionReviewDetailDto>> GetReview(int id)
        => await service.GetReviewAsync(id) is { } r ? Ok(r) : NotFound();

    /// <summary>"Markera som läst": the synpunkter on the instruktion from <c>?alarmId=</c>, or all of them.</summary>
    [HttpPost("api/feedback/solutions/{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id, [FromQuery] int? alarmId)
        => await service.MarkReadAsync(id, alarmId) ? NoContent() : NotFound();

    /// <summary>For the menu badges: förslag waiting and instruktioner that need review.</summary>
    [HttpGet("api/feedback/counts")]
    public async Task<ActionResult<FeedbackCountsDto>> GetCounts() => Ok(await service.GetCountsAsync());
}
