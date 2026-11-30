using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>
/// Which SMS the alarm webhook acts on: only from a configured sender (the plant's alarm system, OCSS)
/// to the configured 46elks number. Until both are set, every SMS is turned away.
/// </summary>
public class SmsSettingsService(ISmsSettingsRepository repo, ISecretProtector protector) : ISmsSettingsService
{
    /// <summary>Plenty for one alarm system with a spare modem or two.</summary>
    public const int MaxSenders = 20;

    /// <summary>The name a sender gets when it was saved without one (numbers from before senders had names).</summary>
    public const string DefaultSenderName = "Larmsystemet";

    public async Task<SmsSettingsDto> GetAsync() => ToDto(await repo.GetAsync());

    public async Task<WriteResult<SmsSettingsDto>> UpdateAsync(UpdateSmsSettingsDto dto, DateTime? now = null)
    {
        string? elksNumber = null;
        if (dto.ElksNumber is { } typed && !string.IsNullOrWhiteSpace(typed))
        {
            elksNumber = SwedishPhoneNumber.Normalise(typed);
            if (elksNumber is null)
                return WriteResult<SmsSettingsDto>.Invalid($"46elks-numret \"{typed.Trim()}\" är inte ett svenskt telefonnummer.");
        }

        var username = dto.ElksUsername?.Trim();
        if (username is { Length: > 100 } || (username?.Any(char.IsWhiteSpace) ?? false))
            return WriteResult<SmsSettingsDto>.Invalid("API-användarnamnet till 46elks ser inte rätt ut.");

        var settings = await repo.GetAsync();

        List<SmsSender>? senders = null;
        if (dto.Senders is not null)
        {
            // Numbers with names (the admin page): every row needs a name, and a number may only be there once.
            senders = [];
            foreach (var row in dto.Senders.Where(s => !string.IsNullOrWhiteSpace(s.Number) || !string.IsNullOrWhiteSpace(s.Name)))
            {
                var normalised = SwedishPhoneNumber.Normalise(row.Number);
                if (normalised is null)
                    return WriteResult<SmsSettingsDto>.Invalid($"Avsändaren \"{row.Number?.Trim()}\" är inte ett svenskt telefonnummer.");
                var name = row.Name?.Trim() ?? "";
                if (name.Length == 0)
                    return WriteResult<SmsSettingsDto>.Invalid($"Ange ett namn för {row.Number.Trim()}, t.ex. OCSS SQ-linjen.");
                if (name.Length > SmsSender.MaxNameLength)
                    return WriteResult<SmsSettingsDto>.Invalid($"Namnet {name} är för långt (högst {SmsSender.MaxNameLength} tecken).");
                if (senders.Any(s => s.Number == normalised))
                    return WriteResult<SmsSettingsDto>.Invalid($"Numret {row.Number.Trim()} finns redan bland larmsystemets nummer.");
                senders.Add(new SmsSender { Name = name, Number = normalised });
            }
        }
        else if (dto.SenderNumbers is not null)
        {
            // Numbers only (older apps): a number already there keeps its name, a new one gets the default name.
            senders = [];
            foreach (var number in dto.SenderNumbers.Where(n => !string.IsNullOrWhiteSpace(n)))
            {
                var normalised = SwedishPhoneNumber.Normalise(number);
                if (normalised is null)
                    return WriteResult<SmsSettingsDto>.Invalid($"Avsändaren \"{number.Trim()}\" är inte ett svenskt telefonnummer.");
                if (senders.All(s => s.Number != normalised))
                    senders.Add(new SmsSender { Name = settings.SenderFor(normalised)?.Name ?? DefaultSenderName, Number = normalised });
            }
        }
        if (senders is { Count: > MaxSenders })
            return WriteResult<SmsSettingsDto>.Invalid($"Högst {MaxSenders} avsändare.");

        var at = now ?? DateTime.UtcNow;
        var numberBefore = settings.ElksNumber;
        var loginBefore = (settings.ElksUsername, settings.ElksPasswordProtected);

        if (dto.ElksNumber is not null) settings.ElksNumber = elksNumber;
        if (senders is not null) settings.Senders = senders;

        if (username is not null)
        {
            if (username.Length == 0)
            {
                settings.ElksUsername = null;
                settings.ElksPasswordProtected = null;
            }
            else
            {
                if (username != settings.ElksUsername && string.IsNullOrEmpty(dto.ElksPassword))
                    settings.ElksPasswordProtected = null;
                settings.ElksUsername = username;
            }
        }
        if (!string.IsNullOrEmpty(dto.ElksPassword))
        {
            if (settings.ElksUsername is null)
                return WriteResult<SmsSettingsDto>.Invalid("Ange API-användarnamnet till 46elks också.");
            settings.ElksPasswordProtected = protector.Protect(dto.ElksPassword);
        }
        if (settings.ElksUsername is not null && settings.ElksPasswordProtected is null)
            return WriteResult<SmsSettingsDto>.Invalid("Ange API-lösenordet till 46elks också.");

        if (settings.ElksNumber is not null && settings.SenderFor(settings.ElksNumber) is not null)
            return WriteResult<SmsSettingsDto>.Invalid("46elks-numret kan inte också vara en avsändare.");

        // A new login or 46elks number: the last test no longer says anything about them.
        var loginChanged = loginBefore != (settings.ElksUsername, settings.ElksPasswordProtected);
        if (loginChanged) settings.LoginChangedAt = settings.ElksUsername is null ? null : at;
        if (loginChanged || numberBefore != settings.ElksNumber)
        {
            settings.LastTestAt = null;
            settings.LastTestOk = false;
            settings.LastTestMessages = [];
        }

        settings.UpdatedAt = at;
        await repo.SaveChangesAsync();
        return WriteResult<SmsSettingsDto>.Ok(ToDto(settings));
    }

