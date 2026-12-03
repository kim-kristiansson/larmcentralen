using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;

namespace Larmcentralen.Infrastructure.Repositories;

public class SharePointSettingsRepository(AppDbContext db) : ISharePointSettingsRepository
{
    public SharePointSettings? Find() => db.SharePointSettings.FirstOrDefault(s => s.Id == SharePointSettings.SingletonId);

    public void Add(SharePointSettings settings) => db.SharePointSettings.Add(settings);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}
