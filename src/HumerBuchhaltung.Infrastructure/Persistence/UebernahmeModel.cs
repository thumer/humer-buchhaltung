using HumerBuchhaltung.Domain.Uebernahmen;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the takeover of the records kept before the application (schema <c>core</c>).</summary>
/// <remarks>
/// A takeover row points to the Buchung it became without a foreign key on purpose: a rejected
/// Vorschlag is deleted, and its row must stay to say that it was taken over (and rejected), so
/// that the same row is never handed in again. Kontrollsummen and rows refer to their hand-in.
/// </remarks>
internal static class UebernahmeModel
{
    private const int EnumLength = 40;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Uebernahme>(entity =>
        {
            FahrtenModel.Table(entity, "Uebernahmen");
            entity.Property(e => e.DateiPruefsumme).HasMaxLength(Uebernahme.PruefsummeLength).IsFixedLength();
            entity.Property(e => e.Werkzeug).HasMaxLength(Uebernahme.WerkzeugMaxLength);
            entity.HasIndex(e => new { e.MandantId, e.Jahr });
            entity.HasAlternateKey(e => new { e.MandantId, e.Id });
        });

        builder.Entity<UebernahmeKontrollsumme>(entity =>
        {
            FahrtenModel.Table(entity, "UebernahmeKontrollsummen");
            entity.Property(e => e.Bedeutung).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Zelle).HasMaxLength(UebernahmeKontrollsumme.ZelleMaxLength);
            entity.Property(e => e.Wert).HasPrecision(18, 2);
            entity.HasOne<Uebernahme>().WithMany()
                .HasForeignKey(e => new { e.MandantId, e.UebernahmeId })
                .HasPrincipalKey(e => new { e.MandantId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<UebernahmeZeile>(entity =>
        {
            FahrtenModel.Table(entity, "UebernahmeZeilen");
            entity.Property(e => e.Key).HasMaxLength(UebernahmeZeile.KeyMaxLength);
            entity.Property(e => e.Quelle).HasMaxLength(UebernahmeZeile.QuelleMaxLength);
            entity.Property(e => e.Fingerabdruck).HasMaxLength(UebernahmeZeile.FingerabdruckLength).IsFixedLength();
            entity.Property(e => e.Hinweise).HasMaxLength(UebernahmeZeile.HinweiseMaxLength);
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Netto).HasPrecision(18, 2);
            entity.Property(e => e.Umsatzsteuer).HasPrecision(18, 2);
            entity.Ignore(e => e.HinweisListe);
            entity.HasOne<Uebernahme>().WithMany()
                .HasForeignKey(e => new { e.MandantId, e.UebernahmeId })
                .HasPrincipalKey(e => new { e.MandantId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // The same row of a year is taken over once; the Eingang finds the notes of a Vorschlag by its Buchung.
            entity.HasIndex(e => new { e.MandantId, e.Jahr, e.Key }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.BuchungId });
        });
    }
}
