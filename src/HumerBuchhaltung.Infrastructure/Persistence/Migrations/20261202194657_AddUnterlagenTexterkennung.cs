using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202194657_AddUnterlagenTexterkennung : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Texterkennung",
            schema: "core",
            table: "Unterlagen",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TexterkennungProblem",
            schema: "core",
            table: "Unterlagen",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Texterkennung",
            schema: "core",
            table: "MandantUnterlagen",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TexterkennungProblem",
            schema: "core",
            table: "MandantUnterlagen",
            type: "nvarchar(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Seiten",
            schema: "core",
            table: "AssistentVerbrauch",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "Seiten",
            schema: "core",
            table: "AllgemeinerVerbrauch",
            type: "int",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Texterkennung",
            schema: "core",
            table: "Unterlagen");

        migrationBuilder.DropColumn(
            name: "TexterkennungProblem",
            schema: "core",
            table: "Unterlagen");

        migrationBuilder.DropColumn(
            name: "Texterkennung",
            schema: "core",
            table: "MandantUnterlagen");

        migrationBuilder.DropColumn(
            name: "TexterkennungProblem",
            schema: "core",
            table: "MandantUnterlagen");

        migrationBuilder.DropColumn(
            name: "Seiten",
            schema: "core",
            table: "AssistentVerbrauch");

        migrationBuilder.DropColumn(
            name: "Seiten",
            schema: "core",
            table: "AllgemeinerVerbrauch");
    }
}
