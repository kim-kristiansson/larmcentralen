using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class AlarmEventRepository(AppDbContext db) : IAlarmEventRepository
{
    public async Task AddAsync(AlarmEvent alarmEvent, DateTime keepFrom)
    {
        db.AlarmEvents.Add(alarmEvent);
        await db.SaveChangesAsync();
        await db.AlarmEvents.Where(e => e.ReceivedAt < keepFrom && e.Id != alarmEvent.Id).ExecuteDeleteAsync();
    }

    public async Task<List<AlarmEvent>> GetAfterAsync(int afterId, int max)
        => await db.AlarmEvents.AsNoTracking().Where(e => e.Id > afterId).OrderBy(e => e.Id).Take(max).ToListAsync();

    public async Task<List<AlarmEvent>> GetLatestAsync(int count)
        => await db.AlarmEvents.AsNoTracking().OrderByDescending(e => e.Id).Take(count).ToListAsync();

    // The ids are AUTOINCREMENT, so pruned ids are never handed out again; the newest row always has the highest.
    public async Task<int> GetLatestIdAsync()
        => await db.AlarmEvents.MaxAsync(e => (int?)e.Id) ?? 0;
}
