using Larmcentralen.Api.Security;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// The only writes the read key may make (<see cref="ContributeAttribute"/>): "Hjälpte instruktionen?", a synpunkt after
/// Nej, and a förslag. Anonymous (no person or device is stored, a name on a förslag is optional), size checked and
/// rate limited. Nothing is sent back but the outcome: operators never see counts.
/// </summary>
[ApiController]
public class ContributionsController(IFeedbackService service) : ControllerBase
{
    [HttpPost("api/solutions/{id:int}/votes")]
    [Contribute, EnableRateLimiting(ContributeAttribute.RateLimitName), RequestSizeLimit(4_096)]
    public async Task<IActionResult> Vote(int id, CreateVoteDto dto)
    {
        var (status, error) = await service.VoteAsync(id, dto);
        return status == WriteStatus.Ok ? NoContent() : this.ToError(status, error);
    }

    [HttpPost("api/solutions/{id:int}/feedback")]
    [Contribute, EnableRateLimiting(ContributeAttribute.RateLimitName), RequestSizeLimit(16_384)]
    public async Task<IActionResult> Feedback(int id, CreateFeedbackDto dto)
    {
        var (status, error) = await service.AddFeedbackAsync(id, dto);
        return status == WriteStatus.Ok ? NoContent() : this.ToError(status, error);
    }

    [HttpPost("api/suggestions")]
    [Contribute, EnableRateLimiting(ContributeAttribute.RateLimitName), RequestSizeLimit(262_144)]
    public async Task<IActionResult> Suggest(CreateSuggestionDto dto)
    {
        var result = await service.SuggestAsync(dto);
        return result.Status == WriteStatus.Ok
            ? StatusCode(StatusCodes.Status201Created, new { id = result.Value!.Id })
            : this.ToError(result.Status, result.Error);
    }
}
