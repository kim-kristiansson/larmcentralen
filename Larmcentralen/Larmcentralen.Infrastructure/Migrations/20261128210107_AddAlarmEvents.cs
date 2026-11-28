using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261128210107_AddAlarmEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AlarmEvents",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                AlarmId = table.Column<int>(type: "INTEGER", nullable: false),
                ReceivedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Severity = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                EquipmentTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                AlarmCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AlarmEvents", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AlarmEvents_ReceivedAt",
            table: "AlarmEvents",
            column: "ReceivedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AlarmEvents");
    }
}
