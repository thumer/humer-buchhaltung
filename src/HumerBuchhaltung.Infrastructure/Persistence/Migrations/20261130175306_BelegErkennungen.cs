using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261130175306_BelegErkennungen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BelegErkennungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BelegId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ErkanntAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Quelle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Seiten = table.Column<int>(type: "int", nullable: true),
                VorschlagId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Ergebnis = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BelegErkennungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_BelegErkennungen_Belege_MandantId_BelegId",
                    columns: x => new { x.MandantId, x.BelegId },
                    principalSchema: "core",
                    principalTable: "Belege",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_BelegErkennungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BelegErkennungen_MandantId_BelegId",
            schema: "core",
            table: "BelegErkennungen",
            columns: new[] { "MandantId", "BelegId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_BelegErkennungen_MandantId_VorschlagId",
            schema: "core",
            table: "BelegErkennungen",
            columns: new[] { "MandantId", "VorschlagId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BelegErkennungen",
            schema: "core");
    }
}
