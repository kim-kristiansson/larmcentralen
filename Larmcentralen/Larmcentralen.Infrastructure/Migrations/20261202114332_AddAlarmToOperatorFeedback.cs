using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261202114332_AddAlarmToOperatorFeedback : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "AlarmId",
            table: "SolutionVotes",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "AlarmId",
            table: "SolutionFeedback",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_SolutionVotes_AlarmId",
            table: "SolutionVotes",
            column: "AlarmId");

        migrationBuilder.CreateIndex(
            name: "IX_SolutionFeedback_AlarmId",
            table: "SolutionFeedback",
            column: "AlarmId");

        migrationBuilder.AddForeignKey(
            name: "FK_SolutionFeedback_Alarms_AlarmId",
            table: "SolutionFeedback",
            column: "AlarmId",
            principalTable: "Alarms",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);

        migrationBuilder.AddForeignKey(
            name: "FK_SolutionVotes_Alarms_AlarmId",
            table: "SolutionVotes",
            column: "AlarmId",
            principalTable: "Alarms",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);

        // Answers given before they were counted per larm: when the instruktion is on exactly one larm, they can only
        // have come from there. The rest stay null ("okänd enhet").
        foreach (var table in new[] { "SolutionVotes", "SolutionFeedback" })
        {
            migrationBuilder.Sql($"""
                UPDATE "{table}"
                SET "AlarmId" = (SELECT l."AlarmId" FROM "AlarmSolutions" l WHERE l."SolutionId" = "{table}"."SolutionId")
                WHERE "AlarmId" IS NULL
                  AND (SELECT COUNT(*) FROM "AlarmSolutions" l WHERE l."SolutionId" = "{table}"."SolutionId") = 1;
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_SolutionFeedback_Alarms_AlarmId",
            table: "SolutionFeedback");

        migrationBuilder.DropForeignKey(
            name: "FK_SolutionVotes_Alarms_AlarmId",
            table: "SolutionVotes");

        migrationBuilder.DropIndex(
            name: "IX_SolutionVotes_AlarmId",
            table: "SolutionVotes");

        migrationBuilder.DropIndex(
            name: "IX_SolutionFeedback_AlarmId",
            table: "SolutionFeedback");

        migrationBuilder.DropColumn(
            name: "AlarmId",
            table: "SolutionVotes");

        migrationBuilder.DropColumn(
            name: "AlarmId",
            table: "SolutionFeedback");
    }
}
