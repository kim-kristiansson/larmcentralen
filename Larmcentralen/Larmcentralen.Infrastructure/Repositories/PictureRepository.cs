using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class PictureRepository(AppDbContext db) : IPictureRepository
{
    public Task<byte[]?> GetContentAsync(string name, CancellationToken ct = default)
        => db.Pictures.Where(p => p.Name == name).Select(p => p.Content).FirstOrDefaultAsync(ct);

    // One statement, so two admins sending the same picture at once can't collide.
    public Task AddAsync(string name, byte[] content, CancellationToken ct = default)
        => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Pictures" ("Name", "Content", "CreatedAt") VALUES ({name}, {content}, {DateTime.UtcNow})
            ON CONFLICT ("Name") DO UPDATE SET "UnusedSince" = NULL
            """, ct);

    public async Task<List<string>> UseAsync(IReadOnlyCollection<string> names, CancellationToken ct = default)
    {
        if (names.Count == 0) return [];
        await db.Pictures.Where(p => names.Contains(p.Name) && p.UnusedSince != null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.UnusedSince, (DateTime?)null), ct);
        var found = await db.Pictures.Where(p => names.Contains(p.Name)).Select(p => p.Name).ToListAsync(ct);
        return names.Except(found).ToList();
    }

    public async Task<int> EraseUnusedAsync(DateTime now, DateTime cutoff, CancellationToken ct = default)
    {
        var pictures = await db.Pictures.Select(p => new { p.Name, p.UnusedSince }).ToListAsync(ct);
        if (pictures.Count == 0) return 0;

        var texts = await db.Solutions.IgnoreQueryFilters().Where(s => s.Content != null && s.Content.Contains(Picture.Folder + "/"))
            .Select(s => s.Content).ToListAsync(ct);
        texts.AddRange(await db.SolutionSuggestions
            .Where(s => s.Status == SuggestionStatus.Pending && s.Content != null && s.Content.Contains(Picture.Folder + "/"))
            .Select(s => s.Content).ToListAsync(ct));
        var used = texts.SelectMany(Picture.NamesIn).ToHashSet();

        var back = pictures.Where(p => p.UnusedSince is not null && used.Contains(p.Name)).Select(p => p.Name).ToList();
        if (back.Count > 0)
            await db.Pictures.Where(p => back.Contains(p.Name)).ExecuteUpdateAsync(s => s.SetProperty(p => p.UnusedSince, (DateTime?)null), ct);
        var unused = pictures.Where(p => p.UnusedSince is null && !used.Contains(p.Name)).Select(p => p.Name).ToList();
        if (unused.Count > 0)
            await db.Pictures.Where(p => unused.Contains(p.Name)).ExecuteUpdateAsync(s => s.SetProperty(p => p.UnusedSince, now), ct);

        // UnusedSince is checked again here: a save may have taken one of them in use since the read above.
        var old = pictures.Where(p => p.UnusedSince <= cutoff && !used.Contains(p.Name)).Select(p => p.Name).ToList();
        return old.Count == 0 ? 0 : await db.Pictures.Where(p => old.Contains(p.Name) && p.UnusedSince != null).ExecuteDeleteAsync(ct);
    }
}
