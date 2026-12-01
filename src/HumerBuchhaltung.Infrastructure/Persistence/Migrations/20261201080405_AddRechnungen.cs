using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201080405_AddRechnungen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AddressAddition",
            schema: "core",
            table: "Geschaeftspartner",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Rechnungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Art = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Nummer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                NummerJahr = table.Column<int>(type: "int", nullable: true),
                NummerLaufend = table.Column<int>(type: "int", nullable: true),
                Rechnungsdatum = table.Column<DateOnly>(type: "date", nullable: true),
                LeistungVon = table.Column<DateOnly>(type: "date", nullable: true),
                LeistungBis = table.Column<DateOnly>(type: "date", nullable: true),
                GeschaeftspartnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Betreff = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                EmpfaengerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EmpfaengerZusatz = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EmpfaengerStrasse = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EmpfaengerPlz = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                EmpfaengerOrt = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                EmpfaengerLand = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true),
                EmpfaengerUid = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                Umsatzsteuer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Befreiungshinweis = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                SummeNetto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                SummeUmsatzsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                SummeBrutto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                FaelligAm = table.Column<DateOnly>(type: "date", nullable: true),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BelegId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                StornoVonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                KorrekturVonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Uebernommen = table.Column<bool>(type: "bit", nullable: false),
                BezahltAm = table.Column<DateOnly>(type: "date", nullable: true),
                Zahlungsweg = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                LetzteErinnerungAm = table.Column<DateOnly>(type: "date", nullable: true),
                AusgestelltAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                AusgestelltVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Rechnungen", x => x.Id);
                table.UniqueConstraint("AK_Rechnungen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_Rechnungen_Belege_MandantId_BelegId",
                    columns: x => new { x.MandantId, x.BelegId },
                    principalSchema: "core",
                    principalTable: "Belege",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungen_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungen_Geschaeftspartner_MandantId_GeschaeftspartnerId",
                    columns: x => new { x.MandantId, x.GeschaeftspartnerId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungen_Rechnungen_MandantId_KorrekturVonId",
                    columns: x => new { x.MandantId, x.KorrekturVonId },
                    principalSchema: "core",
                    principalTable: "Rechnungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungen_Rechnungen_MandantId_StornoVonId",
                    columns: x => new { x.MandantId, x.StornoVonId },
                    principalSchema: "core",
                    principalTable: "Rechnungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Rechnungseinstellungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Nummernmuster = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Mindeststellen = table.Column<int>(type: "int", nullable: false),
                ZahlungszielTage = table.Column<int>(type: "int", nullable: false),
                KategorieId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BankkontoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Schlusstext = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Rechnungseinstellungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_Rechnungseinstellungen_Bankkonten_BankkontoId",
                    column: x => x.BankkontoId,
                    principalSchema: "core",
                    principalTable: "Bankkonten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungseinstellungen_Kategorien_KategorieId",
                    column: x => x.KategorieId,
                    principalSchema: "core",
                    principalTable: "Kategorien",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Rechnungseinstellungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Vermittlungsfaelle",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Bezeichnung = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Endkunde = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                EndkundeOrt = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                AuftraggeberId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Auftragsnummer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Auftragsdatum = table.Column<DateOnly>(type: "date", nullable: true),
                Auftragssumme = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                ProvisionssatzProzent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                ProvisionBetrag = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                Stand = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Notiz = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                RechnungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                GutschriftBuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Vermittlungsfaelle", x => x.Id);
                table.UniqueConstraint("AK_Vermittlungsfaelle_MandantId_Id", x => new { x.MandantId, x.Id });
                table.CheckConstraint("CK_Vermittlungsfaelle_EineAbrechnung", "[RechnungId] IS NULL OR [GutschriftBuchungId] IS NULL");
                table.ForeignKey(
                    name: "FK_Vermittlungsfaelle_Buchungen_MandantId_GutschriftBuchungId",
                    columns: x => new { x.MandantId, x.GutschriftBuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vermittlungsfaelle_Geschaeftspartner_MandantId_AuftraggeberId",
                    columns: x => new { x.MandantId, x.AuftraggeberId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vermittlungsfaelle_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vermittlungsfaelle_Rechnungen_MandantId_RechnungId",
                    columns: x => new { x.MandantId, x.RechnungId },
                    principalSchema: "core",
                    principalTable: "Rechnungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RechnungPositionen",
            schema: "core",
            columns: table => new
            {
                RechnungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Nr = table.Column<int>(type: "int", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Bezeichnung = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Menge = table.Column<decimal>(type: "decimal(12,3)", precision: 12, scale: 3, nullable: false),
                Einheit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                Einzelpreis = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Steuerschluessel = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                KategorieId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                VermittlungsfallId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Auftragsnummer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Auftragssumme = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                ProvisionssatzProzent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                Netto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                SteuersatzProzent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                Umsatzsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                Brutto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RechnungPositionen", x => new { x.RechnungId, x.Nr });
                table.ForeignKey(
                    name: "FK_RechnungPositionen_Kategorien_MandantId_KategorieId",
                    columns: x => new { x.MandantId, x.KategorieId },
                    principalSchema: "core",
                    principalTable: "Kategorien",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RechnungPositionen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RechnungPositionen_Rechnungen_MandantId_RechnungId",
                    columns: x => new { x.MandantId, x.RechnungId },
                    principalSchema: "core",
                    principalTable: "Rechnungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_RechnungPositionen_Vermittlungsfaelle_MandantId_VermittlungsfallId",
                    columns: x => new { x.MandantId, x.VermittlungsfallId },
                    principalSchema: "core",
                    principalTable: "Vermittlungsfaelle",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_BelegId",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "BelegId" });

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_BuchungId",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "BuchungId" },
            unique: true,
            filter: "[BuchungId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_GeschaeftspartnerId",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "GeschaeftspartnerId" });

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_KorrekturVonId",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "KorrekturVonId" });

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_Nummer",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "Nummer" },
            unique: true,
            filter: "[Nummer] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_NummerJahr_NummerLaufend",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "NummerJahr", "NummerLaufend" },
            unique: true,
            filter: "[NummerLaufend] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_Status",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungen_MandantId_StornoVonId",
            schema: "core",
            table: "Rechnungen",
            columns: new[] { "MandantId", "StornoVonId" },
            unique: true,
            filter: "[StornoVonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_RechnungPositionen_MandantId_KategorieId",
            schema: "core",
            table: "RechnungPositionen",
            columns: new[] { "MandantId", "KategorieId" });

        migrationBuilder.CreateIndex(
            name: "IX_RechnungPositionen_MandantId_RechnungId",
            schema: "core",
            table: "RechnungPositionen",
            columns: new[] { "MandantId", "RechnungId" });

        migrationBuilder.CreateIndex(
            name: "IX_RechnungPositionen_MandantId_VermittlungsfallId",
            schema: "core",
            table: "RechnungPositionen",
            columns: new[] { "MandantId", "VermittlungsfallId" });

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungseinstellungen_BankkontoId",
            schema: "core",
            table: "Rechnungseinstellungen",
            column: "BankkontoId");

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungseinstellungen_KategorieId",
            schema: "core",
            table: "Rechnungseinstellungen",
            column: "KategorieId");

        migrationBuilder.CreateIndex(
            name: "IX_Rechnungseinstellungen_MandantId",
            schema: "core",
            table: "Rechnungseinstellungen",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Vermittlungsfaelle_MandantId_AuftraggeberId",
            schema: "core",
            table: "Vermittlungsfaelle",
            columns: new[] { "MandantId", "AuftraggeberId" });

        migrationBuilder.CreateIndex(
            name: "IX_Vermittlungsfaelle_MandantId_GutschriftBuchungId",
            schema: "core",
            table: "Vermittlungsfaelle",
            columns: new[] { "MandantId", "GutschriftBuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_Vermittlungsfaelle_MandantId_RechnungId",
            schema: "core",
            table: "Vermittlungsfaelle",
            columns: new[] { "MandantId", "RechnungId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RechnungPositionen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Rechnungseinstellungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Vermittlungsfaelle",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Rechnungen",
            schema: "core");

        migrationBuilder.DropColumn(
            name: "AddressAddition",
            schema: "core",
            table: "Geschaeftspartner");
    }
}
