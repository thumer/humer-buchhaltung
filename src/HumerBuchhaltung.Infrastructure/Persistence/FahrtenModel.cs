using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the Fahrtenliste (schema <c>core</c>): saved routes, trips and the yearly transfer into the books.</summary>
/// <remarks>
/// As in the books, every reference between records of a Mandant is a pair (MandantId, Id), so
/// the database itself refuses a trip whose driver or route belongs to another Mandant, and no
/// reference deletes what it points to: a route or person with trips, and a Buchung with its
/// transfer, stay.
/// </remarks>
internal static class FahrtenModel
{
    private const string Schema = "core";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Strecke>(entity =>
        {
            StammdatenModel.Table(entity, "Strecken");
            entity.Property(e => e.Name).HasMaxLength(Limits.Name);
            entity.Property(e => e.Von).HasMaxLength(Limits.Text);
            entity.Property(e => e.Nach).HasMaxLength(Limits.Text);
            entity.Property(e => e.KmEinfach).HasPrecision(7, Kilometer.DecimalPlaces);
            entity.HasIndex(e => new { e.MandantId, e.Name }).IsUnique();
        });

        builder.Entity<Fahrt>(entity =>
        {
            Table(entity, "Fahrten");
            entity.Property(e => e.Von).HasMaxLength(Limits.Text);
            entity.Property(e => e.Nach).HasMaxLength(Limits.Text);
            entity.Property(e => e.KmEinfach).HasPrecision(7, Kilometer.DecimalPlaces);
            entity.Property(e => e.Zweck).HasMaxLength(Limits.Text);
            entity.Property(e => e.MitfahrerNamen).HasMaxLength(Limits.Text);
            entity.Property(e => e.Note).HasMaxLength(Limits.Note);
            entity.Property(e => e.Version).IsConcurrencyToken();
            MandantReferences.Refers<Fahrt, Strecke>(entity, nameof(Fahrt.StreckeId));
            MandantReferences.Refers<Fahrt, Person>(entity, nameof(Fahrt.FahrerId));

            // The list of a year.
            entity.HasIndex(e => new { e.MandantId, e.Datum });
        });

        builder.Entity<FahrtenJahresuebernahme>(entity =>
        {
            Table(entity, "FahrtenJahresuebernahmen");
            entity.Property(e => e.KmGefahren).HasPrecision(9, Kilometer.DecimalPlaces);
            entity.Property(e => e.KmAngesetzt).HasPrecision(9, Kilometer.DecimalPlaces);
            entity.Property(e => e.RatePerKm).HasPrecision(9, 4);
            entity.Property(e => e.MitfahrerSurchargePerKm).HasPrecision(9, 4);
            MandantReferences.Refers<FahrtenJahresuebernahme, Buchung>(entity, nameof(FahrtenJahresuebernahme.BuchungId));

            // A year is taken over once; one Buchung carries one year.
            entity.HasIndex(e => new { e.MandantId, e.Jahr }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.BuchungId }).IsUnique();
        });
    }

    /// <summary>The table, a key chosen by the application, and the tie to the Mandant.</summary>
    internal static void Table<TEntity>(EntityTypeBuilder<TEntity> entity, string name)
        where TEntity : class, IMandantOwned
    {
        entity.ToTable(name, Schema);
        entity.HasKey("Id");
        entity.Property("Id").ValueGeneratedNever();
        entity.HasOne<Mandant>().WithMany().HasForeignKey(e => e.MandantId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>References between records of the same Mandant, as the books make them.</summary>
internal static class MandantReferences
{
    /// <summary>
    /// The foreign key is (MandantId, <paramref name="property"/>) and points to (MandantId, Id) of the
    /// target, so that the database refuses a reference into another Mandant. Deleting the target is
    /// refused while it is referred to.
    /// </summary>
    public static void Refers<TEntity, TTarget>(EntityTypeBuilder<TEntity> entity, string property)
        where TEntity : class, IMandantOwned
        where TTarget : class, IMandantOwned =>
        entity.HasOne<TTarget>().WithMany()
            .HasForeignKey(nameof(IMandantOwned.MandantId), property)
            .HasPrincipalKey(nameof(IMandantOwned.MandantId), "Id")
            .OnDelete(DeleteBehavior.Restrict);
}
