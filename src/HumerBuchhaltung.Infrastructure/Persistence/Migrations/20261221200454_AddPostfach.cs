using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261221200454_AddPostfach : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Stufe",
            schema: "core",
            table: "AssistentVerbrauch",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "Standard");

        migrationBuilder.CreateTable(
            name: "PostfachVerbindungen",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Anbieter = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                KontoKennung = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Konto = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                Stand = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                VerbundenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                VerbundenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GetrenntAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LetzterErfolgAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LetzterFehler = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                LetzterFehlerAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachVerbindungen", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "PostfachOrdner",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                VerbindungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrdnerKennung = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                Pfad = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                AbholenAb = table.Column<DateOnly>(type: "date", nullable: false),
                ZugeordnetAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ZugeordnetVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GeloestAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LetzterAbrufAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LetzterFehler = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachOrdner", x => x.Id);
                table.UniqueConstraint("AK_PostfachOrdner_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_PostfachOrdner_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PostfachOrdner_PostfachVerbindungen_VerbindungId",
                    column: x => x.VerbindungId,
                    principalSchema: "ops",
                    principalTable: "PostfachVerbindungen",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PostfachSammelordner",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                VerbindungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrdnerKennung = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                Pfad = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                AbholenAb = table.Column<DateOnly>(type: "date", nullable: false),
                EingerichtetAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                EingerichtetVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GeloestAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LetzterAbrufAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LetzterFehler = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachSammelordner", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostfachSammelordner_PostfachVerbindungen_VerbindungId",
                    column: x => x.VerbindungId,
                    principalSchema: "ops",
                    principalTable: "PostfachVerbindungen",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PostfachNachrichten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OrdnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                NachrichtKennung = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                EmpfangenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Absender = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                Betreff = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                AbgeholtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ErledigtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ErledigtVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachNachrichten", x => x.Id);
                table.UniqueConstraint("AK_PostfachNachrichten_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_PostfachNachrichten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PostfachNachrichten_PostfachOrdner_MandantId_OrdnerId",
                    columns: x => new { x.MandantId, x.OrdnerId },
                    principalSchema: "core",
                    principalTable: "PostfachOrdner",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PostfachSammelordnerMandanten",
            schema: "ops",
            columns: table => new
            {
                SammelordnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Reihenfolge = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachSammelordnerMandanten", x => new { x.SammelordnerId, x.MandantId });
                table.ForeignKey(
                    name: "FK_PostfachSammelordnerMandanten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PostfachSammelordnerMandanten_PostfachSammelordner_SammelordnerId",
                    column: x => x.SammelordnerId,
                    principalSchema: "ops",
                    principalTable: "PostfachSammelordner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PostfachSichtungen",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SammelordnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                NachrichtKennung = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                GesichtetAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Ergebnis = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachSichtungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostfachSichtungen_PostfachSammelordner_SammelordnerId",
                    column: x => x.SammelordnerId,
                    principalSchema: "ops",
                    principalTable: "PostfachSammelordner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PostfachZuordnungen",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SammelordnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                NachrichtKennung = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                AnhangKennung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                EmpfangenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Absender = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                Betreff = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                Dateiname = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                Groesse = table.Column<long>(type: "bigint", nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                VorschlagMandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ErfasstAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Stand = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                EntschiedenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                EntschiedenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachZuordnungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostfachZuordnungen_PostfachSammelordner_SammelordnerId",
                    column: x => x.SammelordnerId,
                    principalSchema: "ops",
                    principalTable: "PostfachSammelordner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PostfachAnhaenge",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                NachrichtId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Nr = table.Column<int>(type: "int", nullable: false),
                AnhangKennung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Dateiname = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                Groesse = table.Column<long>(type: "bigint", nullable: false),
                Ergebnis = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                BelegId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Erkennung = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                ErkennungVersuche = table.Column<int>(type: "int", nullable: false),
                Zuordnung = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false, defaultValue: "Ordner"),
                HinweisMandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostfachAnhaenge", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostfachAnhaenge_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PostfachAnhaenge_PostfachNachrichten_MandantId_NachrichtId",
                    columns: x => new { x.MandantId, x.NachrichtId },
                    principalSchema: "core",
                    principalTable: "PostfachNachrichten",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PostfachAnhaenge_MandantId_BelegId",
            schema: "core",
            table: "PostfachAnhaenge",
            columns: new[] { "MandantId", "BelegId" });

        migrationBuilder.CreateIndex(
            name: "IX_PostfachAnhaenge_MandantId_Erkennung",
            schema: "core",
            table: "PostfachAnhaenge",
            columns: new[] { "MandantId", "Erkennung" });

        migrationBuilder.CreateIndex(
            name: "IX_PostfachAnhaenge_MandantId_NachrichtId_Nr",
            schema: "core",
            table: "PostfachAnhaenge",
            columns: new[] { "MandantId", "NachrichtId", "Nr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostfachNachrichten_MandantId_AbgeholtAm",
            schema: "core",
            table: "PostfachNachrichten",
            columns: new[] { "MandantId", "AbgeholtAm" });

        migrationBuilder.CreateIndex(
            name: "IX_PostfachNachrichten_MandantId_ErledigtAm",
            schema: "core",
            table: "PostfachNachrichten",
            columns: new[] { "MandantId", "ErledigtAm" });

        migrationBuilder.CreateIndex(
            name: "IX_PostfachNachrichten_MandantId_OrdnerId_NachrichtKennung",
            schema: "core",
            table: "PostfachNachrichten",
            columns: new[] { "MandantId", "OrdnerId", "NachrichtKennung" },
            unique: true,
            filter: "[OrdnerId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_PostfachOrdner_MandantId_GeloestAm",
            schema: "core",
            table: "PostfachOrdner",
            columns: new[] { "MandantId", "GeloestAm" });

        migrationBuilder.CreateIndex(
            name: "IX_PostfachOrdner_VerbindungId_OrdnerKennung",
            schema: "core",
            table: "PostfachOrdner",
            columns: new[] { "VerbindungId", "OrdnerKennung" },
            unique: true,
            filter: "[GeloestAm] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_PostfachSammelordner_VerbindungId_OrdnerKennung",
            schema: "ops",
            table: "PostfachSammelordner",
            columns: new[] { "VerbindungId", "OrdnerKennung" },
            unique: true,
            filter: "[GeloestAm] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_PostfachSammelordnerMandanten_MandantId",
            schema: "ops",
            table: "PostfachSammelordnerMandanten",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_PostfachSichtungen_SammelordnerId_NachrichtKennung",
            schema: "ops",
            table: "PostfachSichtungen",
            columns: new[] { "SammelordnerId", "NachrichtKennung" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostfachVerbindungen_Anbieter_KontoKennung",
            schema: "ops",
            table: "PostfachVerbindungen",
            columns: new[] { "Anbieter", "KontoKennung" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostfachZuordnungen_SammelordnerId_Stand",
            schema: "ops",
            table: "PostfachZuordnungen",
            columns: new[] { "SammelordnerId", "Stand" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PostfachAnhaenge",
            schema: "core");

        migrationBuilder.DropTable(
            name: "PostfachSammelordnerMandanten",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "PostfachSichtungen",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "PostfachZuordnungen",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "PostfachNachrichten",
            schema: "core");

        migrationBuilder.DropTable(
            name: "PostfachSammelordner",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "PostfachOrdner",
            schema: "core");

        migrationBuilder.DropTable(
            name: "PostfachVerbindungen",
            schema: "ops");

        migrationBuilder.DropColumn(
            name: "Stufe",
            schema: "core",
            table: "AssistentVerbrauch");
    }
}
