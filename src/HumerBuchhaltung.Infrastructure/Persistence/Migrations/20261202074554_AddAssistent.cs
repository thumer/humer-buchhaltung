using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202074554_AddAssistent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AssistentThreads",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Titel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                AngelegtVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AngelegtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ZuletztAktivAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ArchiviertAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LaeuftSeit = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LaeuftFuer = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                LaufSchritt = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssistentThreads", x => x.Id);
                table.UniqueConstraint("AK_AssistentThreads_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_AssistentThreads_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AssistentVerbrauch",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Am = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Zweck = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                EingabeTokens = table.Column<int>(type: "int", nullable: false),
                GecachteTokens = table.Column<int>(type: "int", nullable: false),
                AusgabeTokens = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssistentVerbrauch", x => x.Id);
                table.ForeignKey(
                    name: "FK_AssistentVerbrauch_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AssistentNachrichten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ThreadId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Rolle = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                VerfasserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ErstelltAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Verweise = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Schritte = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Quelle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                EingabeTokens = table.Column<int>(type: "int", nullable: false),
                GecachteTokens = table.Column<int>(type: "int", nullable: false),
                AusgabeTokens = table.Column<int>(type: "int", nullable: false),
                Aufrufe = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssistentNachrichten", x => x.Id);
                table.UniqueConstraint("AK_AssistentNachrichten_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_AssistentNachrichten_AssistentThreads_MandantId_ThreadId",
                    columns: x => new { x.MandantId, x.ThreadId },
                    principalSchema: "core",
                    principalTable: "AssistentThreads",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AssistentNachrichten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AssistentKarten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ThreadId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                NachrichtId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Stand = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Titel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Daten = table.Column<string>(type: "nvarchar(max)", nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                BuchungVersion = table.Column<int>(type: "int", nullable: true),
                ErgebnisId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ErledigtVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ErledigtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                Grund = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssistentKarten", x => x.Id);
                table.ForeignKey(
                    name: "FK_AssistentKarten_AssistentNachrichten_MandantId_NachrichtId",
                    columns: x => new { x.MandantId, x.NachrichtId },
                    principalSchema: "core",
                    principalTable: "AssistentNachrichten",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AssistentKarten_AssistentThreads_MandantId_ThreadId",
                    columns: x => new { x.MandantId, x.ThreadId },
                    principalSchema: "core",
                    principalTable: "AssistentThreads",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AssistentKarten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AssistentKarten_MandantId_NachrichtId",
            schema: "core",
            table: "AssistentKarten",
            columns: new[] { "MandantId", "NachrichtId" });

        migrationBuilder.CreateIndex(
            name: "IX_AssistentKarten_MandantId_ThreadId",
            schema: "core",
            table: "AssistentKarten",
            columns: new[] { "MandantId", "ThreadId" });

        migrationBuilder.CreateIndex(
            name: "IX_AssistentNachrichten_MandantId_ErstelltAm",
            schema: "core",
            table: "AssistentNachrichten",
            columns: new[] { "MandantId", "ErstelltAm" });

        migrationBuilder.CreateIndex(
            name: "IX_AssistentNachrichten_MandantId_ThreadId_ErstelltAm",
            schema: "core",
            table: "AssistentNachrichten",
            columns: new[] { "MandantId", "ThreadId", "ErstelltAm" });

        migrationBuilder.CreateIndex(
            name: "IX_AssistentThreads_MandantId_ArchiviertAm_ZuletztAktivAm",
            schema: "core",
            table: "AssistentThreads",
            columns: new[] { "MandantId", "ArchiviertAm", "ZuletztAktivAm" });

        migrationBuilder.CreateIndex(
            name: "IX_AssistentVerbrauch_MandantId_Am",
            schema: "core",
            table: "AssistentVerbrauch",
            columns: new[] { "MandantId", "Am" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AssistentKarten",
            schema: "core");

        migrationBuilder.DropTable(
            name: "AssistentVerbrauch",
            schema: "core");

        migrationBuilder.DropTable(
            name: "AssistentNachrichten",
            schema: "core");

        migrationBuilder.DropTable(
            name: "AssistentThreads",
            schema: "core");
    }
}
