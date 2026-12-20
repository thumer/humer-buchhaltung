using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261220194545_AddUeblicherPrivatanteil : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "UeblicherPrivatanteilProzent",
            schema: "core",
            table: "Kategorien",
            type: "decimal(5,2)",
            precision: 5,
            scale: 2,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "UeblicherPrivatanteilProzent",
            schema: "core",
            table: "Kategorien");
    }
}
