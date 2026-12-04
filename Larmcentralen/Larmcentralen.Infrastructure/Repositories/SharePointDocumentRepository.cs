using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class SharePointDocumentRepository(AppDbContext db) : ISharePointDocumentRepository
{
    public Task<List<Solution>> GetActiveSolutionsAsync(CancellationToken ct = default)
        => db.Solutions.AsNoTrackingWithIdentityResolution()
            .Include(s => s.Alarms).ThenInclude(a => a.Equipment).ThenInclude(e => e.Area)
            .Include(s => s.Alarms).ThenInclude(a => a.AlarmCode)
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

    public Task<List<SharePointDocument>> GetAllAsync(CancellationToken ct = default)
        => db.SharePointDocuments.OrderBy(d => d.SolutionId).ThenBy(d => d.AlarmId).ToListAsync(ct);

    public Task<List<SharePointFolder>> GetFoldersAsync(CancellationToken ct = default)
        => db.SharePointFolders.ToListAsync(ct);

    public async Task<Dictionary<string, byte[]>> GetPicturesAsync(IReadOnlyCollection<string> names, CancellationToken ct = default)
        => names.Count == 0 ? [] : await db.Pictures.AsNoTracking().Where(p => names.Contains(p.Name)).ToDictionaryAsync(p => p.Name, p => p.Content, ct);

    public void Add(SharePointDocument document) => db.SharePointDocuments.Add(document);
    public void Add(SharePointFolder folder) => db.SharePointFolders.Add(folder);
    public void Remove(SharePointFolder folder) => db.SharePointFolders.Remove(folder);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
