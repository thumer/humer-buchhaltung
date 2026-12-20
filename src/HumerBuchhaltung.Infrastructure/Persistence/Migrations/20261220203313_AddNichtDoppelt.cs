using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261220203313_AddNichtDoppelt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NichtDoppelt",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AndereBuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EntschiedenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EntschiedenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NichtDoppelt", x => x.Id);
                table.ForeignKey(
                    name: "FK_NichtDoppelt_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_NichtDoppelt_MandantId_AndereBuchungId",
            schema: "core",
            table: "NichtDoppelt",
            columns: new[] { "MandantId", "AndereBuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_NichtDoppelt_MandantId_BuchungId_AndereBuchungId",
            schema: "core",
            table: "NichtDoppelt",
            columns: new[] { "MandantId", "BuchungId", "AndereBuchungId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NichtDoppelt",
            schema: "core");
    }
}
