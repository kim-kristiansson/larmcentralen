using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// Unit types (Enhetstyper) and their prefix rules. Reading needs any key (the app also gets them in /api/sync);
/// changes need the admin key (RequireAdminForWritesConvention).
/// </summary>
[ApiController]
[Route("api/equipment-types")]
[ConcurrentChangeIsConflict]
public class EquipmentTypesController(IEquipmentTypeService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<EquipmentTypeDto>>> GetAll() => Ok(await service.GetAllAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<EquipmentTypeDto>> Get(int id)
        => await service.GetByIdAsync(id) is { } type ? Ok(type) : NotFound();

    /// <summary>400 without a name or with a prefix that isn't letters only, 409 when the name or prefix is taken.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(SaveEquipmentTypeDto dto)
    {
        var result = await service.CreateAsync(dto);
        return result.Status == WriteStatus.Ok
            ? CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value)
            : this.ToError(result.Status, result.Error);
    }

    /// <summary>A new name is written to the type's units too. Övrigt can't be renamed or given a prefix (400).</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, SaveEquipmentTypeDto dto)
    {
        var result = await service.UpdateAsync(id, dto);
        return result.Status == WriteStatus.Ok ? Ok(result.Value) : this.ToError(result.Status, result.Error);
    }

    /// <summary>Moves the type's units to Övrigt and says how many (<c>movedUnits</c>). 400 for Övrigt itself.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await service.DeleteAsync(id);
        return result.Status == WriteStatus.Ok ? Ok(new { movedUnits = result.Value }) : this.ToError(result.Status, result.Error);
    }
}
