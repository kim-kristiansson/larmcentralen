using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface ISharePointDocumentRepository
{
    /// <summary>Every instruktion that is not in the bin, with its larm, their codes, units and avdelningar. Not tracked.</summary>
    Task<List<Solution>> GetActiveSolutionsAsync(CancellationToken ct = default);

    /// <summary>Every row, tracked.</summary>
    Task<List<SharePointDocument>> GetAllAsync(CancellationToken ct = default);

    /// <summary>The folders of avdelningar and units, tracked.</summary>
    Task<List<SharePointFolder>> GetFoldersAsync(CancellationToken ct = default);

    /// <summary>The pictures with those names. One that is missing is left out.</summary>
    Task<Dictionary<string, byte[]>> GetPicturesAsync(IReadOnlyCollection<string> names, CancellationToken ct = default);

    void Add(SharePointDocument document);
    void Add(SharePointFolder folder);
    void Remove(SharePointFolder folder);
    Task SaveChangesAsync(CancellationToken ct = default);
}
