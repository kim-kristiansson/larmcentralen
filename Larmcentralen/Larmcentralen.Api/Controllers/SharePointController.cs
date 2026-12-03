using Larmcentralen.Api.Security;
using Larmcentralen.Api.Services.SharePoint;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Domain.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>The optional copy of the instruktioner in SharePoint. Admin only, reads too.</summary>
[ApiController]
[Route("api/sharepoint")]
[Authorize(Policy = Policies.Edit)]
public class SharePointController(SharePointSyncState state) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SharePointStatusDto>> Get([FromServices] ISharePointDocumentRepository repo,
        [FromServices] SharePointCredential credential, CancellationToken ct)
    {
        var rows = await repo.GetAllAsync(ct);
        return Ok(new SharePointStatusDto(state.Off, state.Running, state.LastRunAt, state.LastOkAt, state.Error, state.LibraryUrl,
            state.Off is null ? credential.CertificateExpiresAt : null,
            rows.Count(r => !r.Archived && r.Hash is not null),
            rows.Count(r => r.Archived),
            rows.Where(r => r.Error is not null).Select(r => new SharePointProblemDto(r.SolutionId, r.Error!)).ToList()));
    }

    /// <summary>Starts a round in the background. <c>?everything=true</c> ("Synka om allt") uploads unchanged ones too. 409 when the sync is off.</summary>
    [HttpPost("sync")]
    public IActionResult Sync([FromQuery] bool everything = false)
    {
        if (state.Off is { } reason) return Problem(reason, statusCode: StatusCodes.Status409Conflict);
        state.Request(everything);
        return Accepted();
    }
}
