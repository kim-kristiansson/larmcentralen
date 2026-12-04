using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface IPictureRepository
{
    Task<byte[]?> GetContentAsync(string name, CancellationToken ct = default);

    /// <summary>Adds the picture, or does nothing but mark it as fresh when it is already there.</summary>
    Task AddAsync(string name, byte[] content, CancellationToken ct = default);

    /// <summary>The names that aren't on the server. The others are marked as in use, so the clean-up leaves them alone.</summary>
    Task<List<string>> UseAsync(IReadOnlyCollection<string> names, CancellationToken ct = default);

    /// <summary>
    /// Marks the pictures no text uses (the Papperskorg and waiting förslag count as using) and erases those that have
    /// been unused since before the cutoff. Returns how many.
    /// </summary>
    Task<int> EraseUnusedAsync(DateTime now, DateTime cutoff, CancellationToken ct = default);
}
