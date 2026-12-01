using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201193151_AddGsvgAusnahmenUndZahlungUebertragen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "ZahlungUebertragen",
            schema: "core",
            table: "Rechnungen",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "GsvgAusnahmen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Von = table.Column<DateOnly>(type: "date", nullable: false),
                Bis = table.Column<DateOnly>(type: "date", nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GsvgAusnahmen", x => x.Id);
                table.ForeignKey(
                    name: "FK_GsvgAusnahmen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GsvgAusnahmen_MandantId_Von",
            schema: "core",
            table: "GsvgAusnahmen",
            columns: new[] { "MandantId", "Von" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GsvgAusnahmen",
            schema: "core");

        migrationBuilder.DropColumn(
            name: "ZahlungUebertragen",
            schema: "core",
            table: "Rechnungen");
    }
}
