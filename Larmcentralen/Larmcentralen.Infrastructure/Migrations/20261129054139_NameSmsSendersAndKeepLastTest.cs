using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261129054139_NameSmsSendersAndKeepLastTest : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Senders",
            table: "SmsSettings",
            type: "TEXT",
            nullable: true);

        // The sender numbers so far get the default name; they can be renamed under SMS-larm.
        migrationBuilder.Sql(
            """
            UPDATE "SmsSettings" SET "Senders" = (
                SELECT json_group_array(json_object('Name', 'Larmsystemet', 'Number', value))
                FROM json_each(COALESCE("SmsSettings"."SenderNumbers", '[]')));
            """);

        migrationBuilder.DropColumn(
            name: "SenderNumbers",
            table: "SmsSettings");

        migrationBuilder.AddColumn<DateTime>(
            name: "LastTestAt",
            table: "SmsSettings",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "LastTestOk",
            table: "SmsSettings",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "LastTestMessages",
            table: "SmsSettings",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<DateTime>(
            name: "LoginChangedAt",
            table: "SmsSettings",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SenderNumbers",
            table: "SmsSettings",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.Sql(
            """
            UPDATE "SmsSettings" SET "SenderNumbers" = (
                SELECT json_group_array(json_extract(value, '$.Number'))
                FROM json_each(COALESCE("SmsSettings"."Senders", '[]')));
            """);

        migrationBuilder.DropColumn(
            name: "Senders",
            table: "SmsSettings");

        migrationBuilder.DropColumn(
            name: "LastTestAt",
            table: "SmsSettings");

        migrationBuilder.DropColumn(
            name: "LastTestOk",
            table: "SmsSettings");

        migrationBuilder.DropColumn(
            name: "LastTestMessages",
            table: "SmsSettings");

        migrationBuilder.DropColumn(
            name: "LoginChangedAt",
            table: "SmsSettings");
    }
}
