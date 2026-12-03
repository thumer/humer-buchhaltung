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
    /// <summary>Longest code of a <see cref="Domain.Regelwerk.VeranlagungZeile"/> that can be stored.</summary>
    public const int ZeileMaxLength = 50;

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

        builder.Entity<VeranlagungJahr>(entity =>
        {
            FahrtenModel.Table(entity, "VeranlagungJahre");
            entity.Property(e => e.Notiz).HasMaxLength(Limits.Note);
            entity.Property(e => e.Version).IsConcurrencyToken();

            // One row of settings per year, also when two people save the first at the same moment.
            entity.HasIndex(e => new { e.MandantId, e.Jahr }).IsUnique();
        });

        builder.Entity<VeranlagungEinreichung>(entity =>
        {
            FahrtenModel.Table(entity, "VeranlagungEinreichungen");
            StammdatenModel.JsonList(entity.Property(e => e.Zeilen));
            entity.Property(e => e.ZuruecknahmeGrund).HasMaxLength(Limits.Note);
            MandantReferences.Refers<VeranlagungEinreichung, VeranlagungEinreichung>(entity, nameof(VeranlagungEinreichung.BerichtigtEinreichungId));

            // At most one valid Einreichung per year, also when two people mark it at the same moment: one first Einreichung
            // that is not taken back, and one correction of each that is not taken back.
            entity.HasIndex(e => new { e.MandantId, e.Jahr }).IsUnique().HasFilter("[BerichtigtEinreichungId] IS NULL AND [ZurueckgenommenAm] IS NULL");
            entity.HasIndex(e => new { e.MandantId, e.BerichtigtEinreichungId }).IsUnique().HasFilter("[BerichtigtEinreichungId] IS NOT NULL AND [ZurueckgenommenAm] IS NULL");
        });
    }
}
