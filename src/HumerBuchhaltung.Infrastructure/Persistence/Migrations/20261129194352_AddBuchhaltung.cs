using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129194352_AddBuchhaltung : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_TechnischeAnlagen_MandantId",
            schema: "core",
            table: "TechnischeAnlagen");

        migrationBuilder.DropIndex(
            name: "IX_Kategorien_MandantId",
            schema: "core",
            table: "Kategorien");

        migrationBuilder.DropIndex(
            name: "IX_Geschaeftspartner_MandantId",
            schema: "core",
            table: "Geschaeftspartner");

        migrationBuilder.AddColumn<string>(
            name: "Hinweis",
            schema: "core",
            table: "Kategorien",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "NichtAnsetzbar",
            schema: "core",
            table: "Kategorien",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "DefaultSteuerschluessel",
            schema: "core",
            table: "Geschaeftspartner",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "AK_TechnischeAnlagen_MandantId_Id",
            schema: "core",
            table: "TechnischeAnlagen",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Kategorien_MandantId_Id",
            schema: "core",
            table: "Kategorien",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Geschaeftspartner_MandantId_Id",
            schema: "core",
            table: "Geschaeftspartner",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.CreateTable(
            name: "UvaMeldungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                ZeitraumArt = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Periode = table.Column<int>(type: "int", nullable: false),
                GemeldetAm = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Kennzahlen = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Ergebnis = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Regelwerk = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                BerichtigtMeldungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UvaMeldungen", x => x.Id);
                table.UniqueConstraint("AK_UvaMeldungen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_UvaMeldungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UvaMeldungen_UvaMeldungen_MandantId_BerichtigtMeldungId",
                    columns: x => new { x.MandantId, x.BerichtigtMeldungId },
                    principalSchema: "core",
                    principalTable: "UvaMeldungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Vorlagen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Bezeichnung = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Art = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                GeschaeftspartnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                KategorieId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Steuerschluessel = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                Rhythmus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                ErwartetBrutto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Zahlungsweg = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                TechnischeAnlageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                PrivatanteilProzent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                ErwartetAb = table.Column<DateOnly>(type: "date", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Vorlagen", x => x.Id);
                table.ForeignKey(
                    name: "FK_Vorlagen_Geschaeftspartner_MandantId_GeschaeftspartnerId",
                    columns: x => new { x.MandantId, x.GeschaeftspartnerId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vorlagen_Kategorien_MandantId_KategorieId",
                    columns: x => new { x.MandantId, x.KategorieId },
                    principalSchema: "core",
                    principalTable: "Kategorien",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vorlagen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vorlagen_TechnischeAnlagen_MandantId_TechnischeAnlageId",
                    columns: x => new { x.MandantId, x.TechnischeAnlageId },
                    principalSchema: "core",
                    principalTable: "TechnischeAnlagen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Buchungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Art = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                GeschaeftspartnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Belegnummer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Belegdatum = table.Column<DateOnly>(type: "date", nullable: false),
                Leistungsdatum = table.Column<DateOnly>(type: "date", nullable: true),
                Zahlungsdatum = table.Column<DateOnly>(type: "date", nullable: true),
                Zahlungsweg = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                TechnischeAnlageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Begruendung = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Herkunft = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Urheber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                StornoVonId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                MeldungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ConfirmedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ConfirmedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Buchungen", x => x.Id);
                table.UniqueConstraint("AK_Buchungen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_Buchungen_Buchungen_MandantId_StornoVonId",
                    columns: x => new { x.MandantId, x.StornoVonId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Buchungen_Geschaeftspartner_MandantId_GeschaeftspartnerId",
                    columns: x => new { x.MandantId, x.GeschaeftspartnerId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Buchungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Buchungen_TechnischeAnlagen_MandantId_TechnischeAnlageId",
                    columns: x => new { x.MandantId, x.TechnischeAnlageId },
                    principalSchema: "core",
                    principalTable: "TechnischeAnlagen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Buchungen_UvaMeldungen_MandantId_MeldungId",
                    columns: x => new { x.MandantId, x.MeldungId },
                    principalSchema: "core",
                    principalTable: "UvaMeldungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Belege",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DocumentId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                MediaType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Size = table.Column<long>(type: "bigint", nullable: false),
                Sha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Herkunft = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Urheber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                EingegangenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                VerworfenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Belege", x => x.Id);
                table.ForeignKey(
                    name: "FK_Belege_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Belege_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "BuchungPositionen",
            schema: "core",
            columns: table => new
            {
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Nr = table.Column<int>(type: "int", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Bezeichnung = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                KategorieId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Steuerschluessel = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                Netto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Umsatzsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Brutto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                PrivatanteilProzent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BuchungPositionen", x => new { x.BuchungId, x.Nr });
                table.ForeignKey(
                    name: "FK_BuchungPositionen_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_BuchungPositionen_Kategorien_MandantId_KategorieId",
                    columns: x => new { x.MandantId, x.KategorieId },
                    principalSchema: "core",
                    principalTable: "Kategorien",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BuchungPositionen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Wirtschaftsgueter",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Bezeichnung = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                TechnischeAnlageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                LieferantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Anschaffungsdatum = table.Column<DateOnly>(type: "date", nullable: true),
                Inbetriebnahme = table.Column<DateOnly>(type: "date", nullable: false),
                Anschaffungskosten = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                NutzungsdauerJahre = table.Column<int>(type: "int", nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                UebernahmeStichtag = table.Column<DateOnly>(type: "date", nullable: true),
                UebernahmeBuchwert = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                UebernahmeAfaBisher = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                AbgangDatum = table.Column<DateOnly>(type: "date", nullable: true),
                AbgangArt = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                AbgangErloes = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                AbgangBuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Wirtschaftsgueter", x => x.Id);
                table.ForeignKey(
                    name: "FK_Wirtschaftsgueter_Buchungen_MandantId_AbgangBuchungId",
                    columns: x => new { x.MandantId, x.AbgangBuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Wirtschaftsgueter_Buchungen_MandantId_BuchungId",
                    columns: x => new { x.MandantId, x.BuchungId },
                    principalSchema: "core",
                    principalTable: "Buchungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Wirtschaftsgueter_Geschaeftspartner_MandantId_LieferantId",
                    columns: x => new { x.MandantId, x.LieferantId },
                    principalSchema: "core",
                    principalTable: "Geschaeftspartner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Wirtschaftsgueter_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Wirtschaftsgueter_TechnischeAnlagen_MandantId_TechnischeAnlageId",
                    columns: x => new { x.MandantId, x.TechnischeAnlageId },
                    principalSchema: "core",
                    principalTable: "TechnischeAnlagen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Belege_DocumentId",
            schema: "core",
            table: "Belege",
            column: "DocumentId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Belege_MandantId_BuchungId",
            schema: "core",
            table: "Belege",
            columns: new[] { "MandantId", "BuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_Belege_MandantId_EingegangenAm",
            schema: "core",
            table: "Belege",
            columns: new[] { "MandantId", "EingegangenAm" });

        migrationBuilder.CreateIndex(
            name: "IX_Belege_MandantId_Sha256",
            schema: "core",
            table: "Belege",
            columns: new[] { "MandantId", "Sha256" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Buchungen_MandantId_Belegdatum",
            schema: "core",
            table: "Buchungen",
            columns: new[] { "MandantId", "Belegdatum" });

        migrationBuilder.CreateIndex(
            name: "IX_Buchungen_MandantId_GeschaeftspartnerId_Belegnummer",
            schema: "core",
            table: "Buchungen",
            columns: new[] { "MandantId", "GeschaeftspartnerId", "Belegnummer" });

        migrationBuilder.CreateIndex(
            name: "IX_Buchungen_MandantId_MeldungId",
            schema: "core",
            table: "Buchungen",
            columns: new[] { "MandantId", "MeldungId" });

        migrationBuilder.CreateIndex(
            name: "IX_Buchungen_MandantId_StornoVonId",
            schema: "core",
            table: "Buchungen",
            columns: new[] { "MandantId", "StornoVonId" },
            unique: true,
            filter: "[StornoVonId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Buchungen_MandantId_TechnischeAnlageId",
            schema: "core",
            table: "Buchungen",
            columns: new[] { "MandantId", "TechnischeAnlageId" });

        migrationBuilder.CreateIndex(
            name: "IX_Buchungen_MandantId_Zahlungsdatum",
            schema: "core",
            table: "Buchungen",
            columns: new[] { "MandantId", "Zahlungsdatum" });

        migrationBuilder.CreateIndex(
            name: "IX_BuchungPositionen_MandantId_BuchungId",
            schema: "core",
            table: "BuchungPositionen",
            columns: new[] { "MandantId", "BuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_BuchungPositionen_MandantId_KategorieId",
            schema: "core",
            table: "BuchungPositionen",
            columns: new[] { "MandantId", "KategorieId" });

        migrationBuilder.CreateIndex(
            name: "IX_UvaMeldungen_MandantId_BerichtigtMeldungId",
            schema: "core",
            table: "UvaMeldungen",
            columns: new[] { "MandantId", "BerichtigtMeldungId" },
            unique: true,
            filter: "[BerichtigtMeldungId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UvaMeldungen_MandantId_Jahr_ZeitraumArt_Periode",
            schema: "core",
            table: "UvaMeldungen",
            columns: new[] { "MandantId", "Jahr", "ZeitraumArt", "Periode" },
            unique: true,
            filter: "[BerichtigtMeldungId] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Vorlagen_MandantId_GeschaeftspartnerId",
            schema: "core",
            table: "Vorlagen",
            columns: new[] { "MandantId", "GeschaeftspartnerId" });

        migrationBuilder.CreateIndex(
            name: "IX_Vorlagen_MandantId_KategorieId",
            schema: "core",
            table: "Vorlagen",
            columns: new[] { "MandantId", "KategorieId" });

        migrationBuilder.CreateIndex(
            name: "IX_Vorlagen_MandantId_TechnischeAnlageId",
            schema: "core",
            table: "Vorlagen",
            columns: new[] { "MandantId", "TechnischeAnlageId" });

        migrationBuilder.CreateIndex(
            name: "IX_Wirtschaftsgueter_MandantId_AbgangBuchungId",
            schema: "core",
            table: "Wirtschaftsgueter",
            columns: new[] { "MandantId", "AbgangBuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_Wirtschaftsgueter_MandantId_BuchungId",
            schema: "core",
            table: "Wirtschaftsgueter",
            columns: new[] { "MandantId", "BuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_Wirtschaftsgueter_MandantId_LieferantId",
            schema: "core",
            table: "Wirtschaftsgueter",
            columns: new[] { "MandantId", "LieferantId" });

        migrationBuilder.CreateIndex(
            name: "IX_Wirtschaftsgueter_MandantId_TechnischeAnlageId",
            schema: "core",
            table: "Wirtschaftsgueter",
            columns: new[] { "MandantId", "TechnischeAnlageId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Belege",
            schema: "core");

        migrationBuilder.DropTable(
            name: "BuchungPositionen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Vorlagen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Wirtschaftsgueter",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Buchungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "UvaMeldungen",
            schema: "core");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_TechnischeAnlagen_MandantId_Id",
            schema: "core",
            table: "TechnischeAnlagen");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Kategorien_MandantId_Id",
            schema: "core",
            table: "Kategorien");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_Geschaeftspartner_MandantId_Id",
            schema: "core",
            table: "Geschaeftspartner");

        migrationBuilder.DropColumn(
            name: "Hinweis",
            schema: "core",
            table: "Kategorien");

        migrationBuilder.DropColumn(
            name: "NichtAnsetzbar",
            schema: "core",
            table: "Kategorien");

        migrationBuilder.DropColumn(
            name: "DefaultSteuerschluessel",
            schema: "core",
            table: "Geschaeftspartner");

        migrationBuilder.CreateIndex(
            name: "IX_TechnischeAnlagen_MandantId",
            schema: "core",
            table: "TechnischeAnlagen",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Kategorien_MandantId",
            schema: "core",
            table: "Kategorien",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Geschaeftspartner_MandantId",
            schema: "core",
            table: "Geschaeftspartner",
            column: "MandantId");
    }
}
