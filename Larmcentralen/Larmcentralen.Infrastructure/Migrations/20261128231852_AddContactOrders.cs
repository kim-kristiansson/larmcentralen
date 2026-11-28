using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261128231852_AddContactOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ContactOrderEntries",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ContactId = table.Column<int>(type: "INTEGER", nullable: false),
                AreaId = table.Column<int>(type: "INTEGER", nullable: true),
                EquipmentId = table.Column<int>(type: "INTEGER", nullable: true),
                AlarmId = table.Column<int>(type: "INTEGER", nullable: true),
                Position = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContactOrderEntries", x => x.Id);
                table.CheckConstraint("CK_ContactOrderEntries_OneScope", "(\"AreaId\" IS NOT NULL) + (\"EquipmentId\" IS NOT NULL) + (\"AlarmId\" IS NOT NULL) = 1");
                table.ForeignKey(
                    name: "FK_ContactOrderEntries_Alarms_AlarmId",
                    column: x => x.AlarmId,
                    principalTable: "Alarms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ContactOrderEntries_Areas_AreaId",
                    column: x => x.AreaId,
                    principalTable: "Areas",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ContactOrderEntries_Contacts_ContactId",
                    column: x => x.ContactId,
                    principalTable: "Contacts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_ContactOrderEntries_Equipment_EquipmentId",
                    column: x => x.EquipmentId,
                    principalTable: "Equipment",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ContactOrderEntries_AlarmId_ContactId",
            table: "ContactOrderEntries",
            columns: new[] { "AlarmId", "ContactId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ContactOrderEntries_AreaId_ContactId",
            table: "ContactOrderEntries",
            columns: new[] { "AreaId", "ContactId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ContactOrderEntries_ContactId",
            table: "ContactOrderEntries",
            column: "ContactId");

        migrationBuilder.CreateIndex(
            name: "IX_ContactOrderEntries_EquipmentId_ContactId",
            table: "ContactOrderEntries",
            columns: new[] { "EquipmentId", "ContactId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ContactOrderEntries");
    }
}
