using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261221145925_AddPostfachSammelordner : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "HinweisMandantId",
            schema: "core",
            table: "PostfachAnhaenge",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Zuordnung",
            schema: "core",
            table: "PostfachAnhaenge",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "Ordner");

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
            name: "IX_PostfachZuordnungen_SammelordnerId_Stand",
            schema: "ops",
            table: "PostfachZuordnungen",
            columns: new[] { "SammelordnerId", "Stand" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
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
            name: "PostfachSammelordner",
            schema: "ops");

        migrationBuilder.DropColumn(
            name: "HinweisMandantId",
            schema: "core",
            table: "PostfachAnhaenge");

        migrationBuilder.DropColumn(
            name: "Zuordnung",
            schema: "core",
            table: "PostfachAnhaenge");
    }
}
