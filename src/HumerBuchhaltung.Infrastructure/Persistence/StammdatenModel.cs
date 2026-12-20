using System.Text.Json;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the master data (schema <c>core</c>).</summary>
internal static class StammdatenModel
{
    private const string Schema = "core";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<MandantStammdaten>(entity =>
        {
            Table(entity, "MandantStammdaten");
            entity.Property(e => e.OfficialName).HasMaxLength(Limits.Text);
            entity.Property(e => e.LegalForm).HasMaxLength(Limits.Name);
            Address(entity);
            entity.Property(e => e.Phone).HasMaxLength(Limits.Number);
            entity.Property(e => e.Email).HasMaxLength(256);
            entity.Property(e => e.Steuernummer).HasMaxLength(Limits.Number);
            entity.Property(e => e.Uid).HasMaxLength(20);
            entity.Property(e => e.Gln).HasMaxLength(13);
            entity.Property(e => e.Finanzamt).HasMaxLength(Limits.Name);
        });

        builder.Entity<Person>(entity =>
        {
            Table(entity, "Personen");
            entity.Property(e => e.FirstName).HasMaxLength(Limits.Name);
            entity.Property(e => e.LastName).HasMaxLength(Limits.Name);
            entity.Property(e => e.Sozialversicherungsnummer).HasMaxLength(10);
            entity.Property(e => e.Steuernummer).HasMaxLength(Limits.Number);
            Address(entity);
            entity.Property(e => e.Email).HasMaxLength(256);
        });

        builder.Entity<Beteiligung>(entity =>
        {
            Table(entity, "Beteiligungen");
            entity.Property(e => e.SharePercent).HasPrecision(7, 4);
            entity.HasOne<Person>().WithMany().HasForeignKey(e => e.PersonId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.MandantId, e.ValidFrom, e.PersonId }).IsUnique();
        });

        builder.Entity<Steuerprofil>(entity =>
        {
            Table(entity, "Steuerprofile");
            entity.Property(e => e.Gewinnermittlung).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.Umsatzsteuer).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.UvaZeitraum).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Versteuerungsart).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(e => new { e.MandantId, e.ValidFrom }).IsUnique();
        });

        builder.Entity<GsvgAusnahme>(entity =>
        {
            Table(entity, "GsvgAusnahmen");
            entity.HasIndex(e => new { e.MandantId, e.Von }).IsUnique();
        });

        builder.Entity<Bankkonto>(entity =>
        {
            Table(entity, "Bankkonten");
            entity.Property(e => e.Label).HasMaxLength(Limits.Name);
            entity.Property(e => e.Iban).HasMaxLength(34);
            entity.Property(e => e.Bic).HasMaxLength(11);
            entity.Property(e => e.BankName).HasMaxLength(Limits.Name);
            entity.Property(e => e.AccountHolder).HasMaxLength(Limits.Text);
        });

        builder.Entity<Kategorie>(entity =>
        {
            Table(entity, "Kategorien");
            entity.Property(e => e.Name).HasMaxLength(Limits.Name);
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            JsonList(entity.Property(e => e.Kennzahlen));
            entity.Property(e => e.Hinweis).HasMaxLength(Limits.Note);

            // Like the Kennzahlen: a few entries, always read with the Kategorie, never searched by themselves.
            JsonList(entity.Property(e => e.Auswertungszeilen));
            entity.Property(e => e.NichtAnsetzbareKostenart).HasMaxLength(Kategorie.KostenartCodeMaxLength);
            entity.Property(e => e.VeranlagungZeile).HasConversion<string>().HasMaxLength(VeranlagungModel.ZeileMaxLength);
            entity.Property(e => e.UeblicherPrivatanteilProzent).HasPrecision(5, 2);
        });

        builder.Entity<Geschaeftspartner>(entity =>
        {
            Table(entity, "Geschaeftspartner");
            entity.Property(e => e.Name).HasMaxLength(Limits.Text);
            entity.Property(e => e.Uid).HasMaxLength(20);
            Address(entity);
            entity.Property(e => e.AddressAddition).HasMaxLength(Limits.Text);
            entity.Property(e => e.Country).HasMaxLength(2);
            entity.Property(e => e.Email).HasMaxLength(256);
            JsonList(entity.Property(e => e.Ibans));
            JsonList(entity.Property(e => e.SenderAddresses));
            entity.Property(e => e.DefaultSteuerschluessel).HasMaxLength(Domain.Buchhaltung.SteuerschluesselCode.MaxLength);
            entity.HasOne<Kategorie>().WithMany().HasForeignKey(e => e.DefaultKategorieId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Standort>(entity =>
        {
            Table(entity, "Standorte");
            entity.Property(e => e.Name).HasMaxLength(Limits.Name);
            Address(entity);
        });

        builder.Entity<TechnischeAnlage>(entity =>
        {
            Table(entity, "TechnischeAnlagen");
            entity.Property(e => e.Name).HasMaxLength(Limits.Name);
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Einspeisung).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.PowerKwp).HasPrecision(9, 3);
            entity.Property(e => e.CapacityKwh).HasPrecision(9, 3);
            entity.HasOne<Standort>().WithMany().HasForeignKey(e => e.StandortId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Zaehlpunkt>(entity =>
        {
            Table(entity, "Zaehlpunkte");
            entity.Property(e => e.Label).HasMaxLength(Limits.Name);
            entity.Property(e => e.Number).HasMaxLength(33);
            entity.Property(e => e.Direction).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Netzbetreiber).HasMaxLength(Limits.Name);
            entity.HasOne<Standort>().WithMany().HasForeignKey(e => e.StandortId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TechnischeAnlage>().WithMany().HasForeignKey(e => e.TechnischeAnlageId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>What all master data share: the table, a key chosen by the application, and the tie to the Mandant.</summary>
    internal static void Table<TEntity>(EntityTypeBuilder<TEntity> entity, string name)
        where TEntity : class, IStammdaten
    {
        entity.ToTable(name, Schema);
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).ValueGeneratedNever();
        entity.HasOne<Mandant>().WithMany().HasForeignKey(e => e.MandantId).OnDelete(DeleteBehavior.Restrict);
        if (entity.Metadata.FindProperty("Note") is { } note)
        {
            note.SetMaxLength(Limits.Note);
        }
    }

    private static void Address<TEntity>(EntityTypeBuilder<TEntity> entity)
        where TEntity : class
    {
        entity.Property<string?>("Street").HasMaxLength(Limits.Text);
        entity.Property<string?>("PostalCode").HasMaxLength(10);
        entity.Property<string?>("City").HasMaxLength(Limits.Name);
    }

    /// <summary>Stores a short list inside the record as JSON text.</summary>
    internal static void JsonList<TItem>(PropertyBuilder<IReadOnlyList<TItem>> property) =>
        property.HasConversion(
            list => JsonSerializer.Serialize(list, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<List<TItem>>(json, JsonSerializerOptions.Web) ?? new List<TItem>(),
            new ValueComparer<IReadOnlyList<TItem>>(
                (left, right) => JsonSerializer.Serialize(left, JsonSerializerOptions.Web) == JsonSerializer.Serialize(right, JsonSerializerOptions.Web),
                list => JsonSerializer.Serialize(list, JsonSerializerOptions.Web).GetHashCode(StringComparison.Ordinal),
                list => list.ToList()));
}
