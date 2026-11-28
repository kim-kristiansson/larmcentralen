using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261128072023_AddEquipmentTypes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EquipmentTypes",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false, collation: "NOCASE"),
                PluralName = table.Column<string>(type: "TEXT", maxLength: 60, nullable: true),
                Prefix = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true, collation: "NOCASE"),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EquipmentTypes", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EquipmentTypes_Name",
            table: "EquipmentTypes",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EquipmentTypes_Prefix",
            table: "EquipmentTypes",
            column: "Prefix",
            unique: true);

        // The plant's usual types with their letter rules, the built-in Övrigt, and every other type name units already
        // have (no rule). Then units with no type get Övrigt, and every unit's type is written as the list has it.
        // Units in the bin are included, so they come back with a type that exists.
        migrationBuilder.Sql("""
            INSERT INTO "EquipmentTypes" ("Name", "PluralName", "Prefix", "CreatedAt") VALUES
                ('Härdugn', 'härdugnar', 'T', strftime('%Y-%m-%d %H:%M:%S', 'now')),
                ('Anlöpningsugn', 'anlöpningsugnar', 'A', strftime('%Y-%m-%d %H:%M:%S', 'now')),
                ('Tvätt', 'tvättar', 'W', strftime('%Y-%m-%d %H:%M:%S', 'now')),
                ('Övrigt', NULL, NULL, strftime('%Y-%m-%d %H:%M:%S', 'now'));

            INSERT INTO "EquipmentTypes" ("Name", "CreatedAt")
            SELECT MIN(TRIM("EquipmentType")), strftime('%Y-%m-%d %H:%M:%S', 'now')
            FROM "Equipment"
            WHERE TRIM(COALESCE("EquipmentType", '')) <> ''
              AND TRIM("EquipmentType") COLLATE NOCASE NOT IN (SELECT "Name" FROM "EquipmentTypes")
            GROUP BY TRIM("EquipmentType") COLLATE NOCASE;

            UPDATE "Equipment" SET "EquipmentType" = 'Övrigt' WHERE TRIM(COALESCE("EquipmentType", '')) = '';

            UPDATE "Equipment" SET "EquipmentType" =
                (SELECT t."Name" FROM "EquipmentTypes" t WHERE t."Name" = TRIM("Equipment"."EquipmentType") COLLATE NOCASE)
            WHERE EXISTS (SELECT 1 FROM "EquipmentTypes" t WHERE t."Name" = TRIM("Equipment"."EquipmentType") COLLATE NOCASE);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EquipmentTypes");
    }
}
