using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>Statistik for the apps, counted from the alarm events (kept a year). Read only: any key may read.</summary>
[ApiController]
[Route("api/statistics")]
public class StatisticsController(IStatisticsService service) : ControllerBase
{
    /// <summary>
    /// <c>?days=30</c> (1 to 365, default 30), optional <c>areaId</c> (avdelning) and <c>equipmentTypeId</c>.
    /// Every block of the Statistik page in one answer. 400 for days outside 1 to 365 or an unknown unit type.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<StatisticsDto>> Get([FromQuery] int days = 30, [FromQuery] int? areaId = null,
        [FromQuery] int? equipmentTypeId = null)
    {
        if (days is < 1 or > 365)
            return Problem(statusCode: 400, detail: "Perioden ska vara 1 till 365 dagar.");
        return await service.GetAsync(days, areaId, equipmentTypeId) is { } stats
            ? Ok(stats)
            : Problem(statusCode: 400, detail: "Enhetstypen finns inte.");
    }

    /// <summary>
    /// One unit (<c>?days=30</c>, 1 to 365) with the other units of its type. 400 for days outside 1 to 365, 404 when the
    /// unit doesn't exist or is in the bin.
    /// </summary>
    [HttpGet("equipment/{id:int}")]
    public async Task<ActionResult<UnitStatisticsDto>> GetUnit(int id, [FromQuery] int days = 30)
    {
        if (days is < 1 or > 365)
            return Problem(statusCode: 400, detail: "Perioden ska vara 1 till 365 dagar.");
        return await service.GetUnitAsync(id, days) is { } stats ? Ok(stats) : NotFound();
    }
}
