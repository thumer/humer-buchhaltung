using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261221180938_AddRechnungAuftragsangabenDrucken : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Expand only: the database default true keeps every invoice printing its order details as before, and lets the
        // version still running (which does not know the column) insert invoices. The model sets no default, so that the
        // application always sends its own value, false included.
        migrationBuilder.AddColumn<bool>(
            name: "AuftragsangabenDrucken",
            schema: "core",
            table: "Rechnungen",
            type: "bit",
            nullable: false,
            defaultValue: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AuftragsangabenDrucken",
            schema: "core",
            table: "Rechnungen");
    }
}