    public async Task<SmsCheck> CheckIncomingAsync(string? from, string? to)
    {
        var settings = await repo.GetAsync();
        if (settings.ElksNumber is null)
            return new SmsCheck(false, "Inget 46elks-nummer är inställt.");
        if (settings.Senders.Count == 0)
            return new SmsCheck(false, "Inga avsändare är inställda.");
        if (!SwedishPhoneNumber.SameNumber(to, settings.ElksNumber))
            return new SmsCheck(false, $"Skickat till {Show(to)}, inte till 46elks-numret.");
        if (SwedishPhoneNumber.Normalise(from) is not { } sender || settings.SenderFor(sender) is null)
            return new SmsCheck(false, $"{Show(from)} är inte en godkänd avsändare.");
        return new SmsCheck(true, null);
    }

    public async Task RecordAsync(SmsReceived sms, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        var settings = await repo.GetAsync();
        settings.LastSmsAt = at;
        settings.LastSmsFrom = Truncate(sms.From, 50);
        settings.LastSmsAccepted = sms.Result != IncomingSmsResult.Rejected;
        settings.LastSmsResult = Truncate(sms.ResultText, 500);
        await repo.SaveChangesAsync();

        await repo.AddIncomingAsync(new IncomingSms
        {
            ReceivedAt = at,
            From = Truncate(sms.From, 50),
            Message = Truncate(sms.Message ?? "", 2000)!,
            Result = sms.Result,
            ResultText = Truncate(sms.ResultText, 500)!,
            AlarmId = sms.AlarmId,
            EquipmentTitle = Truncate(sms.EquipmentTitle, 200),
            AlarmCode = Truncate(sms.AlarmCode, 50),
            AlarmTitle = Truncate(sms.AlarmTitle, 300),
        }, at - IncomingSms.KeptFor);
    }

    /// <summary>The most one call returns.</summary>
    public const int IncomingPageSize = 200;

