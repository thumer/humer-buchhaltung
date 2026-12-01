using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201225937_AddPruefung : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Pruefentscheidungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Schluessel = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                Regel = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                Begruendung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Stand = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                EntschiedenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EntschiedenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Pruefentscheidungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_Pruefentscheidungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Prueflaeufe",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Umfang = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                GelaufenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                GelaufenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Fehler = table.Column<int>(type: "int", nullable: false),
                BitteAnsehen = table.Column<int>(type: "int", nullable: false),
                Hinweise = table.Column<int>(type: "int", nullable: false),
                Entschieden = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prueflaeufe", x => x.Id);
                table.ForeignKey(
                    name: "FK_Prueflaeufe_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Pruefentscheidungen_MandantId_Schluessel",
            schema: "core",
            table: "Pruefentscheidungen",
            columns: new[] { "MandantId", "Schluessel" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Prueflaeufe_MandantId_Umfang",
            schema: "core",
            table: "Prueflaeufe",
            columns: new[] { "MandantId", "Umfang" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Pruefentscheidungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Prueflaeufe",
            schema: "core");
    }
}
