using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129102256_AddSecondEmail : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SecondEmail",
            schema: "auth",
            table: "Users",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SecondEmail",
            schema: "auth",
            table: "Users");
    }
}
