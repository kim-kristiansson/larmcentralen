using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <summary>
/// One row per file instead of one per instruktion. The .docx already in SharePoint becomes the one for the instruktion's
/// first larm, so it keeps its history. Without a hash everything still active is sent again, to its new place.
/// </summary>
public partial class _20261203115307_OrganizeSharePointFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SharePointFiles",
            columns: table => new
            {
                SolutionId = table.Column<int>(type: "INTEGER", nullable: false),
                AlarmId = table.Column<int>(type: "INTEGER", nullable: false),
                DriveId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                ItemId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Path = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                ColumnsSet = table.Column<bool>(type: "INTEGER", nullable: false),
                Revision = table.Column<int>(type: "INTEGER", nullable: false),
                Archived = table.Column<bool>(type: "INTEGER", nullable: false),
                SyncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SharePointFiles", x => new { x.SolutionId, x.AlarmId });
            });

        migrationBuilder.CreateTable(
            name: "SharePointFolders",
            columns: table => new
            {
                Key = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                DriveId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                ItemId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SharePointFolders", x => x.Key);
            });

        // AlarmId 0 is the .md. One whose larm is gone gets -1, which no larm has, and goes to _Arkiv.
        migrationBuilder.Sql("""
            INSERT INTO SharePointFiles (SolutionId, AlarmId, DriveId, ItemId, ColumnsSet, Revision, Archived, SyncedAt)
            SELECT SolutionId, 0, DriveId, MarkdownItemId, 0, Revision, Archived, SyncedAt FROM SharePointDocuments
            UNION ALL
            SELECT d.SolutionId, COALESCE((SELECT MIN(l.AlarmId) FROM AlarmSolutions l WHERE l.SolutionId = d.SolutionId), -1),
                   d.DriveId, d.DocxItemId, 0, d.Revision, d.Archived, d.SyncedAt FROM SharePointDocuments d;
            """);

        migrationBuilder.DropTable(name: "SharePointDocuments");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SharePointDocuments",
            columns: table => new
            {
                SolutionId = table.Column<int>(type: "INTEGER", nullable: false),
                DriveId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                DocxItemId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                MarkdownItemId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                Revision = table.Column<int>(type: "INTEGER", nullable: false),
                Archived = table.Column<bool>(type: "INTEGER", nullable: false),
                SyncedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SharePointDocuments", x => x.SolutionId);
            });

        migrationBuilder.Sql("""
            INSERT INTO SharePointDocuments (SolutionId, DriveId, DocxItemId, MarkdownItemId, Revision, Archived, SyncedAt)
            SELECT t.SolutionId, t.DriveId,
                   (SELECT f.ItemId FROM SharePointFiles f WHERE f.SolutionId = t.SolutionId AND f.AlarmId <> 0 ORDER BY f.Archived, f.AlarmId LIMIT 1),
                   t.ItemId, t.Revision, t.Archived, t.SyncedAt
            FROM SharePointFiles t WHERE t.AlarmId = 0;
            """);

        migrationBuilder.DropTable(name: "SharePointFiles");
        migrationBuilder.DropTable(name: "SharePointFolders");
    }
}
