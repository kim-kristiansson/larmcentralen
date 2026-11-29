namespace Larmcentralen.Application.DTOs;

/// <summary>
/// Settings for incoming alarm SMS (admin only). Numbers are in international form (+46…).
/// <see cref="LastSms"/> is null until the first SMS has come in.
/// The 46elks password is write-only: only <see cref="HasElksPassword"/> says whether one is saved.
/// <see cref="FetchIntervalSeconds"/>: how often the API fetches new SMS from 46elks (0: it doesn't, webhook only).
/// <see cref="Senders"/> are the numbers with their names (<see cref="SenderNumbers"/> the same numbers alone). <see cref="LastTest"/> is
/// the last "Testa anslutningen" (null when none since the login or the 46elks number changed).
/// </summary>
public record SmsSettingsDto(string? ElksNumber, List<string> SenderNumbers, LastSmsDto? LastSms, DateTime? UpdatedAt,
    LastFetchDto? LastFetch = null, string? ElksUsername = null, bool HasElksPassword = false, int? FetchIntervalSeconds = null,
    List<SmsSenderDto>? Senders = null, SmsTestDto? LastTest = null, DateTime? LoginChangedAt = null);

/// <summary>A number the alarm system sends from, with its name ("OCSS SQ-linjen").</summary>
public record SmsSenderDto(string Name, string Number);

/// <summary>A "Testa anslutningen": when, whether it worked, and what it said (Swedish).</summary>
public record SmsTestDto(DateTime At, bool Ok, List<string> Messages);

/// <summary>The last SMS that came in, and what happened to it (Swedish).</summary>
public record LastSmsDto(DateTime ReceivedAt, string? From, bool Accepted, string Result);

/// <summary>
/// A change to the SMS settings. Numbers may be written any Swedish way (070-123 45 67, +4670…).
/// A field left out (null) keeps its value; "" clears the 46elks number and [] removes every sender.
/// <see cref="ElksUsername"/> and <see cref="ElksPassword"/> are the company's own 46elks API login (best a subaccount);
/// "" as username removes the saved login (then nothing is fetched). <see cref="Senders"/> (numbers with names) wins
/// over <see cref="SenderNumbers"/> (numbers only: a number already there keeps its name, a new one is called "Larmsystemet").
/// </summary>
public record UpdateSmsSettingsDto(string? ElksNumber, List<string>? SenderNumbers, string? ElksUsername = null, string? ElksPassword = null,
    List<SmsSenderDto>? Senders = null);

/// <summary>Whether an incoming SMS may be acted on, and if not, why (Swedish).</summary>
public record SmsCheck(bool Accepted, string? Reason);

/// <summary>When the API last asked 46elks for new SMS, and why it failed (Swedish) when it did.</summary>
public record LastFetchDto(DateTime At, string? Error);

/// <summary>What fetching from 46elks needs: the number to fetch for and where the last fetch stopped.</summary>
public record SmsFetchState(string? ElksNumber, DateTime? FetchedUntil);

/// <summary>A 46elks API login (HTTP Basic: API username and API password).</summary>
public record ElksLogin(string Username, string Password);

/// <summary>Result of "Testa anslutningen": whether 46elks accepted the login and the number is on the account (Swedish).</summary>
public record SmsConnectionTestDto(bool Ok, List<string> Messages);

/// <summary>An SMS from the alarm system that didn't match the alarm format, word for word.</summary>
public record UnrecognisedSmsDto(int Id, DateTime ReceivedAt, string? From, string Message);

/// <summary>An SMS that reached the server and what became of it, to be logged (see IncomingSms).</summary>
public record SmsReceived(string? From, string? Message, Larmcentralen.Domain.Entities.IncomingSmsResult Result, string ResultText,
    int? AlarmId = null, string? EquipmentTitle = null, string? AlarmCode = null, string? AlarmTitle = null);

/// <summary>
/// One incoming SMS for "Inkomna SMS". <see cref="Result"/> is "Accepted" (an alarm), "Unrecognised" (not in the alarm
/// format) or "Rejected" (turned away). For an alarm, the unit, code and title are set.
/// </summary>
public record IncomingSmsDto(int Id, DateTime ReceivedAt, string? From, string Message, string Result, string ResultText,
    int? AlarmId, string? EquipmentTitle, string? AlarmCode, string? AlarmTitle);

/// <summary>The latest incoming SMS (newest first) and how many are kept of each result.</summary>
public record IncomingSmsListDto(List<IncomingSmsDto> Items, int Accepted, int Unrecognised, int Rejected);
