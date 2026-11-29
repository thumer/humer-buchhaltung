using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129002133_AddStammdaten : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Bankkonten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Iban = table.Column<string>(type: "nvarchar(34)", maxLength: 34, nullable: false),
                Bic = table.Column<string>(type: "nvarchar(11)", maxLength: 11, nullable: true),
                BankName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                AccountHolder = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Bankkonten", x => x.Id);
                table.ForeignKey(
                    name: "FK_Bankkonten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Kategorien",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                SortOrder = table.Column<int>(type: "int", nullable: false),
                Kennzahlen = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Kategorien", x => x.Id);
                table.ForeignKey(
                    name: "FK_Kategorien_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "MandantStammdaten",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OfficialName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                LegalForm = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PostalCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Steuernummer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Uid = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                Gln = table.Column<string>(type: "nvarchar(13)", maxLength: 13, nullable: true),
                Finanzamt = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                FoundedOn = table.Column<DateOnly>(type: "date", nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MandantStammdaten", x => x.Id);
                table.ForeignKey(
                    name: "FK_MandantStammdaten_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Personen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                LastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                BirthDate = table.Column<DateOnly>(type: "date", nullable: true),
                Sozialversicherungsnummer = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                Steuernummer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PostalCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Personen", x => x.Id);
                table.ForeignKey(
                    name: "FK_Personen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Standorte",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PostalCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Standorte", x => x.Id);
                table.ForeignKey(
                    name: "FK_Standorte_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Steuerprofile",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                Gewinnermittlung = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                Umsatzsteuer = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                VerzichtAufKleinunternehmerbefreiung = table.Column<bool>(type: "bit", nullable: false),
                UvaZeitraum = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Steuerprofile", x => x.Id);
                table.ForeignKey(
                    name: "FK_Steuerprofile_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Geschaeftspartner",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Uid = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                Street = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PostalCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Country = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                IsCustomer = table.Column<bool>(type: "bit", nullable: false),
                IsSupplier = table.Column<bool>(type: "bit", nullable: false),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Ibans = table.Column<string>(type: "nvarchar(max)", nullable: false),
                SenderAddresses = table.Column<string>(type: "nvarchar(max)", nullable: false),
                DefaultKategorieId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Geschaeftspartner", x => x.Id);
                table.ForeignKey(
                    name: "FK_Geschaeftspartner_Kategorien_DefaultKategorieId",
                    column: x => x.DefaultKategorieId,
                    principalSchema: "core",
                    principalTable: "Kategorien",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Geschaeftspartner_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Beteiligungen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PersonId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                SharePercent = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Beteiligungen", x => x.Id);
                table.ForeignKey(
                    name: "FK_Beteiligungen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Beteiligungen_Personen_PersonId",
                    column: x => x.PersonId,
                    principalSchema: "core",
                    principalTable: "Personen",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TechnischeAnlagen",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StandortId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                PowerKwp = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: true),
                CapacityKwh = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: true),
                Einspeisung = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                InOperationSince = table.Column<DateOnly>(type: "date", nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TechnischeAnlagen", x => x.Id);
                table.ForeignKey(
                    name: "FK_TechnischeAnlagen_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TechnischeAnlagen_Standorte_StandortId",
                    column: x => x.StandortId,
                    principalSchema: "core",
                    principalTable: "Standorte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Zaehlpunkte",
            schema: "core",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MandantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StandortId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Number = table.Column<string>(type: "nvarchar(33)", maxLength: 33, nullable: true),
                Direction = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                TechnischeAnlageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Netzbetreiber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Zaehlpunkte", x => x.Id);
                table.ForeignKey(
                    name: "FK_Zaehlpunkte_Mandanten_MandantId",
                    column: x => x.MandantId,
                    principalSchema: "core",
                    principalTable: "Mandanten",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Zaehlpunkte_Standorte_StandortId",
                    column: x => x.StandortId,
                    principalSchema: "core",
                    principalTable: "Standorte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Zaehlpunkte_TechnischeAnlagen_TechnischeAnlageId",
                    column: x => x.TechnischeAnlageId,
                    principalSchema: "core",
                    principalTable: "TechnischeAnlagen",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Bankkonten_MandantId",
            schema: "core",
            table: "Bankkonten",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Beteiligungen_MandantId_ValidFrom_PersonId",
            schema: "core",
            table: "Beteiligungen",
            columns: new[] { "MandantId", "ValidFrom", "PersonId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Beteiligungen_PersonId",
            schema: "core",
            table: "Beteiligungen",
            column: "PersonId");

        migrationBuilder.CreateIndex(
            name: "IX_Geschaeftspartner_DefaultKategorieId",
            schema: "core",
            table: "Geschaeftspartner",
            column: "DefaultKategorieId");

        migrationBuilder.CreateIndex(
            name: "IX_Geschaeftspartner_MandantId",
            schema: "core",
            table: "Geschaeftspartner",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Kategorien_MandantId",
            schema: "core",
            table: "Kategorien",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_MandantStammdaten_MandantId",
            schema: "core",
            table: "MandantStammdaten",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Personen_MandantId",
            schema: "core",
            table: "Personen",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Standorte_MandantId",
            schema: "core",
            table: "Standorte",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Steuerprofile_MandantId_ValidFrom",
            schema: "core",
            table: "Steuerprofile",
            columns: new[] { "MandantId", "ValidFrom" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TechnischeAnlagen_MandantId",
            schema: "core",
            table: "TechnischeAnlagen",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_TechnischeAnlagen_StandortId",
            schema: "core",
            table: "TechnischeAnlagen",
            column: "StandortId");

        migrationBuilder.CreateIndex(
            name: "IX_Zaehlpunkte_MandantId",
            schema: "core",
            table: "Zaehlpunkte",
            column: "MandantId");

        migrationBuilder.CreateIndex(
            name: "IX_Zaehlpunkte_StandortId",
            schema: "core",
            table: "Zaehlpunkte",
            column: "StandortId");

        migrationBuilder.CreateIndex(
            name: "IX_Zaehlpunkte_TechnischeAnlageId",
            schema: "core",
            table: "Zaehlpunkte",
            column: "TechnischeAnlageId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Bankkonten",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Beteiligungen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Geschaeftspartner",
            schema: "core");

        migrationBuilder.DropTable(
            name: "MandantStammdaten",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Steuerprofile",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Zaehlpunkte",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Personen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Kategorien",
            schema: "core");

        migrationBuilder.DropTable(
            name: "TechnischeAnlagen",
            schema: "core");

        migrationBuilder.DropTable(
            name: "Standorte",
            schema: "core");
    }
}
