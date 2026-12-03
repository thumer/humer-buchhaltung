using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202235730_AddVeranlagungAusfuellhilfe : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "PrivatanteilProzent",
            schema: "core",
            table: "Wirtschaftsgueter",
            type: "decimal(5,2)",
            precision: 5,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<string>(
            name: "VeranlagungZeile",
            schema: "core",
            table: "Wirtschaftsgueter",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "VeranlagungZeile",
            schema: "core",
            table: "Kategorien",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "VeranlagungEinreichungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                EingereichtAm = table.Column<DateOnly>(type: "date", nullable: false),
                RecordedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Zeilen = table.Column<string>(type: "nvarchar(max)", nullable: false),
                LohnzettelAnzahl = table.Column<int>(type: "int", nullable: false),
                SteuerpflichtigeBezuege = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                AnrechenbareLohnsteuer = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                MobiliarVortragInsFolgejahr = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                BerichtigtEinreichungId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ZurueckgenommenAm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ZurueckgenommenVon = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ZuruecknahmeGrund = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VeranlagungEinreichungen", x => x.Id);
                table.UniqueConstraint("AK_VeranlagungEinreichungen_MandantId_Id", x => new { x.MandantId, x.Id });
                table.ForeignKey(
                    name: "FK_VeranlagungEinreichungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_VeranlagungEinreichungen_VeranlagungEinreichungen_MandantId_BerichtigtEinreichungId",
                    columns: x => new { x.MandantId, x.BerichtigtEinreichungId },
                    principalSchema: "core",
                    principalTable: "VeranlagungEinreichungen",
                    principalColumns: new[] { "MandantId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "VeranlagungJahre",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Jahr = table.Column<int>(type: "int", nullable: false),
                MobiliarVortragStart = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                TelearbeitVereinbart = table.Column<bool>(type: "bit", nullable: false),
                Notiz = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VeranlagungJahre", x => x.Id);
                table.ForeignKey(
                    name: "FK_VeranlagungJahre_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_VeranlagungEinreichungen_MandantId_BerichtigtEinreichungId",
            schema: "core",
            table: "VeranlagungEinreichungen",
            columns: new[] { "MandantId", "BerichtigtEinreichungId" },
            unique: true,
            filter: "[BerichtigtEinreichungId] IS NOT NULL AND [ZurueckgenommenAm] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_VeranlagungEinreichungen_MandantId_Jahr",
            schema: "core",
            table: "VeranlagungEinreichungen",
            columns: new[] { "MandantId", "Jahr" },
            unique: true,
            filter: "[BerichtigtEinreichungId] IS NULL AND [ZurueckgenommenAm] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_VeranlagungJahre_MandantId_Jahr",
            schema: "core",
            table: "VeranlagungJahre",
            columns: new[] { "MandantId", "Jahr" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "VeranlagungEinreichungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "VeranlagungJahre",
            schema: "core");

        migrationBuilder.DropColumn(
            name: "PrivatanteilProzent",
            schema: "core",
            table: "Wirtschaftsgueter");

        migrationBuilder.DropColumn(
            name: "VeranlagungZeile",
            schema: "core",
            table: "Wirtschaftsgueter");

        migrationBuilder.DropColumn(
            name: "VeranlagungZeile",
            schema: "core",
            table: "Kategorien");
    }
}
