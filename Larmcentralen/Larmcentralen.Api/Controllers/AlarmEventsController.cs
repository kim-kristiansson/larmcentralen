using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// Alarms that just came in by SMS, for the apps' notifications. Any key may read. Kept a day at most: this is not
/// an alarm log.
/// </summary>
[ApiController]
[Route("api/alarm-events")]
public class AlarmEventsController(IAlarmEventService service) : ControllerBase
{
    /// <summary>
    /// Events with an id above <paramref name="after"/>, oldest first (at most 100), and the latest id. Without
    /// <paramref name="after"/> only the latest id, so a new app starts from now instead of getting a day's alarms.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<AlarmEventsDto>> Get([FromQuery] int? after) => Ok(await service.GetAsync(after));
}
