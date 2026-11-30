using System.Text.RegularExpressions;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Api.Services;

/// <summary>
/// Handles an alarm SMS from the plant's alarm system (OCSS), passed on by 46elks. Only SMS from a configured sender
/// to the configured 46elks number count (Inställningar, SMS-larm). The alarm is looked up in the knowledge base by
/// unit and code. One that isn't documented yet is added, like the import adds alarms: the unit too if needed
/// (beside the other OCSS units), the shared code, and the SMS text as the unit's own text, priority Låg. An SMS
/// that doesn't look like an alarm is kept word for word in the incoming log (Okänt format).
/// Every alarm that is found or added is also kept a year as an AlarmEvent, for Aviseringar and Statistik in the apps.
/// What happened to the last SMS is kept for the admin page.
/// </summary>
public partial class SmsAlarmService(
    IAlarmRepository alarmRepo,
    IEquipmentRepository equipmentRepo,
    IEquipmentService equipmentService,
    IAlarmService alarmService,
    ISmsSettingsService settings,
    IAlarmEventService events,
    ILiveNotifier live,
    HandledSmsIds handled,
    ILogger<SmsAlarmService> logger)
{
    /// <summary>Handles one SMS. <paramref name="id"/> is 46elks' id: an SMS seen before is skipped.</summary>
    public async Task ProcessSmsAsync(string? from, string? to, string? message, string? id = null)
    {
        if (!handled.TryMark(id))
        {
            logger.LogInformation("SMS {Id} already handled", id);
            return;
        }

        var check = await settings.CheckIncomingAsync(from, to);
        if (!check.Accepted)
        {
            logger.LogWarning("SMS from {From} to {To} turned away: {Reason}", from, to, check.Reason);
            await settings.RecordAsync(new SmsReceived(from, message, IncomingSmsResult.Rejected, check.Reason!));
            return;
        }

        logger.LogInformation("SMS received from {From}: {Message}", from, message);
        await settings.RecordAsync(await HandleAsync(from, message));
    }


    /// <summary>What became of it, with a Swedish text for the admin page.</summary>
    private async Task<SmsReceived> HandleAsync(string? from, string? message)
    {
        SmsReceived Done(string text) => new(from, message, IncomingSmsResult.Accepted, text);

        if (ParseSms(message) is not var (equipment, alarmCode, description))
        {
            // Kept word for word, so a format we don't know yet can be added later.
            logger.LogWarning("Could not parse SMS: {Message}", message);
            return new SmsReceived(from, message, IncomingSmsResult.Unrecognised,
                "Texten känns inte igen som ett larm (väntade \"… Line : T102 : M206.6 …\"). SMS:et sparas ord för ord under Inkomna SMS, Okänt format.");
        }

        var units = await equipmentRepo.FindByTitleAsync(equipment, null);
        if (units.Count > 1)
            return Done($"Enheten {equipment} finns på flera avdelningar, så det går inte att veta vilken som menas.");

        string? added = null;
        var unitId = units.SingleOrDefault()?.Id;
        if (unitId is null)
        {
            // Not documented yet: add the unit the way the import does, beside the alarm system's other units.
            if (await OcssAreaAsync() is not { } areaId)
                return Done($"Enheten {equipment} finns inte, och larmsystemets enheter (kategori OCSS) finns inte på en enda avdelning att lägga den på.");
            var created = await equipmentService.CreateAsync(new CreateEquipmentDto(equipment, null, OcssCategory, null, areaId));
            if (created.Status != WriteStatus.Ok)
                return Done($"Enheten {equipment} finns inte och kunde inte läggas till: {created.Error ?? created.Status.ToString()}");
            unitId = created.Value!.Id;
            added = $"Enheten {equipment} och larmet";
            logger.LogInformation("Unit {Equipment} added from an alarm SMS", equipment);
        }

        var alarm = await alarmRepo.FindByCodeAsync(unitId.Value, alarmCode);
        if (alarm is null)
        {
            // Not documented yet: add it like the other alarms, with the unit's own text from the SMS and the shared
            // code (added to the code list if new). Priority Låg, as imported alarms start out.
            var title = description.Length > 0 ? description : alarmCode;
            if (title.Length > 300) title = title[..300];
            var result = await alarmService.CreateAsync(new CreateAlarmDto(title, alarmCode, "Låg",
                $"Lades till automatiskt från ett SMS-larm {DateTime.Now:yyyy-MM-dd HH:mm}. Saknar instruktioner.", unitId.Value));
            alarm = await alarmRepo.FindByCodeAsync(unitId.Value, alarmCode); // another SMS may have added it meanwhile
            if (alarm is null)
                return Done($"{alarmCode} på {equipment} finns inte och kunde inte läggas till: {result.Error ?? result.Status.ToString()}");
            if (result.Status == WriteStatus.Ok) added ??= "Larmet";
            logger.LogInformation("Alarm {Code} on {Equipment} added from an alarm SMS", alarmCode, equipment);
        }

        var code = alarm.AlarmCode!.Code;
        var unit = alarm.Equipment.Title;
        // A unit or alarm added from the SMS isn't a write through a controller, so tell the apps here.
        if (added is not null) live.DataChanged();
        await RecordEventAsync(alarm, code, unit, description);
        var addedText = added is null ? "" : $" {added} fanns inte och har lagts till. Lägg till instruktioner i larmcentralen.";
        logger.LogInformation("Alarm {Code} on {Equipment} ({Severity}) received", code, unit, alarm.Severity);
        return new SmsReceived(from, message, IncomingSmsResult.Accepted, $"{code} på {unit} ({alarm.Severity}).{addedText}",
            alarm.Id, unit, code, alarm.Title);
    }

    /// <summary>
    /// Keeps that the alarm came in (Aviseringar, Statistik) and tells the open apps at once. A failure here is only logged.
    /// </summary>
    private async Task RecordEventAsync(Alarm alarm, string code, string unit, string description)
    {
        try
        {
            var kept = await events.RecordAsync(alarm.Id, alarm.Severity, unit, code, alarm.Title, description);
            await live.AlarmReceivedAsync(kept);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not record the alarm event for {Code} on {Equipment}", code, unit);
        }
    }

    /// <summary>The category the import and SMS alarms give the alarm system's units.</summary>
    public const string OcssCategory = "OCSS";

    /// <summary>
    /// Where a new unit from an SMS goes: the avdelning the alarm system's units (category OCSS) are in, today
    /// SQ-linan. Every alarm on the number comes from that line now. If another line ever shares the number, the
    /// line in the SMS ("T10-T7 Line") is how to tell them apart. Null when they aren't all in one avdelning.
    /// </summary>
    private async Task<int?> OcssAreaAsync()
    {
        var areas = (await equipmentRepo.GetAllAsync())
            .Where(e => string.Equals(e.Category, OcssCategory, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.AreaId)
            .Distinct()
            .ToList();
        return areas.Count == 1 ? areas[0] : null;
    }

    /// <summary>
    /// The unit, the code and the rest of the text. OCSS writes them as
    /// "06:56 / T10-T7 Line : T102 : M206.6 Ingen svarssignal tandbrännare ytterlucka".
    /// </summary>
    public static (string Equipment, string AlarmCode, string Description)? ParseSms(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var match = AlarmPattern().Match(message);
        if (!match.Success) return null;

        return (match.Groups[1].Value.Trim(), match.Groups[2].Value.Trim(), match.Groups[3].Value.Trim());
    }

    [GeneratedRegex(@"Line\s*:\s*(\w+)\s*:\s*(\S+)\s*(.*)", RegexOptions.Singleline)]
    private static partial Regex AlarmPattern();
}
