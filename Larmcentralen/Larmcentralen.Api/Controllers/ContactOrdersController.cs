using Larmcentralen.Api.Security;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// "Vem ringer man?": who is called, in which order, for an avdelning (the default), a unit or one alarm. The most
/// specific order with people wins. Admin only, reads included, like the contacts themselves.
/// {scope} is "areas", "equipment" or "alarms".
/// </summary>
[ApiController]
[Route("api/contact-orders")]
[Authorize(Policy = Policies.Edit)]
[ConcurrentChangeIsConflict]
public class ContactOrdersController(IContactOrderService service) : ControllerBase
{
    private const string Scopes = "regex(^(areas|equipment|alarms)$)";

    [HttpGet("{scope:" + Scopes + "}/{id:int}")]
    public async Task<ActionResult<ContactOrderDto>> Get(string scope, int id)
        => await service.GetAsync(ToScope(scope), id) is { } order ? Ok(order) : NotFound();

    /// <summary>Replaces the order (first called first). An empty list makes a unit or alarm inherit again.</summary>
    [HttpPut("{scope:" + Scopes + "}/{id:int}")]
    public async Task<IActionResult> Set(string scope, int id, SetContactOrderDto dto)
        => ToResult(await service.SetAsync(ToScope(scope), id, dto.ContactIds ?? []));

    /// <summary>Puts the contact last in the order ("Kontakt för" ticked).</summary>
    [HttpPost("{scope:" + Scopes + "}/{id:int}/contacts/{contactId:int}")]
    public async Task<IActionResult> Add(string scope, int id, int contactId)
        => ToResult(await service.AddAsync(ToScope(scope), id, contactId));

    /// <summary>Takes the contact out of the order; those after move up.</summary>
    [HttpDelete("{scope:" + Scopes + "}/{id:int}/contacts/{contactId:int}")]
    public async Task<IActionResult> Remove(string scope, int id, int contactId)
        => ToResult(await service.RemoveAsync(ToScope(scope), id, contactId));

    /// <summary>
    /// Copies the alarm's own order once to the same code on other units of the same type (their own orders are
    /// replaced). 400 when the alarm has no own order or any target isn't one; then nothing is copied.
    /// </summary>
    [HttpPost("alarms/{id:int}/copy-to")]
    public async Task<IActionResult> CopyAlarmOrder(int id, CopyContactOrderDto dto)
    {
        var result = await service.CopyAlarmOrderAsync(id, dto.AlarmIds);
        return result.Status == WriteStatus.Ok ? Ok(new { alarmIds = result.Value }) : this.ToError(result.Status, result.Error);
    }

    /// <summary>Who to call for the alarm: its own order, else its unit's, else its avdelning's.</summary>
    [HttpGet("alarms/{id:int}/resolved")]
    public async Task<ActionResult<ResolvedContactsDto>> Resolve(int id)
        => await service.ResolveForAlarmAsync(id) is { } resolved ? Ok(resolved) : NotFound();

    /// <summary>Every place the contact is called from, with its position and who moves up if it goes.</summary>
    [HttpGet("contacts/{contactId:int}")]
    public async Task<ActionResult<List<ContactUsageDto>>> Usage(int contactId)
        => await service.GetUsageAsync(contactId) is { } usage ? Ok(usage) : NotFound();

    private IActionResult ToResult(WriteResult<ContactOrderDto> result)
        => result.Status == WriteStatus.Ok ? Ok(result.Value) : this.ToError(result.Status, result.Error);

    private static ContactScope ToScope(string scope) => scope switch
    {
        "areas" => ContactScope.Area,
        "equipment" => ContactScope.Equipment,
        _ => ContactScope.Alarm
    };
}
