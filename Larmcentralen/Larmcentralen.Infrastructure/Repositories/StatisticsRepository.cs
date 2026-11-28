using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class StatisticsRepository(AppDbContext db) : IStatisticsRepository
{
    // The join with Alarms goes through its query filter, so events of binned alarms drop out here.
    public async Task<List<StatisticsEvent>> GetEventsAsync(DateTime from, DateTime to, int? areaId,
        IReadOnlyCollection<string>? equipmentTypes, bool otherThan)
    {
        var alarms = db.Alarms.AsQueryable();
        if (areaId is { } area) alarms = alarms.Where(a => a.Equipment.AreaId == area);
        if (equipmentTypes is not null)
        {
            var names = equipmentTypes.ToList();
            alarms = otherThan
                ? alarms.Where(a => a.Equipment.EquipmentType == null || a.Equipment.EquipmentType == ""
                                    || !names.Contains(a.Equipment.EquipmentType))
                : alarms.Where(a => a.Equipment.EquipmentType != null && names.Contains(a.Equipment.EquipmentType));
        }

        return await db.AlarmEvents.AsNoTracking()
            .Where(e => e.ReceivedAt >= from && e.ReceivedAt < to)
            .Join(alarms, e => e.AlarmId, a => a.Id, (e, a) => new StatisticsEvent(e.AlarmId, e.ReceivedAt, e.Severity))
            .ToListAsync();
    }

    public async Task<List<StatisticsAlarm>> GetAlarmsAsync(IReadOnlyCollection<int> alarmIds)
    {
        var ids = alarmIds.ToList();
        return await db.Alarms.AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .Select(a => new StatisticsAlarm(a.Id, a.Title, a.Severity, a.AlarmCode != null ? a.AlarmCode.Code : null,
                a.EquipmentId, a.Equipment.Title, a.Equipment.EquipmentType, a.Equipment.Area.Title, a.Solutions.Count, a.IsAcknowledgeOnly))
            .ToListAsync();
    }

    public async Task<List<StatisticsEvent>> GetEventsForUnitsAsync(DateTime from, DateTime to, IReadOnlyCollection<int> equipmentIds)
    {
        var ids = equipmentIds.ToList();
        return await db.AlarmEvents.AsNoTracking()
            .Where(e => e.ReceivedAt >= from && e.ReceivedAt < to)
            .Join(db.Alarms.Where(a => ids.Contains(a.EquipmentId)), e => e.AlarmId, a => a.Id,
                (e, a) => new StatisticsEvent(e.AlarmId, e.ReceivedAt, e.Severity))
            .ToListAsync();
    }

    public async Task<StatisticsUnitInfo?> GetUnitAsync(int equipmentId)
        => await Units(db.Equipment.Where(e => e.Id == equipmentId)).FirstOrDefaultAsync();

    public async Task<List<StatisticsUnitInfo>> GetUnitsAsync() => await Units(db.Equipment).ToListAsync();

    private static IQueryable<StatisticsUnitInfo> Units(IQueryable<Domain.Entities.Equipment> units)
        => units.AsNoTracking().Select(e => new StatisticsUnitInfo(e.Id, e.Title, e.EquipmentType, e.AreaId, e.Area.Title));

    public async Task<DateTime?> GetOldestEventAtAsync()
        => await db.AlarmEvents.MinAsync(e => (DateTime?)e.ReceivedAt);
}
