using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <summary>
/// Adds what the rule set needs of the master data: the Versteuerungsart of a Steuerprofil and, per
/// Kategorie, its line of the Einnahmen-Ausgaben-Rechnung per year, the flag „regelmäßig wiederkehrend“
/// and the general kind of cost it stands for when it is not entered. Only adds columns; existing rows
/// get what the family does today: Istbesteuerung, no line yet, no shift around the turn of the year.
/// The running version ignores the new columns, so it keeps working until the new one is deployed.
/// </summary>
public partial class _20261129195947_AddStammdatenRegelwerk : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Versteuerungsart",
            schema: "core",
            table: "Steuerprofile",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Istbesteuerung");

        migrationBuilder.AddColumn<string>(
            name: "Auswertungszeilen",
            schema: "core",
            table: "Kategorien",
            type: "nvarchar(max)",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "NichtAnsetzbareKostenart",
            schema: "core",
            table: "Kategorien",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "RegelmaessigWiederkehrend",
            schema: "core",
            table: "Kategorien",
            type: "bit",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Versteuerungsart",
            schema: "core",
            table: "Steuerprofile");

        migrationBuilder.DropColumn(
            name: "Auswertungszeilen",
            schema: "core",
            table: "Kategorien");

        migrationBuilder.DropColumn(
            name: "NichtAnsetzbareKostenart",
            schema: "core",
            table: "Kategorien");

        migrationBuilder.DropColumn(
            name: "RegelmaessigWiederkehrend",
            schema: "core",
            table: "Kategorien");
    }
}
