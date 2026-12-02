using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202180102_AddPruefDurchsicht : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Vermutungen",
            schema: "core",
            table: "Prueflaeufe",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "PruefhinweisJahr",
            schema: "core",
            table: "AssistentThreads",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PruefhinweisSchluessel",
            schema: "core",
            table: "AssistentThreads",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PruefhinweisZeitraum",
            schema: "core",
            table: "AssistentThreads",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PruefDurchsichten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Umfang = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                DurchgesehenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DurchgesehenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DatenStand = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                Durchgesehen = table.Column<int>(type: "int", nullable: false),
                Gesamt = table.Column<int>(type: "int", nullable: false),
                Anzahl = table.Column<int>(type: "int", nullable: false),
                Ergebnis = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PruefDurchsichten", x => x.Id);
                table.ForeignKey(
                    name: "FK_PruefDurchsichten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PruefDurchsichten_MandantId_Umfang",
            schema: "core",
            table: "PruefDurchsichten",
            columns: new[] { "MandantId", "Umfang" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PruefDurchsichten",
            schema: "core");

        migrationBuilder.DropColumn(
            name: "Vermutungen",
            schema: "core",
            table: "Prueflaeufe");

        migrationBuilder.DropColumn(
            name: "PruefhinweisJahr",
            schema: "core",
            table: "AssistentThreads");

        migrationBuilder.DropColumn(
            name: "PruefhinweisSchluessel",
            schema: "core",
            table: "AssistentThreads");

        migrationBuilder.DropColumn(
            name: "PruefhinweisZeitraum",
            schema: "core",
            table: "AssistentThreads");
    }
}
