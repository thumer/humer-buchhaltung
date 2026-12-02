using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202072729_AddBankimport : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Bankkonten_MandantId",
            schema: "core",
            table: "Bankkonten");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Bankkonten_MandantId_Id",
            schema: "core",
            table: "Bankkonten",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.CreateTable(
            name: "Bankimporte",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BankkontoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                DateiPruefsumme = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                Von = table.Column<DateOnly>(type: "date", nullable: false),
                Bis = table.Column<DateOnly>(type: "date", nullable: false),
                Zeilen = table.Column<int>(type: "int", nullable: false),
                Neu = table.Column<int>(type: "int", nullable: false),
                SchonVorhanden = table.Column<int>(type: "int", nullable: false),
                Fraglich = table.Column<int>(type: "int", nullable: false),
                FraglichUebernommen = table.Column<int>(type: "int", nullable: false),
                ImportiertVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ImportiertAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bankimporte", x => x.Id);
                table.UniqueConstraint("AK_Bankimporte_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_Bankimporte_Bankkonten_MandantId_BankkontoId",
                    columns: x => new { x.MandantId, x.BankkontoId },
                    principalSchema: "core",
                    principalTable: "Bankkonten",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankimporte_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Bankregeln",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Merkmal = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Wert = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Ergebnis = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                GeschaeftspartnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                KategorieId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Grund = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                GelerntVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GelerntAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bankregeln", x => x.Id);
                table.ForeignKey(
                    name: "FK_Bankregeln_Geschaeftspartner_MandantId_GeschaeftspartnerId",
                    columns: x => new { x.MandantId, x.GeschaeftspartnerId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankregeln_Kategorien_MandantId_KategorieId",
                    columns: x => new { x.MandantId, x.KategorieId },
                    principalSchema: "core",
                    principalTable: "Kategorien",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankregeln_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Bankbewegungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BankkontoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BankimportId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Buchungsdatum = table.Column<DateOnly>(type: "date", nullable: false),
                Valuta = table.Column<DateOnly>(type: "date", nullable: true),
                Betrag = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Waehrung = table.Column<string>(type: "nchar(3)", fixedLength: true, maxLength: 3, nullable: false),
                Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                BankZeitstempel = table.Column<string>(type: "nvarchar(23)", maxLength: 23, nullable: true),
                Vorspann = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Gegenpartei = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                GegenIban = table.Column<string>(type: "nvarchar(34)", maxLength: 34, nullable: true),
                GegenBic = table.Column<string>(type: "nvarchar(11)", maxLength: 11, nullable: true),
                Zahlungsreferenz = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Verwendungszweck = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Auftraggeberreferenz = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Mandat = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreditorId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Fingerabdruck = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                Stand = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Grund = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Notiz = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                VorschlagBuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                RueckbuchungZuId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                GeklaertVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                GeklaertAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bankbewegungen", x => x.Id);
                table.UniqueConstraint("AK_Bankbewegungen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_Bankbewegungen_Bankbewegungen_MandantId_RueckbuchungZuId",
                    columns: x => new { x.MandantId, x.RueckbuchungZuId },
                    principalSchema: "core",
                    principalTable: "Bankbewegungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankbewegungen_Bankimporte_MandantId_BankimportId",
                    columns: x => new { x.MandantId, x.BankimportId },
                    principalSchema: "core",
                    principalTable: "Bankimporte",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankbewegungen_Bankkonten_MandantId_BankkontoId",
                    columns: x => new { x.MandantId, x.BankkontoId },
                    principalSchema: "core",
                    principalTable: "Bankkonten",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankbewegungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Bankzuordnungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BankbewegungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RechnungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Betrag = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                ZahlungGesetzt = table.Column<bool>(type: "bit", nullable: false),
                VorherZahlungsdatum = table.Column<DateOnly>(type: "date", nullable: true),
                VorherZahlungsweg = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                ZugeordnetVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ZugeordnetAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bankzuordnungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_Bankzuordnungen_Bankbewegungen_MandantId_BankbewegungId",
                    columns: x => new { x.MandantId, x.BankbewegungId },
                    principalSchema: "core",
                    principalTable: "Bankbewegungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Bankzuordnungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Bankbewegungen_MandantId_BankimportId",
            schema: "core",
            table: "Bankbewegungen",
            columns: new[] { "MandantId", "BankimportId" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankbewegungen_MandantId_BankkontoId_Buchungsdatum",
            schema: "core",
            table: "Bankbewegungen",
            columns: new[] { "MandantId", "BankkontoId", "Buchungsdatum" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankbewegungen_MandantId_BankkontoId_Fingerabdruck",
            schema: "core",
            table: "Bankbewegungen",
            columns: new[] { "MandantId", "BankkontoId", "Fingerabdruck" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Bankbewegungen_MandantId_RueckbuchungZuId",
            schema: "core",
            table: "Bankbewegungen",
            columns: new[] { "MandantId", "RueckbuchungZuId" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankimporte_MandantId_BankkontoId_DateiPruefsumme",
            schema: "core",
            table: "Bankimporte",
            columns: new[] { "MandantId", "BankkontoId", "DateiPruefsumme" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankregeln_MandantId_GeschaeftspartnerId",
            schema: "core",
            table: "Bankregeln",
            columns: new[] { "MandantId", "GeschaeftspartnerId" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankregeln_MandantId_KategorieId",
            schema: "core",
            table: "Bankregeln",
            columns: new[] { "MandantId", "KategorieId" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankregeln_MandantId_Merkmal_Wert",
            schema: "core",
            table: "Bankregeln",
            columns: new[] { "MandantId", "Merkmal", "Wert" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Bankzuordnungen_MandantId_BankbewegungId",
            schema: "core",
            table: "Bankzuordnungen",
            columns: new[] { "MandantId", "BankbewegungId" });

        migrationBuilder.CreateIndex(
            name: "IX_Bankzuordnungen_MandantId_BuchungId",
            schema: "core",
            table: "Bankzuordnungen",
            columns: new[] { "MandantId", "BuchungId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Bankregeln",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Bankzuordnungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Bankbewegungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Bankimporte",
            schema: "core");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Bankkonten_MandantId_Id",
            schema: "core",
            table: "Bankkonten");

        migrationBuilder.CreateIndex(
            name: "IX_Bankkonten_MandantId",
            schema: "core",
            table: "Bankkonten",
            column: "MandantId");
    }
}