    public async Task<IncomingSmsListDto?> GetIncomingAsync(int latest, string? result = null)
    {
        IncomingSmsResult? only = null;
        if (!string.IsNullOrWhiteSpace(result))
        {
            if (!Enum.TryParse<IncomingSmsResult>(result, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)) return null;
            only = parsed;
        }
        var items = await repo.GetIncomingAsync(Math.Clamp(latest, 1, IncomingPageSize), only);
        var counts = await repo.CountIncomingAsync();
        return new IncomingSmsListDto(
            items.Select(s => new IncomingSmsDto(s.Id, s.ReceivedAt, s.From, s.Message, s.Result.ToString(), s.ResultText,
                s.AlarmId, s.EquipmentTitle, s.AlarmCode, s.AlarmTitle)).ToList(),
            counts.GetValueOrDefault(IncomingSmsResult.Accepted),
            counts.GetValueOrDefault(IncomingSmsResult.Unrecognised),
            counts.GetValueOrDefault(IncomingSmsResult.Rejected));
    }

    public async Task RecordTestAsync(bool ok, List<string> messages, DateTime? now = null)
    {
        var settings = await repo.GetAsync();
        settings.LastTestAt = now ?? DateTime.UtcNow;
        settings.LastTestOk = ok;
        settings.LastTestMessages = messages.Select(m => m.Length > 500 ? m[..500] : m).Take(20).ToList();
        await repo.SaveChangesAsync();
    }

    public async Task<ElksLogin?> GetElksLoginAsync()
    {
        var settings = await repo.GetAsync();
        if (settings.ElksUsername is null || settings.ElksPasswordProtected is null) return null;
        var password = protector.Unprotect(settings.ElksPasswordProtected)
                       ?? throw new InvalidOperationException(UnreadablePassword);
        return new ElksLogin(settings.ElksUsername, password);
    }

    /// <summary>Shown when the saved password can't be decrypted any more.</summary>
    public const string UnreadablePassword = "Det sparade lösenordet till 46elks kan inte läsas längre (serverns nycklar har bytts). Ange det igen under SMS-larm.";

    public async Task<SmsFetchState> GetFetchStateAsync()
    {
        var settings = await repo.GetAsync();
        return new SmsFetchState(settings.ElksNumber, settings.FetchedUntil);
    }

    public async Task RecordFetchAsync(DateTime at, DateTime? fetchedUntil, string? error)
    {
        var settings = await repo.GetAsync();
        settings.LastFetchAt = at;
        settings.LastFetchError = Truncate(error, 500);
        if (fetchedUntil is { } until && (settings.FetchedUntil is null || until > settings.FetchedUntil))
            settings.FetchedUntil = until;
        await repo.SaveChangesAsync();
    }

    public async Task<List<UnrecognisedSmsDto>> GetUnrecognisedAsync()
        => (await repo.GetIncomingAsync(IncomingSms.MaxUnrecognised, IncomingSmsResult.Unrecognised))
            .Select(s => new UnrecognisedSmsDto(s.Id, s.ReceivedAt, s.From, s.Message)).ToList();

    public Task<bool> DeleteUnrecognisedAsync(int? id) => repo.DeleteIncomingAsync(IncomingSmsResult.Unrecognised, id);

    public Task<bool> DeleteRejectedAsync(int? id) => repo.DeleteIncomingAsync(IncomingSmsResult.Rejected, id);

    private static string Show(string? number) => string.IsNullOrWhiteSpace(number) ? "okänt nummer" : number.Trim();

    private static string? Truncate(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];

    private static SmsSettingsDto ToDto(SmsSettings s) => new(
        s.ElksNumber,
        [.. s.Senders.Select(x => x.Number)],
        s.LastSmsAt is { } at ? new LastSmsDto(at, s.LastSmsFrom, s.LastSmsAccepted, s.LastSmsResult ?? "") : null,
        s.UpdatedAt,
        s.LastFetchAt is { } fetched ? new LastFetchDto(fetched, s.LastFetchError) : null,
        s.ElksUsername,
        s.ElksPasswordProtected is not null,
        null,
        [.. s.Senders.Select(x => new SmsSenderDto(x.Name, x.Number))],
        s.LastTestAt is { } tested ? new SmsTestDto(tested, s.LastTestOk, [.. s.LastTestMessages]) : null,
        s.LoginChangedAt);
}
