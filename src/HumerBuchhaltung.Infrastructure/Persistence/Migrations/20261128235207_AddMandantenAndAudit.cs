using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128235207_AddMandantenAndAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "audit");

        migrationBuilder.EnsureSchema(
            name: "core");

        migrationBuilder.CreateTable(
            name: "Mandanten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Mandanten", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Entries",
            schema: "audit",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                IsAdministrative = table.Column<bool>(type: "bit", nullable: false),
                ActorKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                ActorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                EntityType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                EntityId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                EntityLabel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Action = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Changes = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Entries", x => x.Id);
                table.ForeignKey(
                    name: "FK_Entries_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MandantAccess",
            schema: "core",
            columns: table => new
            {
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GrantedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MandantAccess", x => new { x.MandantId, x.UserId });
                table.ForeignKey(
                    name: "FK_MandantAccess_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_MandantAccess_Users_UserId",
                    column: x => x.UserId,
                    principalSchema: "auth",
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Entries_IsAdministrative_Id",
            schema: "audit",
            table: "Entries",
            columns: new[] { "IsAdministrative", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Entries_MandantId_Id",
            schema: "audit",
            table: "Entries",
            columns: new[] { "MandantId", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_MandantAccess_UserId",
            schema: "core",
            table: "MandantAccess",
            column: "UserId");

        // The change log is append-only: the database itself refuses to change or delete
        // entries, whoever asks. The trigger disappears together with its table.
        migrationBuilder.Sql(
            """
            CREATE TRIGGER [audit].[Entries_AppendOnly] ON [audit].[Entries]
            INSTEAD OF UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51000, 'audit.Entries is append-only: entries cannot be changed or deleted.', 1;
            END
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Entries",
            schema: "audit");

        migrationBuilder.DropTable(
            name: "MandantAccess",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Mandanten",
            schema: "core");
    }
}
