using Larmcentralen.Application.DTOs;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// The pictures in the instruktioner. The apps fetch the ones their texts use and keep them, so they show offline. A
/// picture is sent before the text that uses it.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class PicturesController(IPictureRepository pictures) : ControllerBase
{
    [HttpGet("{name}")]
    public async Task<IActionResult> Get(string name, CancellationToken ct)
    {
        if (!Picture.IsName(name) || await pictures.GetContentAsync(name, ct) is not { } content) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        // A name always has the same content.
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(content, Picture.ContentTypeOf(name));
    }

    /// <summary>The file itself as the body (JPG or PNG). Sending the same picture again gives the same name.</summary>
    [HttpPost]
    [RequestSizeLimit(Picture.MaxBytes + 1024)]
    public async Task<IActionResult> Add(CancellationToken ct)
    {
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        var content = body.ToArray();
        if (content.Length > Picture.MaxBytes) return this.ToError(WriteStatus.Invalid, "Bilden är för stor.");
        if (Picture.NameOf(content) is not { } name) return this.ToError(WriteStatus.Invalid, "Bilden måste vara en JPG eller PNG.");
        await pictures.AddAsync(name, content, ct);
        return Ok(new { name });
    }
}
