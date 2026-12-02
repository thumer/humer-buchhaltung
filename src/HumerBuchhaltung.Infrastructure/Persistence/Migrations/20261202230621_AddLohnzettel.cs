using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202230621_AddLohnzettel : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Lohnzettel",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                BezugsauszahlendeStelle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Art = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Von = table.Column<DateOnly>(type: "date", nullable: false),
                Bis = table.Column<DateOnly>(type: "date", nullable: false),
                Bruttobezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                SteuerfreieBezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                SonstigeBezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                SvBeitraegeSonstigeBezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                SvBeitraegeLaufendeBezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                UebrigeAbzuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                SteuerpflichtigeBezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                AnrechenbareLohnsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Pendlerpauschale = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Pendlereuro = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                HomeofficeTage = table.Column<int>(type: "int", nullable: false),
                HomeofficePauschaleArbeitgeber = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                BelegId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Notiz = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Lohnzettel", x => x.Id);
                table.ForeignKey(
                    name: "FK_Lohnzettel_Belege_MandantId_BelegId",
                    columns: x => new { x.MandantId, x.BelegId },
                    principalSchema: "core",
                    principalTable: "Belege",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Lohnzettel_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Lohnzettel_MandantId_BelegId",
            schema: "core",
            table: "Lohnzettel",
            columns: new[] { "MandantId", "BelegId" },
            unique: true,
            filter: "[BelegId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Lohnzettel_MandantId_Jahr",
            schema: "core",
            table: "Lohnzettel",
            columns: new[] { "MandantId", "Jahr" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Lohnzettel",
            schema: "core");
    }
}
