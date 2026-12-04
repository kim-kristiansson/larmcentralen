using Larmcentralen.Api.Security;
using Larmcentralen.Api.Services.SharePoint;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Domain.Entities;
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
    public async Task<ActionResult<SharePointStatusDto>> Get([FromServices] ISharePointDocumentRepository documents,
        [FromServices] ISharePointSettingsRepository settings, [FromServices] ISharePointCertificates certificates,
        [FromServices] SharePointConnection connection, CancellationToken ct)
    {
        var rows = await documents.GetAllAsync(ct);
        var saved = settings.Find();
        var current = connection.Current;
        return Ok(new SharePointStatusDto(state.Off, state.Running, state.LastRunAt, state.LastOkAt, state.Error, state.LibraryUrl,
            ExpiresAt(current.CertificateThumbprint),
            // Every instruktion has one text copy, so counting those counts instruktioner and not their files per unit.
            rows.Count(r => r is { AlarmId: SharePointDocument.TextCopy, Archived: false, Hash: not null }),
            rows.Count(r => r is { AlarmId: SharePointDocument.TextCopy, Archived: true }),
            // One per instruktion, also when its files have different problems: the page uses the id as the row's key.
            rows.Where(r => r.Error is not null).GroupBy(r => r.SolutionId)
                .Select(g => new SharePointProblemDto(g.Key, string.Join(" ", g.Select(r => r.Error).Distinct()))).ToList(),
            connection.Locked is null, current.Complete, saved?.SiteUrl, saved?.Library, ExpiresAt(saved?.NewCertificateThumbprint)));

        DateTime? ExpiresAt(string? thumbprint)
        {
            if (string.IsNullOrEmpty(thumbprint)) return null;
            using var certificate = certificates.Find(thumbprint);
            return certificate?.NotAfter.ToUniversalTime();
        }
    }

    /// <summary>Makes a certificate for the server to sign in with. A connection in use goes on with its own meanwhile.</summary>
    [HttpPost("certificate")]
    public Task<IActionResult> CreateCertificate([FromServices] SharePointSetup setup, CancellationToken ct)
        => TryAsync(() => setup.CreateCertificateAsync(ct));

    /// <summary>A zip for IT with the script, the certificate's public half and the request. 400 (Swedish) for a wrong address or name.</summary>
    [HttpPost("package")]
    public Task<IActionResult> Package(SharePointPackageDto dto, [FromServices] SharePointSetup setup, CancellationToken ct)
        => TryAsync(async () => (IActionResult)File(await setup.PackageAsync(dto, ct), "application/zip", SharePointSetup.PackageName));

    /// <summary>The file from IT: tested against SharePoint first, then saved and turned on. 400 (Swedish) when it doesn't work.</summary>
    [HttpPost("connect")]
    public Task<IActionResult> Connect(SharePointConnectDto dto, [FromServices] SharePointSetup setup, CancellationToken ct)
        => TryAsync(() => setup.ConnectAsync(dto, ct));

    /// <summary>Turns the copy off (the connection is kept) or on again.</summary>
    [HttpPut("enabled")]
    public Task<IActionResult> SetEnabled(SharePointEnabledDto dto, [FromServices] SharePointSetup setup, CancellationToken ct)
        => TryAsync(() => setup.SetEnabledAsync(dto.Enabled, ct));

    private Task<IActionResult> TryAsync(Func<Task> action) => TryAsync(async () =>
    {
        await action();
        return (IActionResult)NoContent();
    });

    private async Task<IActionResult> TryAsync(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (SharePointSetupException ex) { return Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest); }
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
