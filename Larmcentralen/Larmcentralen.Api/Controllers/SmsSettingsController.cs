using Larmcentralen.Api.Security;
using Larmcentralen.Api.Services;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Larmcentralen.Api.Controllers;

/// <summary>
/// Which numbers incoming alarm SMS must come from (the alarm system, OCSS) and go to (the 46elks number), and the
/// company's own 46elks login. Admin only, reads included. The password is write-only.
/// </summary>
[ApiController]
[Route("api/settings/sms")]
[Authorize(Policy = Policies.Edit)]
public class SmsSettingsController(ISmsSettingsService service, ElksAccount account, IOptions<ElksOptions> elks) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SmsSettingsDto>> Get()
        => Ok(await service.GetAsync() with { FetchIntervalSeconds = Math.Max(0, elks.Value.FetchIntervalSeconds) });

    /// <summary>
    /// Every SMS that reached the server (kept a year), newest first: <c>?latest=100</c> (1 to 200, default 100) and
    /// optionally <c>?result=Accepted|Unrecognised|Rejected</c>, with how many are kept of each. 400 for another result.
    /// </summary>
    [HttpGet("incoming")]
    public async Task<ActionResult<IncomingSmsListDto>> GetIncoming([FromQuery] int latest = 100, [FromQuery] string? result = null)
        => await service.GetIncomingAsync(latest, result) is { } list
            ? Ok(list)
            : Problem(statusCode: 400, detail: "Resultatet ska vara Accepted, Unrecognised eller Rejected.");

    /// <summary>400 (with a Swedish reason) when a number isn't a Swedish phone number, or the login is half filled in.</summary>
    [HttpPut]
    public async Task<IActionResult> Update(UpdateSmsSettingsDto dto)
    {
        var result = await service.UpdateAsync(dto);
        return result.Status == WriteStatus.Ok
            ? Ok(result.Value! with { FetchIntervalSeconds = Math.Max(0, elks.Value.FetchIntervalSeconds) })
            : this.ToError(result.Status, result.Error);
    }

    /// <summary>SMS from the alarm system that didn't match the alarm format, word for word, newest first.</summary>
    [HttpGet("unrecognised")]
    public async Task<ActionResult<List<UnrecognisedSmsDto>>> GetUnrecognised() => Ok(await service.GetUnrecognisedAsync());

    [HttpDelete("unrecognised/{id:int}")]
    public async Task<IActionResult> DeleteUnrecognised(int id)
        => await service.DeleteUnrecognisedAsync(id) ? NoContent() : NotFound();

    [HttpDelete("unrecognised")]
    public async Task<IActionResult> DeleteAllUnrecognised()
    {
        await service.DeleteUnrecognisedAsync(null);
        return NoContent();
    }

    /// <summary>
    /// Logs in to 46elks with the saved login and checks that the 46elks number is on the account and can take SMS.
    /// Sends nothing; only the result is kept (LastTest in the settings).
    /// </summary>
    [HttpPost("test")]
    public async Task<ActionResult<SmsConnectionTestDto>> Test([FromServices] IElksApi api, CancellationToken ct)
    {
        // Kept, so the page shows "Ansluten · testad 08:42" (or the error) until the login or the number changes.
        var result = await RunTestAsync(api, ct);
        await service.RecordTestAsync(result.Ok, result.Messages);
        return result;
    }

    private async Task<SmsConnectionTestDto> RunTestAsync(IElksApi api, CancellationToken ct)
    {
        var settings = await service.GetAsync();
        ElksLogin? login;
        try
        {
            login = await account.GetLoginAsync();
        }
        catch (ElksException ex)
        {
            return new SmsConnectionTestDto(false, [ex.Message]);
        }
        if (login is null)
            return new SmsConnectionTestDto(false, ["Inget 46elks-konto är inställt. Ange API-användarnamn och API-lösenord."]);

        List<ElksNumber> numbers;
        try
        {
            numbers = await api.GetNumbersAsync(login, ct);
        }
        catch (ElksException ex)
        {
            return new SmsConnectionTestDto(false, [ex.Message]);
        }

        var messages = new List<string> { "Inloggningen till 46elks fungerar." };
        if (settings.ElksNumber is null)
        {
            messages.Add("Ange 46elks-numret också.");
            return new SmsConnectionTestDto(false, messages);
        }

        var number = numbers.FirstOrDefault(n => Larmcentralen.Domain.Entities.SwedishPhoneNumber.SameNumber(n.Number, settings.ElksNumber));
        if (number is null)
        {
            var onAccount = numbers.Where(n => n.Active).Select(n => n.Number).ToList();
            messages.Add($"{settings.ElksNumber} finns inte på kontot."
                         + (onAccount.Count > 0 ? $" Kontot har {string.Join(", ", onAccount)}." : " Kontot har inga nummer."));
            return new SmsConnectionTestDto(false, messages);
        }
        if (!number.Active)
        {
            messages.Add($"{number.Number} är inte aktivt hos 46elks.");
            return new SmsConnectionTestDto(false, messages);
        }
        if (!number.Capabilities.Contains("sms"))
        {
            messages.Add($"{number.Number} kan inte ta emot SMS.");
            return new SmsConnectionTestDto(false, messages);
        }

        messages.Add($"{number.Number} finns på kontot och kan ta emot SMS.");
        if (!string.IsNullOrWhiteSpace(number.SmsUrl))
            messages.Add("Numret skickar också SMS vidare till en adress (sms_url) i 46elks. Det går bra: varje SMS hanteras en gång.");
        return new SmsConnectionTestDto(true, messages);
    }
}
