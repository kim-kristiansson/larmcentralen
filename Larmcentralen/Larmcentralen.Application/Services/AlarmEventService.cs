using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>Short-lived "an alarm just came in" events for the apps' notifications. See <see cref="AlarmEvent"/>.</summary>
public class AlarmEventService(IAlarmEventRepository repo) : IAlarmEventService
{
    public const int PageSize = 100;

    public async Task RecordAsync(int alarmId, string severity, string equipmentTitle, string alarmCode, string title,
        string? description, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        await repo.AddAsync(new AlarmEvent
        {
            AlarmId = alarmId,
            ReceivedAt = at,
            Severity = Truncate(severity, 20)!,
            EquipmentTitle = Truncate(equipmentTitle, 200)!,
            AlarmCode = Truncate(alarmCode, 50)!,
            Title = Truncate(title, 300)!,
            Description = Truncate(string.IsNullOrWhiteSpace(description) ? null : description.Trim(), 1000),
        }, at - AlarmEvent.KeptFor);
    }

    public async Task<AlarmEventsDto> GetAsync(int? afterId)
    {
        var latest = await repo.GetLatestIdAsync();
        if (afterId is not { } after) return new AlarmEventsDto([], latest);

        var events = await repo.GetAfterAsync(after, PageSize);
        return new AlarmEventsDto(events.Select(e => new AlarmEventDto(e.Id, e.AlarmId, e.ReceivedAt, e.Severity,
            e.EquipmentTitle, e.AlarmCode, e.Title, e.Description)).ToList(), latest);
    }

    private static string? Truncate(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];
}
