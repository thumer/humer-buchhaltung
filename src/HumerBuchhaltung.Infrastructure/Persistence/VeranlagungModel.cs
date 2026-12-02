using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the Arbeitnehmerveranlagung (schema <c>core</c>): the Lohnzettel of a year.</summary>
/// <remarks>
/// As in the books, the reference to the Beleg is the pair (MandantId, BelegId), so that the database itself refuses a
/// Beleg of another Mandant, and deleting a Beleg a Lohnzettel names is refused. A Beleg is the PDF of one Lohnzettel at most.
/// </remarks>
internal static class VeranlagungModel
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Lohnzettel>(entity =>
        {
            FahrtenModel.Table(entity, "Lohnzettel");
            entity.Property(e => e.BezugsauszahlendeStelle).HasMaxLength(Limits.Text);

            // Amounts are decimal(18,2) by the convention of the context.
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Notiz).HasMaxLength(Limits.Note);
            entity.Property(e => e.Version).IsConcurrencyToken();
            MandantReferences.Refers<Lohnzettel, Beleg>(entity, nameof(Lohnzettel.BelegId));

            // The list of a year.
            entity.HasIndex(e => new { e.MandantId, e.Jahr });

            // One Beleg is the PDF of one Lohnzettel; also when two people lay it at the same moment.
            entity.HasIndex(e => new { e.MandantId, e.BelegId }).IsUnique().HasFilter("[BelegId] IS NOT NULL");
        });
    }
}
