using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261130074433_AddFahrtenEigenverbrauch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Standorte_MandantId",
            schema: "core",
            table: "Standorte");

        migrationBuilder.DropIndex(
            name: "IX_Personen_MandantId",
            schema: "core",
            table: "Personen");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Standorte_MandantId_Id",
            schema: "core",
            table: "Standorte",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Personen_MandantId_Id",
            schema: "core",
            table: "Personen",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Belege_MandantId_Id",
            schema: "core",
            table: "Belege",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.CreateTable(
            name: "EigenverbrauchJahre",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                StandortId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Methode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                MethodeParameter = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                Preisbestandteile = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                PreisbestandteileBegruendung = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Umsatzsteuer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Steuerschluessel = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                UmsatzsteuerBegruendung = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                UebernommenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UebernommenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ErgebnisKwh = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: true),
                ErgebnisPreis = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: true),
                ErgebnisNetto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                ErgebnisUmsatzsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                ErgebnisBrutto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                Snapshot = table.Column<string>(type: "nvarchar(max)", nullable: true),
                AnhangDocumentId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EigenverbrauchJahre", x => x.Id);
                table.UniqueConstraint("AK_EigenverbrauchJahre_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_EigenverbrauchJahre_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EigenverbrauchJahre_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EigenverbrauchJahre_Standorte_MandantId_StandortId",
                    columns: x => new { x.MandantId, x.StandortId },
                    principalSchema: "core",
                    principalTable: "Standorte",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FahrtenJahresuebernahmen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UebernommenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UebernommenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                AnzahlFahrten = table.Column<int>(type: "int", nullable: false),
                KmGefahren = table.Column<decimal>(type: "decimal(9,1)", precision: 9, scale: 1, nullable: false),
                KmAngesetzt = table.Column<decimal>(type: "decimal(9,1)", precision: 9, scale: 1, nullable: false),
                Betrag = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                MitfahrerZuschlag = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                RatePerKm = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                MitfahrerSurchargePerKm = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                MaxKmPerJahr = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FahrtenJahresuebernahmen", x => x.Id);
                table.ForeignKey(
                    name: "FK_FahrtenJahresuebernahmen_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FahrtenJahresuebernahmen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Strecken",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Von = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Nach = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                KmEinfach = table.Column<decimal>(type: "decimal(7,1)", precision: 7, scale: 1, nullable: false),
                HinUndZurueck = table.Column<bool>(type: "bit", nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Strecken", x => x.Id);
                table.UniqueConstraint("AK_Strecken_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_Strecken_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "EigenverbrauchQuellen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EigenverbrauchJahrId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Menge = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Kwh = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: false),
                ZaehlerstandBeginn = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: true),
                ZaehlerstandEnde = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: true),
                Von = table.Column<DateOnly>(type: "date", nullable: true),
                Bis = table.Column<DateOnly>(type: "date", nullable: true),
                Gewaehlt = table.Column<bool>(type: "bit", nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EigenverbrauchQuellen", x => x.Id);
                table.ForeignKey(
                    name: "FK_EigenverbrauchQuellen_EigenverbrauchJahre_MandantId_EigenverbrauchJahrId",
                    columns: x => new { x.MandantId, x.EigenverbrauchJahrId },
                    principalSchema: "core",
                    principalTable: "EigenverbrauchJahre",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_EigenverbrauchQuellen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "EigenverbrauchRechnungszeilen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EigenverbrauchJahrId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Von = table.Column<DateOnly>(type: "date", nullable: false),
                Bis = table.Column<DateOnly>(type: "date", nullable: false),
                LieferantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Kwh = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: false),
                EnergiekostenNetto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BelegId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EigenverbrauchRechnungszeilen", x => x.Id);
                table.ForeignKey(
                    name: "FK_EigenverbrauchRechnungszeilen_Belege_MandantId_BelegId",
                    columns: x => new { x.MandantId, x.BelegId },
                    principalSchema: "core",
                    principalTable: "Belege",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EigenverbrauchRechnungszeilen_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EigenverbrauchRechnungszeilen_EigenverbrauchJahre_MandantId_EigenverbrauchJahrId",
                    columns: x => new { x.MandantId, x.EigenverbrauchJahrId },
                    principalSchema: "core",
                    principalTable: "EigenverbrauchJahre",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_EigenverbrauchRechnungszeilen_Geschaeftspartner_MandantId_LieferantId",
                    columns: x => new { x.MandantId, x.LieferantId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EigenverbrauchRechnungszeilen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Fahrten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Datum = table.Column<DateOnly>(type: "date", nullable: false),
                StreckeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Von = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Nach = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                KmEinfach = table.Column<decimal>(type: "decimal(7,1)", precision: 7, scale: 1, nullable: false),
                HinUndZurueck = table.Column<bool>(type: "bit", nullable: false),
                Zweck = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                FahrerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Mitfahrer = table.Column<int>(type: "int", nullable: false),
                MitfahrerNamen = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Fahrten", x => x.Id);
                table.ForeignKey(
                    name: "FK_Fahrten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Fahrten_Personen_MandantId_FahrerId",
                    columns: x => new { x.MandantId, x.FahrerId },
                    principalSchema: "core",
                    principalTable: "Personen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Fahrten_Strecken_MandantId_StreckeId",
                    columns: x => new { x.MandantId, x.StreckeId },
                    principalSchema: "core",
                    principalTable: "Strecken",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchJahre_MandantId_BuchungId",
            schema: "core",
            table: "EigenverbrauchJahre",
            columns: new[] { "MandantId", "BuchungId" },
            unique: true,
            filter: "[BuchungId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchJahre_MandantId_Jahr_StandortId",
            schema: "core",
            table: "EigenverbrauchJahre",
            columns: new[] { "MandantId", "Jahr", "StandortId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchJahre_MandantId_StandortId",
            schema: "core",
            table: "EigenverbrauchJahre",
            columns: new[] { "MandantId", "StandortId" });

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchQuellen_MandantId_EigenverbrauchJahrId",
            schema: "core",
            table: "EigenverbrauchQuellen",
            columns: new[] { "MandantId", "EigenverbrauchJahrId" });

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchRechnungszeilen_MandantId_BelegId",
            schema: "core",
            table: "EigenverbrauchRechnungszeilen",
            columns: new[] { "MandantId", "BelegId" });

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchRechnungszeilen_MandantId_BuchungId",
            schema: "core",
            table: "EigenverbrauchRechnungszeilen",
            columns: new[] { "MandantId", "BuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchRechnungszeilen_MandantId_EigenverbrauchJahrId",
            schema: "core",
            table: "EigenverbrauchRechnungszeilen",
            columns: new[] { "MandantId", "EigenverbrauchJahrId" });

        migrationBuilder.CreateIndex(
            name: "IX_EigenverbrauchRechnungszeilen_MandantId_LieferantId",
            schema: "core",
            table: "EigenverbrauchRechnungszeilen",
            columns: new[] { "MandantId", "LieferantId" });

        migrationBuilder.CreateIndex(
            name: "IX_Fahrten_MandantId_Datum",
            schema: "core",
            table: "Fahrten",
            columns: new[] { "MandantId", "Datum" });

        migrationBuilder.CreateIndex(
            name: "IX_Fahrten_MandantId_FahrerId",
            schema: "core",
            table: "Fahrten",
            columns: new[] { "MandantId", "FahrerId" });

        migrationBuilder.CreateIndex(
            name: "IX_Fahrten_MandantId_StreckeId",
            schema: "core",
            table: "Fahrten",
            columns: new[] { "MandantId", "StreckeId" });

        migrationBuilder.CreateIndex(
            name: "IX_FahrtenJahresuebernahmen_MandantId_BuchungId",
            schema: "core",
            table: "FahrtenJahresuebernahmen",
            columns: new[] { "MandantId", "BuchungId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FahrtenJahresuebernahmen_MandantId_Jahr",
            schema: "core",
            table: "FahrtenJahresuebernahmen",
            columns: new[] { "MandantId", "Jahr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Strecken_MandantId_Name",
            schema: "core",
            table: "Strecken",
            columns: new[] { "MandantId", "Name" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EigenverbrauchQuellen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "EigenverbrauchRechnungszeilen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Fahrten",
            schema: "core");

        migrationBuilder.DropTable(
            name: "FahrtenJahresuebernahmen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "EigenverbrauchJahre",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Strecken",
            schema: "core");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Standorte_MandantId_Id",
            schema: "core",
            table: "Standorte");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Personen_MandantId_Id",
            schema: "core",
            table: "Personen");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Belege_MandantId_Id",
            schema: "core",
            table: "Belege");

        migrationBuilder.CreateIndex(
            name: "IX_Standorte_MandantId",
            schema: "core",
            table: "Standorte",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Personen_MandantId",
            schema: "core",
            table: "Personen",
            column: "MandantId");
    }
}
