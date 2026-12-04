using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261204102957_AddPictures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Pictures",
            columns: table => new
            {
                Name = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                Content = table.Column<byte[]>(type: "BLOB", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UnusedSince = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Pictures", x => x.Name);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Pictures");
    }
}
