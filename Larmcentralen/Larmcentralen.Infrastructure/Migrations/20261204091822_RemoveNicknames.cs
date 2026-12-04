using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Larmcentralen.Infrastructure.Migrations;

/// <summary>Units and avdelningar only have their title. The everyday names ("Namn i vardagslag") are gone for good.</summary>
public partial class _20261204091822_RemoveNicknames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Not DropColumn: EF would copy both tables to new ones, with the foreign keys off and outside the transaction.
        migrationBuilder.Sql("ALTER TABLE Equipment DROP COLUMN DisplayName;");
        migrationBuilder.Sql("ALTER TABLE Areas DROP COLUMN DisplayName;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "DisplayName", table: "Equipment", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>(name: "DisplayName", table: "Areas", type: "TEXT", nullable: true);
    }
}
