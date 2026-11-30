using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class SmsSettingsRepository(AppDbContext db) : ISmsSettingsRepository
{
    public async Task<SmsSettings> GetAsync()
    {
        var settings = await db.SmsSettings.FirstOrDefaultAsync(s => s.Id == SmsSettings.SingletonId);
        if (settings is not null) return settings;

        settings = new SmsSettings();
        db.SmsSettings.Add(settings);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another request created it at the same moment: use that one.
            db.Entry(settings).State = EntityState.Detached;
            settings = await db.SmsSettings.FirstAsync(s => s.Id == SmsSettings.SingletonId);
        }
        return settings;
    }

    public async Task SaveChangesAsync() => await db.SaveChangesAsync();

    public async Task AddIncomingAsync(IncomingSms sms, DateTime keepFrom)
    {
        db.IncomingSms.Add(sms);
        await db.SaveChangesAsync();
        await db.IncomingSms.Where(s => s.ReceivedAt < keepFrom && s.Id != sms.Id).ExecuteDeleteAsync();
        if (sms.Result == IncomingSmsResult.Unrecognised)
        {
            await db.IncomingSms
                .Where(s => s.Result == IncomingSmsResult.Unrecognised)
                .OrderByDescending(s => s.ReceivedAt).ThenByDescending(s => s.Id)
                .Skip(IncomingSms.MaxUnrecognised)
                .ExecuteDeleteAsync();
        }
    }

    public async Task<List<IncomingSms>> GetIncomingAsync(int max, IncomingSmsResult? result)
        => await (result is { } only ? db.IncomingSms.Where(s => s.Result == only) : db.IncomingSms)
            .AsNoTracking()
            .OrderByDescending(s => s.ReceivedAt).ThenByDescending(s => s.Id)
            .Take(max)
            .ToListAsync();

    public async Task<Dictionary<IncomingSmsResult, int>> CountIncomingAsync()
        => await db.IncomingSms.GroupBy(s => s.Result).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);

    public async Task<bool> DeleteIncomingAsync(IncomingSmsResult result, int? id)
    {
        var ofResult = db.IncomingSms.Where(s => s.Result == result);
        var query = id is null ? ofResult : ofResult.Where(s => s.Id == id);
        return await query.ExecuteDeleteAsync() > 0 || id is null;
    }
}
