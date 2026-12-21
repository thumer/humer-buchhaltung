using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the books (schema <c>core</c>): Buchungen, Belege, Wirtschaftsgüter, UVA reports and Vorlagen.</summary>
/// <remarks>
/// <para>
/// Every reference between records of a Mandant is a pair (MandantId, Id): the database itself
/// refuses a Buchung that points to a Geschäftspartner, Kategorie or Buchung of another Mandant,
/// whatever a service might overlook.
/// </para>
/// <para>
/// Nothing is deleted along with anything else: every reference refuses the delete of what it
/// points to, so referenced master data and reported records cannot disappear. The one exception
/// are the Positionen, which are part of their Buchung.
/// </para>
/// </remarks>
internal static class BuchhaltungModel
{
    private const string Schema = "core";
    private const int EnumLength = 20;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Buchung>(entity =>
        {
            Table(entity, "Buchungen", nameof(Buchung.Id));
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Belegnummer).HasMaxLength(Limits.Number);
            entity.Property(e => e.Zahlungsweg).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Begruendung).HasMaxLength(Limits.Note);
            entity.Property(e => e.Herkunft).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Urheber).HasMaxLength(Buchung.UrheberMaxLength);
            entity.Property(e => e.GemeldetStand).HasMaxLength(Buchung.GemeldetStandLength).IsFixedLength().IsUnicode(false);
            entity.Property(e => e.Version).IsConcurrencyToken();

            Refers<Buchung, Geschaeftspartner>(entity, nameof(Buchung.GeschaeftspartnerId));
            Refers<Buchung, TechnischeAnlage>(entity, nameof(Buchung.TechnischeAnlageId));
            Refers<Buchung, UvaMeldung>(entity, nameof(Buchung.MeldungId));
            Refers<Buchung, Buchung>(entity, nameof(Buchung.StornoVonId));

            entity.HasMany(e => e.Positionen).WithOne()
                .HasForeignKey(nameof(IMandantOwned.MandantId), nameof(BuchungPosition.BuchungId))
                .HasPrincipalKey(nameof(IMandantOwned.MandantId), nameof(Buchung.Id))
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(e => e.Positionen).HasField("_positionen").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

            // Lists by period, the Einnahmen-Ausgaben-Rechnung by day of payment.
            entity.HasIndex(e => new { e.MandantId, e.Belegdatum });
            entity.HasIndex(e => new { e.MandantId, e.Zahlungsdatum });

            // The same document booked twice: same partner, same Belegnummer. Not unique, because a
            // Storno repeats the Belegnummer of its original and the document may be booked anew after it.
            entity.HasIndex(e => new { e.MandantId, e.GeschaeftspartnerId, e.Belegnummer });

            // A Buchung is cancelled at most once.
            entity.HasIndex(e => new { e.MandantId, e.StornoVonId }).IsUnique().HasFilter("[StornoVonId] IS NOT NULL");
        });

        builder.Entity<BuchungPosition>(entity =>
        {
            entity.ToTable("BuchungPositionen", Schema);
            entity.HasKey(e => new { e.BuchungId, e.Nr });
            entity.Property(e => e.Nr).ValueGeneratedNever();
            entity.HasOne<Mandant>().WithMany().HasForeignKey(e => e.MandantId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(e => e.Bezeichnung).HasMaxLength(Limits.Text);
            entity.Property(e => e.Steuerschluessel).HasMaxLength(SteuerschluesselCode.MaxLength);
            entity.Property(e => e.PrivatanteilProzent).HasPrecision(5, 2);
            Refers<BuchungPosition, Kategorie>(entity, nameof(BuchungPosition.KategorieId));
        });

        builder.Entity<Beleg>(entity =>
        {
            Table(entity, "Belege", nameof(Beleg.Id));
            entity.Property(e => e.DocumentId).HasMaxLength(Beleg.DocumentIdMaxLength);
            entity.Property(e => e.FileName).HasMaxLength(Beleg.FileNameMaxLength);
            entity.Property(e => e.MediaType).HasMaxLength(Beleg.MediaTypeMaxLength);
            entity.Property(e => e.Sha256).HasMaxLength(Beleg.Sha256Length);
            entity.Property(e => e.Herkunft).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Urheber).HasMaxLength(Buchung.UrheberMaxLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            Refers<Beleg, Buchung>(entity, nameof(Beleg.BuchungId));

            // One stored file, one Beleg; the same content twice in one Mandant is a duplicate.
            entity.HasIndex(e => e.DocumentId).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.Sha256 }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.EingegangenAm });
        });

        builder.Entity<BelegErkennung>(entity =>
        {
            Table(entity, "BelegErkennungen", nameof(BelegErkennung.Id));
            entity.Property(e => e.Quelle).HasMaxLength(BelegErkennung.QuelleMaxLength);
            Refers<BelegErkennung, Beleg>(entity, nameof(BelegErkennung.BelegId));

            // The last recognition of a Beleg; recognising again replaces it.
            entity.HasIndex(e => new { e.MandantId, e.BelegId }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.VorschlagId });
        });

        builder.Entity<Wirtschaftsgut>(entity =>
        {
            Table(entity, "Wirtschaftsgueter", nameof(Wirtschaftsgut.Id));
            entity.Property(e => e.Bezeichnung).HasMaxLength(Limits.Text);
            entity.Property(e => e.AbgangArt).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Note).HasMaxLength(Limits.Note);
            entity.Property(e => e.Version).IsConcurrencyToken();

            // Only for work equipment of an Arbeitnehmerveranlagung; 0 and empty for everything else.
            entity.Property(e => e.PrivatanteilProzent).HasPrecision(5, 2);
            entity.Property(e => e.VeranlagungZeile).HasConversion<string>().HasMaxLength(VeranlagungModel.ZeileMaxLength);
            Refers<Wirtschaftsgut, TechnischeAnlage>(entity, nameof(Wirtschaftsgut.TechnischeAnlageId));
            Refers<Wirtschaftsgut, Geschaeftspartner>(entity, nameof(Wirtschaftsgut.LieferantId));
            Refers<Wirtschaftsgut, Buchung>(entity, nameof(Wirtschaftsgut.BuchungId));
            Refers<Wirtschaftsgut, Buchung>(entity, nameof(Wirtschaftsgut.AbgangBuchungId));
        });

        builder.Entity<UvaMeldung>(entity =>
        {
            Table(entity, "UvaMeldungen", nameof(UvaMeldung.Id));
            entity.Property(e => e.ZeitraumArt).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Regelwerk).HasMaxLength(UvaMeldung.RegelwerkMaxLength);
            StammdatenModel.JsonList(entity.Property(e => e.Kennzahlen));
            Refers<UvaMeldung, UvaMeldung>(entity, nameof(UvaMeldung.BerichtigtMeldungId));

            // One first report per period; each report is corrected at most once, so corrections form a chain.
            entity.HasIndex(e => new { e.MandantId, e.Jahr, e.ZeitraumArt, e.Periode }).IsUnique().HasFilter("[BerichtigtMeldungId] IS NULL");
            entity.HasIndex(e => new { e.MandantId, e.BerichtigtMeldungId }).IsUnique().HasFilter("[BerichtigtMeldungId] IS NOT NULL");
        });

        builder.Entity<Vorlage>(entity =>
        {
            StammdatenModel.Table(entity, "Vorlagen");
            entity.Property(e => e.Bezeichnung).HasMaxLength(Limits.Text);
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Steuerschluessel).HasMaxLength(SteuerschluesselCode.MaxLength);
            entity.Property(e => e.Rhythmus).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Zahlungsweg).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.PrivatanteilProzent).HasPrecision(5, 2);
            Refers<Vorlage, Geschaeftspartner>(entity, nameof(Vorlage.GeschaeftspartnerId));
            Refers<Vorlage, Kategorie>(entity, nameof(Vorlage.KategorieId));
            Refers<Vorlage, TechnischeAnlage>(entity, nameof(Vorlage.TechnischeAnlageId));
        });

        // „Ist nicht doppelt“ (docs/DOPPELTE.md): one decision per pair, stored in a fixed order. No foreign keys to the
        // Buchungen, like the decisions of the Prüflauf: it outlives a Buchung deleted later and then matches nothing.
        builder.Entity<NichtDoppelt>(entity =>
        {
            Table(entity, "NichtDoppelt", nameof(NichtDoppelt.Id));
            entity.HasIndex(e => new { e.MandantId, e.BuchungId, e.AndereBuchungId }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.AndereBuchungId });
        });
    }

    /// <summary>The table, a key chosen by the application, and the tie to the Mandant.</summary>
    private static void Table<TEntity>(EntityTypeBuilder<TEntity> entity, string name, string key)
        where TEntity : class, IMandantOwned
    {
        entity.ToTable(name, Schema);
        entity.HasKey(key);
        entity.Property(key).ValueGeneratedNever();
        entity.HasOne<Mandant>().WithMany().HasForeignKey(e => e.MandantId).OnDelete(DeleteBehavior.Restrict);
    }

    /// <summary>
    /// A reference to a record of the same Mandant: the foreign key is (MandantId, <paramref name="property"/>)
    /// and points to (MandantId, Id) of the target. Deleting the target is refused while it is referred to.
    /// </summary>
    private static void Refers<TEntity, TTarget>(EntityTypeBuilder<TEntity> entity, string property)
        where TEntity : class, IMandantOwned
        where TTarget : class, IMandantOwned =>
        entity.HasOne<TTarget>().WithMany()
            .HasForeignKey(nameof(IMandantOwned.MandantId), property)
            .HasPrincipalKey(nameof(IMandantOwned.MandantId), "Id")
            .OnDelete(DeleteBehavior.Restrict);
}
