using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>Alarms that came in by SMS, kept a year for Aviseringar and Statistik. See <see cref="AlarmEvent"/>.</summary>
public class AlarmEventService(IAlarmEventRepository repo) : IAlarmEventService
{
    /// <summary>The most one call returns, both after an id and as the latest.</summary>
    public const int PageSize = 100;

    public async Task<AlarmEventDto> RecordAsync(int alarmId, string severity, string equipmentTitle, string alarmCode, string title,
        string? description, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        var added = new AlarmEvent
        {
            AlarmId = alarmId,
            ReceivedAt = at,
            Severity = Truncate(severity, 20)!,
            EquipmentTitle = Truncate(equipmentTitle, 200)!,
            AlarmCode = Truncate(alarmCode, 50)!,
            Title = Truncate(title, 300)!,
            Description = Truncate(string.IsNullOrWhiteSpace(description) ? null : description.Trim(), 1000),
        };
        await repo.AddAsync(added, at - AlarmEvent.KeptFor);
        return ToDto(added);
    }

    public async Task<AlarmEventsDto> GetAsync(int? afterId)
    {
        var latest = await repo.GetLatestIdAsync();
        if (afterId is not { } after) return new AlarmEventsDto([], latest);
        return new AlarmEventsDto((await repo.GetAfterAsync(after, PageSize)).Select(ToDto).ToList(), latest);
    }

    public async Task<AlarmEventsDto> GetLatestAsync(int count)
    {
        var events = await repo.GetLatestAsync(Math.Clamp(count, 1, PageSize));
        return new AlarmEventsDto(events.Select(ToDto).ToList(), events.Count > 0 ? events[0].Id : await repo.GetLatestIdAsync());
    }

    private static AlarmEventDto ToDto(AlarmEvent e)
        => new(e.Id, e.AlarmId, e.ReceivedAt, e.Severity, e.EquipmentTitle, e.AlarmCode, e.Title, e.Description);

    private static string? Truncate(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];
}
