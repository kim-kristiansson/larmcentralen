using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261202111344_AddOperatorFeedback : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "ContentChangedAt",
            table: "Solutions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "SolutionFeedback",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SolutionId = table.Column<int>(type: "INTEGER", nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                Text = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ReadAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                SolutionVersion = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SolutionFeedback", x => x.Id);
                table.ForeignKey(
                    name: "FK_SolutionFeedback_Solutions_SolutionId",
                    column: x => x.SolutionId,
                    principalTable: "Solutions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "SolutionSuggestions",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Kind = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                AlarmId = table.Column<int>(type: "INTEGER", nullable: false),
                SolutionId = table.Column<int>(type: "INTEGER", nullable: true),
                Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                Content = table.Column<string>(type: "TEXT", maxLength: 50000, nullable: true),
                Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                AuthorName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Status = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                RejectReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ReviewedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                ResultingSolutionId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SolutionSuggestions", x => x.Id);
                table.ForeignKey(
                    name: "FK_SolutionSuggestions_Alarms_AlarmId",
                    column: x => x.AlarmId,
                    principalTable: "Alarms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_SolutionSuggestions_Solutions_SolutionId",
                    column: x => x.SolutionId,
                    principalTable: "Solutions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "SolutionVotes",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                SolutionId = table.Column<int>(type: "INTEGER", nullable: false),
                Helped = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                SolutionVersion = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SolutionVotes", x => x.Id);
                table.ForeignKey(
                    name: "FK_SolutionVotes_Solutions_SolutionId",
                    column: x => x.SolutionId,
                    principalTable: "Solutions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SolutionFeedback_SolutionId_CreatedAt",
            table: "SolutionFeedback",
            columns: new[] { "SolutionId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_SolutionSuggestions_AlarmId",
            table: "SolutionSuggestions",
            column: "AlarmId");

        migrationBuilder.CreateIndex(
            name: "IX_SolutionSuggestions_SolutionId",
            table: "SolutionSuggestions",
            column: "SolutionId");

        migrationBuilder.CreateIndex(
            name: "IX_SolutionSuggestions_Status_CreatedAt",
            table: "SolutionSuggestions",
            columns: new[] { "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_SolutionVotes_SolutionId_SolutionVersion",
            table: "SolutionVotes",
            columns: new[] { "SolutionId", "SolutionVersion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SolutionFeedback");

        migrationBuilder.DropTable(
            name: "SolutionSuggestions");

        migrationBuilder.DropTable(
            name: "SolutionVotes");

        migrationBuilder.DropColumn(
            name: "ContentChangedAt",
            table: "Solutions");
    }
}
