using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261130131847_AddUebernahme : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Uebernahmen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                DateiPruefsumme = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                Werkzeug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                EingereichtVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EingereichtAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Eingereicht = table.Column<int>(type: "int", nullable: false),
                Ersetzt = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Uebernahmen", x => x.Id);
                table.UniqueConstraint("AK_Uebernahmen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_Uebernahmen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UebernahmeKontrollsummen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UebernahmeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Quartal = table.Column<int>(type: "int", nullable: false),
                Bedeutung = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Zelle = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                Wert = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UebernahmeKontrollsummen", x => x.Id);
                table.ForeignKey(
                    name: "FK_UebernahmeKontrollsummen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UebernahmeKontrollsummen_Uebernahmen_MandantId_UebernahmeId",
                    columns: x => new { x.MandantId, x.UebernahmeId },
                    principalSchema: "core",
                    principalTable: "Uebernahmen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UebernahmeZeilen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Quartal = table.Column<int>(type: "int", nullable: false),
                Quelle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                BuchungId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Art = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Netto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Umsatzsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                UebernahmeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ErsetztDurchUebernahmeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Fingerabdruck = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                Hinweise = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UebernahmeZeilen", x => x.Id);
                table.ForeignKey(
                    name: "FK_UebernahmeZeilen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UebernahmeZeilen_Uebernahmen_MandantId_UebernahmeId",
                    columns: x => new { x.MandantId, x.UebernahmeId },
                    principalSchema: "core",
                    principalTable: "Uebernahmen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_UebernahmeKontrollsummen_MandantId_UebernahmeId",
            schema: "core",
            table: "UebernahmeKontrollsummen",
            columns: new[] { "MandantId", "UebernahmeId" });

        migrationBuilder.CreateIndex(
            name: "IX_Uebernahmen_MandantId_Jahr",
            schema: "core",
            table: "Uebernahmen",
            columns: new[] { "MandantId", "Jahr" });

        migrationBuilder.CreateIndex(
            name: "IX_UebernahmeZeilen_MandantId_BuchungId",
            schema: "core",
            table: "UebernahmeZeilen",
            columns: new[] { "MandantId", "BuchungId" });

        migrationBuilder.CreateIndex(
            name: "IX_UebernahmeZeilen_MandantId_Jahr_Key",
            schema: "core",
            table: "UebernahmeZeilen",
            columns: new[] { "MandantId", "Jahr", "Key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_UebernahmeZeilen_MandantId_UebernahmeId",
            schema: "core",
            table: "UebernahmeZeilen",
            columns: new[] { "MandantId", "UebernahmeId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UebernahmeKontrollsummen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "UebernahmeZeilen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Uebernahmen",
            schema: "core");
    }
}
