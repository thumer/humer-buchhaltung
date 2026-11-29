using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129005552_AddBackup : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ops");

        migrationBuilder.CreateTable(
            name: "BackupKeys",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PublicKeyPem = table.Column<string>(type: "nvarchar(max)", nullable: false),
                KeyId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                RetiredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupKeys", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "BackupRuns",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TokenId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                SetName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                KeyId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                DatabaseBytes = table.Column<long>(type: "bigint", nullable: false),
                FileCount = table.Column<int>(type: "int", nullable: false),
                FileBytes = table.Column<long>(type: "bigint", nullable: false),
                ClientVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupRuns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "BackupTokens",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                LastUsedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupTokens", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BackupRuns_CompletedAt",
            schema: "ops",
            table: "BackupRuns",
            column: "CompletedAt");

        migrationBuilder.CreateIndex(
            name: "IX_BackupTokens_TokenHash",
            schema: "ops",
            table: "BackupTokens",
            column: "TokenHash",
            unique: true);

        // A backup reads all tables as of one moment while people keep working; that needs
        // snapshot isolation. Azure SQL has it switched on already, LocalDB and the test
        // container do not. The statement cannot run inside a transaction.
        migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON", suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BackupKeys",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "BackupRuns",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "BackupTokens",
            schema: "ops");
    }
}
