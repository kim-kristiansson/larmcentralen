using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class ContactOrderRepository(AppDbContext db) : IContactOrderRepository
{
    public Task<List<ContactOrderEntry>> GetAsync(ContactScope scope, int scopeId)
        => InScope(scope, scopeId).Include(e => e.Contact).ThenInclude(c => c.Role)
            .OrderBy(e => e.Position).ThenBy(e => e.Id).ToListAsync();

    public async Task ReplaceAsync(ContactScope scope, int scopeId, IReadOnlyList<int> contactIds)
    {
        // One transaction: if the insert fails (a contact removed meanwhile), the old order stays.
        await using var tx = await db.Database.BeginTransactionAsync();
        await ReplaceCoreAsync(scope, scopeId, contactIds);
        await tx.CommitAsync();
    }

    public async Task<IReadOnlyList<int>> ChangeAsync(ContactScope scope, int scopeId, Func<List<int>, List<int>> change)
    {
        // Read and write in one transaction, so two admins ticking at once don't lose one of the changes.
        await using var tx = await db.Database.BeginTransactionAsync();
        var current = await InScope(scope, scopeId).OrderBy(e => e.Position).ThenBy(e => e.Id).Select(e => e.ContactId).ToListAsync();
        var next = change(current);
        if (!next.SequenceEqual(current)) await ReplaceCoreAsync(scope, scopeId, next);
        await tx.CommitAsync();
        return next;
    }

    private async Task ReplaceCoreAsync(ContactScope scope, int scopeId, IReadOnlyList<int> contactIds)
    {
        db.ContactOrderEntries.RemoveRange(await InScope(scope, scopeId).ToListAsync());
        // Save the removal first: the same contact may come back, and the unique index would see both rows.
        await db.SaveChangesAsync();
        for (var i = 0; i < contactIds.Count; i++)
            db.ContactOrderEntries.Add(ContactOrderEntry.For(scope, scopeId, contactIds[i], i));
        await db.SaveChangesAsync();
    }

    public Task<List<ContactOrderEntry>> GetForContactAsync(int contactId)
        => InUse().Where(e => e.ContactId == contactId).ToListAsync();

    public Task<List<ContactOrderEntry>> GetAllInUseAsync()
        => InUse().OrderBy(e => e.Position).ThenBy(e => e.Id).ToListAsync();

    /// <summary>Only places that are in use: an avdelning, unit or alarm in the bin is hidden by its query filter.</summary>
    private IQueryable<ContactOrderEntry> InUse()
        => db.ContactOrderEntries.AsNoTracking()
            .Where(e => (e.AreaId != null && db.Areas.Any(a => a.Id == e.AreaId))
                        || (e.EquipmentId != null && db.Equipment.Any(u => u.Id == e.EquipmentId))
                        || (e.AlarmId != null && db.Alarms.Any(a => a.Id == e.AlarmId)));

    private IQueryable<ContactOrderEntry> InScope(ContactScope scope, int scopeId) => scope switch
    {
        ContactScope.Area => db.ContactOrderEntries.Where(e => e.AreaId == scopeId),
        ContactScope.Equipment => db.ContactOrderEntries.Where(e => e.EquipmentId == scopeId),
        _ => db.ContactOrderEntries.Where(e => e.AlarmId == scopeId)
    };
}
