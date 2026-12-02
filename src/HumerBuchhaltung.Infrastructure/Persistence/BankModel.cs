using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the bank statements (schema <c>core</c>): imports, their lines, assignments to Buchungen and learned rules.</summary>
/// <remarks>
/// Every reference is a pair (MandantId, Id), so that the database refuses one into another Mandant. An assignment names its
/// Buchung without a foreign key on purpose: a Vorschlag made from a line may be rejected (deleted) in the Eingang, and the
/// assignment then shows that its Buchung is gone. A line is unique per account by its fingerprint.
/// </remarks>
internal static class BankModel
{
    private const int EnumLength = 40;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Bankimport>(entity =>
        {
            FahrtenModel.Table(entity, "Bankimporte");
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.DateiPruefsumme).HasMaxLength(Bankimport.PruefsummeLength).IsFixedLength();
            entity.HasAlternateKey(e => new { e.MandantId, e.Id });
            MandantReferences.Refers<Bankimport, Bankkonto>(entity, nameof(Bankimport.BankkontoId));
            entity.HasIndex(e => new { e.MandantId, e.BankkontoId, e.DateiPruefsumme });
        });

        builder.Entity<Bankbewegung>(entity =>
        {
            FahrtenModel.Table(entity, "Bankbewegungen");
            entity.Property(e => e.Betrag).HasPrecision(18, 2);
            entity.Property(e => e.Waehrung).HasMaxLength(3).IsFixedLength();
            entity.Property(e => e.Text).HasMaxLength(Buchungstext.MaxLength);
            entity.Property(e => e.BankZeitstempel).HasMaxLength(Bankbewegung.ZeitstempelLength);
            entity.Property(e => e.Vorspann).HasMaxLength(Bankbewegung.KurzMaxLength);
            entity.Property(e => e.Gegenpartei).HasMaxLength(Bankbewegung.GegenparteiMaxLength);
            entity.Property(e => e.GegenIban).HasMaxLength(Bankbewegung.IbanMaxLength);
            entity.Property(e => e.GegenBic).HasMaxLength(Bankbewegung.BicMaxLength);
            entity.Property(e => e.Zahlungsreferenz).HasMaxLength(Bankbewegung.ReferenzMaxLength);
            entity.Property(e => e.Verwendungszweck).HasMaxLength(Bankbewegung.ReferenzMaxLength);
            entity.Property(e => e.Auftraggeberreferenz).HasMaxLength(Bankbewegung.KurzMaxLength);
            entity.Property(e => e.Mandat).HasMaxLength(Bankbewegung.KurzMaxLength);
            entity.Property(e => e.CreditorId).HasMaxLength(Bankbewegung.KurzMaxLength);
            entity.Property(e => e.Fingerabdruck).HasMaxLength(Bankfingerabdruck.Length).IsFixedLength();
            entity.Property(e => e.Stand).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Grund).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Notiz).HasMaxLength(Bankbewegung.NotizMaxLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            entity.Ignore(e => e.Teile);
            entity.HasAlternateKey(e => new { e.MandantId, e.Id });
            MandantReferences.Refers<Bankbewegung, Bankkonto>(entity, nameof(Bankbewegung.BankkontoId));
            MandantReferences.Refers<Bankbewegung, Bankimport>(entity, nameof(Bankbewegung.BankimportId));
            MandantReferences.Refers<Bankbewegung, Bankbewegung>(entity, nameof(Bankbewegung.RueckbuchungZuId));

            // The same line is imported once per account; lists go by account and day.
            entity.HasIndex(e => new { e.MandantId, e.BankkontoId, e.Fingerabdruck }).IsUnique();
            entity.HasIndex(e => new { e.MandantId, e.BankkontoId, e.Buchungsdatum });
        });

        builder.Entity<Bankzuordnung>(entity =>
        {
            FahrtenModel.Table(entity, "Bankzuordnungen");
            entity.Property(e => e.Betrag).HasPrecision(18, 2);
            entity.Property(e => e.VorherZahlungsweg).HasConversion<string>().HasMaxLength(EnumLength);
            MandantReferences.Refers<Bankzuordnung, Bankbewegung>(entity, nameof(Bankzuordnung.BankbewegungId));
            entity.HasIndex(e => new { e.MandantId, e.BuchungId });
        });

        builder.Entity<Bankregel>(entity =>
        {
            FahrtenModel.Table(entity, "Bankregeln");
            entity.Property(e => e.Merkmal).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Wert).HasMaxLength(Bankregel.MerkmalMaxLength);
            entity.Property(e => e.Ergebnis).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Grund).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Version).IsConcurrencyToken();
            MandantReferences.Refers<Bankregel, Geschaeftspartner>(entity, nameof(Bankregel.GeschaeftspartnerId));
            MandantReferences.Refers<Bankregel, Kategorie>(entity, nameof(Bankregel.KategorieId));

            // One rule per feature: learning again replaces it.
            entity.HasIndex(e => new { e.MandantId, e.Merkmal, e.Wert }).IsUnique();
        });
    }
}
