using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the Eigenverbrauch (schema <c>core</c>): one record per year and site, its sources and the supplier's invoices.</summary>
/// <remarks>
/// <para>
/// References are pairs (MandantId, Id) as in the books. Sources and invoice lines are part of
/// their year and go with it; everything else they point to (site, supplier, Buchung, Beleg)
/// refuses to be deleted while referred to.
/// </para>
/// <para>
/// That at most one source per quantity is chosen is kept by the year itself, not by an index:
/// switching the choice changes two rows, which a unique index could refuse halfway. Every change
/// of a source raises the version of its year, so two people cannot choose at the same time.
/// </para>
/// </remarks>
internal static class EigenverbrauchModel
{
    private const int EnumLength = 40;

    /// <summary>Readable in the database and in a backup: enums by name.</summary>
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<EigenverbrauchJahr>(entity =>
        {
            FahrtenModel.Table(entity, "EigenverbrauchJahre");
            entity.Property(e => e.Methode).HasConversion<string>().HasMaxLength(EnumLength);
            // The parameters of the valuation, as JSON in the text column that was kept for them: no change of the schema.
            entity.Property(e => e.EigenerWert)
                .HasColumnName("MethodeParameter")
                .HasMaxLength(EigenverbrauchJahr.MethodeParameterMaxLength)
                .HasConversion(
                    wert => wert == null ? null : JsonSerializer.Serialize(wert, SnapshotJson),
                    json => json == null ? null : JsonSerializer.Deserialize<EigenverbrauchEigenerWert>(json, SnapshotJson));
            entity.Property(e => e.Preisbestandteile).HasConversion<string>().HasMaxLength(200);
            entity.Property(e => e.PreisbestandteileBegruendung).HasMaxLength(Limits.Note);
            entity.Property(e => e.Umsatzsteuer).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Steuerschluessel).HasMaxLength(SteuerschluesselCode.MaxLength);
            entity.Property(e => e.UmsatzsteuerBegruendung).HasMaxLength(Limits.Note);
            entity.Property(e => e.Note).HasMaxLength(Limits.Note);
            entity.Property(e => e.ErgebnisKwh).HasPrecision(12, 3);
            entity.Property(e => e.ErgebnisPreis).HasPrecision(9, EigenverbrauchJahr.PreisDecimalPlaces);
            entity.Property(e => e.Snapshot).HasConversion(
                snapshot => snapshot == null ? null : JsonSerializer.Serialize(snapshot, SnapshotJson),
                json => json == null ? null : JsonSerializer.Deserialize<EigenverbrauchSnapshot>(json, SnapshotJson),
                new ValueComparer<EigenverbrauchSnapshot?>(
                    (left, right) => JsonSerializer.Serialize(left, SnapshotJson) == JsonSerializer.Serialize(right, SnapshotJson),
                    snapshot => JsonSerializer.Serialize(snapshot, SnapshotJson).GetHashCode(StringComparison.Ordinal),
                    snapshot => snapshot));
            entity.Property(e => e.AnhangDocumentId).HasMaxLength(Beleg.DocumentIdMaxLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            MandantReferences.Refers<EigenverbrauchJahr, Standort>(entity, nameof(EigenverbrauchJahr.StandortId));
            MandantReferences.Refers<EigenverbrauchJahr, Buchung>(entity, nameof(EigenverbrauchJahr.BuchungId));

            entity.HasMany(e => e.Quellen).WithOne()
                .HasForeignKey(nameof(IMandantOwned.MandantId), nameof(EigenverbrauchQuelle.EigenverbrauchJahrId))
                .HasPrincipalKey(nameof(IMandantOwned.MandantId), nameof(EigenverbrauchJahr.Id))
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(e => e.Quellen).HasField("_quellen").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
            entity.HasMany(e => e.Rechnungszeilen).WithOne()
                .HasForeignKey(nameof(IMandantOwned.MandantId), nameof(EigenverbrauchRechnungszeile.EigenverbrauchJahrId))
                .HasPrincipalKey(nameof(IMandantOwned.MandantId), nameof(EigenverbrauchJahr.Id))
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(e => e.Rechnungszeilen).HasField("_rechnungszeilen").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

            // One record per year and site; last year's record is found by the same key.
            entity.HasIndex(e => new { e.MandantId, e.Jahr, e.StandortId }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.BuchungId }).IsUnique().HasFilter("[BuchungId] IS NOT NULL");
        });

        builder.Entity<EigenverbrauchQuelle>(entity =>
        {
            FahrtenModel.Table(entity, "EigenverbrauchQuellen");
            entity.Property(e => e.Menge).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Kwh).HasPrecision(12, 3);
            entity.Property(e => e.ZaehlerstandBeginn).HasPrecision(12, 3);
            entity.Property(e => e.ZaehlerstandEnde).HasPrecision(12, 3);
            entity.Property(e => e.Note).HasMaxLength(Limits.Note);
        });

        builder.Entity<EigenverbrauchRechnungszeile>(entity =>
        {
            FahrtenModel.Table(entity, "EigenverbrauchRechnungszeilen");
            entity.Property(e => e.Kwh).HasPrecision(12, 3);
            entity.Property(e => e.Note).HasMaxLength(Limits.Note);
            MandantReferences.Refers<EigenverbrauchRechnungszeile, Geschaeftspartner>(entity, nameof(EigenverbrauchRechnungszeile.LieferantId));
            MandantReferences.Refers<EigenverbrauchRechnungszeile, Buchung>(entity, nameof(EigenverbrauchRechnungszeile.BuchungId));
            MandantReferences.Refers<EigenverbrauchRechnungszeile, Beleg>(entity, nameof(EigenverbrauchRechnungszeile.BelegId));
        });
    }
}
