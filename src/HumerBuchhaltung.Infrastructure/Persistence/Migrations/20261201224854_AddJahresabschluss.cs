using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201224854_AddJahresabschluss : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AbgeschlosseneJahre",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                AbgeschlossenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                AbgeschlossenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Notiz = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Festgeschrieben = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AbgeschlosseneJahre", x => x.Id);
                table.ForeignKey(
                    name: "FK_AbgeschlosseneJahre_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AbgeschlosseneJahre_MandantId_Jahr",
            schema: "core",
            table: "AbgeschlosseneJahre",
            columns: new[] { "MandantId", "Jahr" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AbgeschlosseneJahre",
            schema: "core");
    }
}
