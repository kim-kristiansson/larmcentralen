using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>Alarms that came in by SMS, kept a year, for Aviseringar and Statistik in the apps. Any key may read.</summary>
[ApiController]
[Route("api/alarm-events")]
public class AlarmEventsController(IAlarmEventService service) : ControllerBase
{
    /// <summary>
    /// <c>?latest=N</c>: the latest N events (at most 100), newest first. <c>?after=id</c>: events with a higher id,
    /// oldest first (at most 100). Neither: only the latest id, so a new app starts from now. Both: 400.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<AlarmEventsDto>> Get([FromQuery] int? after, [FromQuery] int? latest)
    {
        if (after is not null && latest is not null)
            return Problem(statusCode: 400, detail: "Ange antingen after eller latest, inte båda.");
        return Ok(latest is { } count ? await service.GetLatestAsync(count) : await service.GetAsync(after));
    }
}
