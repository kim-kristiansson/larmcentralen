using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261129051817_AddIncomingSmsLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IncomingSms",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ReceivedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                From = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                Message = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                Result = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                ResultText = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                EquipmentTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                AlarmCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                AlarmTitle = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                AlarmId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IncomingSms", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IncomingSms_ReceivedAt",
            table: "IncomingSms",
            column: "ReceivedAt");

        migrationBuilder.CreateIndex(
            name: "IX_IncomingSms_Result_ReceivedAt",
            table: "IncomingSms",
            columns: new[] { "Result", "ReceivedAt" });

        // The SMS kept so far as unrecognised move into the log as they are.
        migrationBuilder.Sql(
            """
            INSERT INTO "IncomingSms" ("ReceivedAt", "From", "Message", "Result", "ResultText")
            SELECT "ReceivedAt", "From", "Message", 'Unrecognised',
                   'Texten känns inte igen som ett larm. SMS:et sparas ord för ord under Inkomna SMS, Okänt format.'
            FROM "UnrecognisedSms";
            """);

        migrationBuilder.DropTable(
            name: "UnrecognisedSms");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UnrecognisedSms",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                From = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                Message = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                ReceivedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UnrecognisedSms", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_UnrecognisedSms_ReceivedAt",
            table: "UnrecognisedSms",
            column: "ReceivedAt");

        migrationBuilder.Sql(
            """
            INSERT INTO "UnrecognisedSms" ("ReceivedAt", "From", "Message")
            SELECT "ReceivedAt", "From", "Message" FROM "IncomingSms" WHERE "Result" = 'Unrecognised';
            """);

        migrationBuilder.DropTable(
            name: "IncomingSms");
    }
}
