using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface ISharePointSettingsRepository
{
    /// <summary>The row, or null before anything has been saved.</summary>
    SharePointSettings? Find();

    void Add(SharePointSettings settings);
    Task SaveChangesAsync(CancellationToken ct = default);
}
