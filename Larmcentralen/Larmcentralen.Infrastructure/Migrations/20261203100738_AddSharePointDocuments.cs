using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261203100738_AddSharePointDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SharePointDocuments");
    }
}
