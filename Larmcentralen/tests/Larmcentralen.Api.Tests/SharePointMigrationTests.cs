using Larmcentralen.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Larmcentralen.Api.Tests;

/// <summary>The files already in SharePoint are kept track of when the rows go from one per instruktion to one per file.</summary>
public sealed class SharePointMigrationTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"larm-sharepoint-migration-{Guid.NewGuid():N}");

    public SharePointMigrationTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public async Task The_docx_goes_to_the_first_larm_and_both_files_keep_their_ids()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "larmcentralen.db")}").Options);
        await db.GetService<IMigrator>().MigrateAsync("20261203103150_AddSharePointSettings", Ct);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Areas (Id, Title, CreatedAt) VALUES (1, 'SQ-linjen', '2026-01-01 00:00:00');
            INSERT INTO Equipment (Id, Title, AreaId, CreatedAt) VALUES (10, 'T101', 1, '2026-01-01 00:00:00');
            INSERT INTO Alarms (Id, Title, Severity, EquipmentId, IsAcknowledgeOnly, CreatedAt) VALUES
                (100, 'Kylvatten', 'Hög', 10, 0, '2026-01-01 00:00:00'),
                (101, 'Olja', 'Hög', 10, 0, '2026-01-01 00:00:00');
            INSERT INTO Solutions (Id, Title, SortOrder, CreatedAt) VALUES (7, 'Delad', 10, '2026-01-01 00:00:00');
            INSERT INTO AlarmSolutions (AlarmId, SolutionId) VALUES (101, 7), (100, 7);
            INSERT INTO SharePointDocuments (SolutionId, DriveId, DocxItemId, MarkdownItemId, Hash, Revision, Archived) VALUES
                (7, 'b!1', 'docx7', 'md7', 'h', 3, 0),
                (8, 'b!1', 'docx8', 'md8', 'h', 1, 1);
            """, Ct);

        await SqliteSetup.MigrateAsync(db, Ct);

        var rows = await db.SharePointDocuments.OrderBy(d => d.SolutionId).ThenByDescending(d => d.AlarmId).ToListAsync(Ct);
        Assert.Equal(
            [(7, 100, "docx7", 3, false), (7, 0, "md7", 3, false), (8, 0, "md8", 1, true), (8, -1, "docx8", 1, true)],
            rows.Select(r => (r.SolutionId, r.AlarmId, r.ItemId!, r.Revision, r.Archived)));
        Assert.All(rows, r => Assert.Null(r.Hash));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
