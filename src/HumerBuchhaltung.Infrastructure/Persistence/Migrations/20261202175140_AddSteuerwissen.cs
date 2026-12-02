using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202175140_AddSteuerwissen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AllgemeinerVerbrauch",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Am = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Zweck = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                EingabeTokens = table.Column<int>(type: "int", nullable: false),
                AusgabeTokens = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AllgemeinerVerbrauch", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "MandantUnterlagen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Titel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                JahrVon = table.Column<int>(type: "int", nullable: false),
                JahrBis = table.Column<int>(type: "int", nullable: false),
                Herausgeber = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                QuelleAdresse = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Stand = table.Column<DateOnly>(type: "date", nullable: false),
                Aktiv = table.Column<bool>(type: "bit", nullable: false),
                ErsetztDurchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Datei = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                MediaType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Dateiname = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Vorbereitung = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Eingebettet = table.Column<bool>(type: "bit", nullable: false),
                AngelegtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                VorbereitetAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MandantUnterlagen", x => x.Id);
                table.UniqueConstraint("AK_MandantUnterlagen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_MandantUnterlagen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Unterlagen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Titel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                JahrVon = table.Column<int>(type: "int", nullable: false),
                JahrBis = table.Column<int>(type: "int", nullable: false),
                Herausgeber = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                QuelleAdresse = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Stand = table.Column<DateOnly>(type: "date", nullable: false),
                Aktiv = table.Column<bool>(type: "bit", nullable: false),
                ErsetztDurchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Datei = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                MediaType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Dateiname = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Vorbereitung = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Eingebettet = table.Column<bool>(type: "bit", nullable: false),
                AngelegtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                VorbereitetAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Unterlagen", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "MandantUnterlageAbschnitte",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UnterlageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Nr = table.Column<int>(type: "int", nullable: false),
                Seite = table.Column<int>(type: "int", nullable: true),
                Ueberschrift = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                Text = table.Column<string>(type: "nvarchar(1600)", maxLength: 1600, nullable: false),
                Einbettung = table.Column<byte[]>(type: "varbinary(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MandantUnterlageAbschnitte", x => x.Id);
                table.ForeignKey(
                    name: "FK_MandantUnterlageAbschnitte_MandantUnterlagen_MandantId_UnterlageId",
                    columns: x => new { x.MandantId, x.UnterlageId },
                    principalSchema: "core",
                    principalTable: "MandantUnterlagen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MandantUnterlageAbschnitte_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UnterlageAbschnitte",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UnterlageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Nr = table.Column<int>(type: "int", nullable: false),
                Seite = table.Column<int>(type: "int", nullable: true),
                Ueberschrift = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                Text = table.Column<string>(type: "nvarchar(1600)", maxLength: 1600, nullable: false),
                Einbettung = table.Column<byte[]>(type: "varbinary(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UnterlageAbschnitte", x => x.Id);
                table.ForeignKey(
                    name: "FK_UnterlageAbschnitte_Unterlagen_UnterlageId",
                    column: x => x.UnterlageId,
                    principalSchema: "core",
                    principalTable: "Unterlagen",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AllgemeinerVerbrauch_Am",
            schema: "core",
            table: "AllgemeinerVerbrauch",
            column: "Am");

        migrationBuilder.CreateIndex(
            name: "IX_MandantUnterlageAbschnitte_MandantId_UnterlageId_Nr",
            schema: "core",
            table: "MandantUnterlageAbschnitte",
            columns: new[] { "MandantId", "UnterlageId", "Nr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MandantUnterlagen_MandantId_JahrVon_JahrBis",
            schema: "core",
            table: "MandantUnterlagen",
            columns: new[] { "MandantId", "JahrVon", "JahrBis" });

        migrationBuilder.CreateIndex(
            name: "IX_UnterlageAbschnitte_UnterlageId_Nr",
            schema: "core",
            table: "UnterlageAbschnitte",
            columns: new[] { "UnterlageId", "Nr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Unterlagen_JahrVon_JahrBis",
            schema: "core",
            table: "Unterlagen",
            columns: new[] { "JahrVon", "JahrBis" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AllgemeinerVerbrauch",
            schema: "core");

        migrationBuilder.DropTable(
            name: "MandantUnterlageAbschnitte",
            schema: "core");

        migrationBuilder.DropTable(
            name: "UnterlageAbschnitte",
            schema: "core");

        migrationBuilder.DropTable(
            name: "MandantUnterlagen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Unterlagen",
            schema: "core");
    }
}
