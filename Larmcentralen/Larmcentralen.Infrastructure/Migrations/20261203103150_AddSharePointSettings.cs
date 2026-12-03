using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261203103150_AddSharePointSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SharePointSettings",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                TenantId = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                ClientId = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                CertificateThumbprint = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                DriveId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                SiteUrl = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                Library = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                NewCertificateThumbprint = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SharePointSettings", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SharePointSettings");
    }
}
