using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HumerBuchhaltung.Infrastructure.Persistence.Migrations;

/// <summary>
/// A one-time correction of data, decided by the owner on 21.12.2026: the very first invoice issued in the application was
/// issued by mistake and never sent out. It is removed as a whole, so that the first invoice that is sent gets its number.
/// The application itself never does this – an issued invoice stays and is cancelled with a Stornorechnung – and no function
/// for it exists; see <see cref="MistakenlyIssuedRechnung"/> for what is removed and under which conditions. In every other
/// database (development, demo, tests) the invoice does not exist and nothing happens.
/// </summary>
public partial class _20261221183606_RemoveMistakenlyIssuedRechnung : Migration
{
    private static readonly Guid Mandant = new("01a226ef-4741-7153-8f25-ed5e32327311");

    private static readonly Guid Rechnung = new("01a299b9-738c-7323-9f53-5bd48f44af46");

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(MistakenlyIssuedRechnung.RemoveSql(Mandant, Rechnung, "2026-001"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to bring back: the removed invoice is not kept anywhere but in the change log.
    }
}
