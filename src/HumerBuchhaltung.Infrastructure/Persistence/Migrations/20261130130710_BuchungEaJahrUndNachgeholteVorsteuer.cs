using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261130130710_BuchungEaJahrUndNachgeholteVorsteuer : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "EaJahr",
            schema: "core",
            table: "Buchungen",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "VorsteuerNachgeholtAb",
            schema: "core",
            table: "Buchungen",
            type: "date",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "EaJahr",
            schema: "core",
            table: "Buchungen");

        migrationBuilder.DropColumn(
            name: "VorsteuerNachgeholtAb",
            schema: "core",
            table: "Buchungen");
    }
}
