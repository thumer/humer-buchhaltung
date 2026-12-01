using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>Tables of the outgoing invoices and the Vermittlungsfälle (schema <c>core</c>), and the invoice settings.</summary>
/// <remarks>
/// <para>
/// As in the books, every reference between records of a Mandant is a pair (MandantId, Id), so the database itself refuses
/// an invoice that points to a customer, Buchung, Beleg or case of another Mandant, and no reference deletes what it points
/// to. The lines are part of their invoice.
/// </para>
/// <para>
/// The database keeps the numbers unique per Mandant (as text, and as year with running number), a Buchung on at most one
/// invoice, an invoice cancelled at most once, and a case settled either by an invoice or by a credit note, never both. That
/// a case is on at most one issued invoice holds by construction: the case names the one invoice that settles it, and its
/// version guards against two invoices setting it at the same moment.
/// </para>
/// </remarks>
internal static class RechnungenModel
{
    private const int EnumLength = 20;

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Rechnung>(entity =>
        {
            FahrtenModel.Table(entity, "Rechnungen");
            entity.Property(e => e.Art).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Nummer).HasMaxLength(Rechnung.NummerMaxLength);
            entity.Property(e => e.Betreff).HasMaxLength(Limits.Text);
            entity.Property(e => e.Text).HasMaxLength(Limits.Note);
            entity.Property(e => e.EmpfaengerName).HasMaxLength(Limits.Text);
            entity.Property(e => e.EmpfaengerZusatz).HasMaxLength(Limits.Text);
            entity.Property(e => e.EmpfaengerStrasse).HasMaxLength(Limits.Text);
            entity.Property(e => e.EmpfaengerPlz).HasMaxLength(10);
            entity.Property(e => e.EmpfaengerOrt).HasMaxLength(Limits.Name);
            entity.Property(e => e.EmpfaengerLand).HasMaxLength(2);
            entity.Property(e => e.EmpfaengerUid).HasMaxLength(20);
            entity.Property(e => e.Umsatzsteuer).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.Befreiungshinweis).HasMaxLength(Limits.Text);
            entity.Property(e => e.Zahlungsweg).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Version).IsConcurrencyToken();

            MandantReferences.Refers<Rechnung, Geschaeftspartner>(entity, nameof(Rechnung.GeschaeftspartnerId));
            MandantReferences.Refers<Rechnung, Buchung>(entity, nameof(Rechnung.BuchungId));
            MandantReferences.Refers<Rechnung, Beleg>(entity, nameof(Rechnung.BelegId));
            MandantReferences.Refers<Rechnung, Rechnung>(entity, nameof(Rechnung.StornoVonId));
            MandantReferences.Refers<Rechnung, Rechnung>(entity, nameof(Rechnung.KorrekturVonId));

            entity.HasMany(e => e.Positionen).WithOne()
                .HasForeignKey(nameof(IMandantOwned.MandantId), nameof(RechnungPosition.RechnungId))
                .HasPrincipalKey(nameof(IMandantOwned.MandantId), nameof(Rechnung.Id))
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(e => e.Positionen).HasField("_positionen").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

            // A number is given once in a Mandant; a running number once in its year.
            entity.HasIndex(e => new { e.MandantId, e.Nummer }).IsUnique().HasFilter("[Nummer] IS NOT NULL");
            entity.HasIndex(e => new { e.MandantId, e.NummerJahr, e.NummerLaufend }).IsUnique().HasFilter("[NummerLaufend] IS NOT NULL");

            // An invoice is cancelled at most once; a Buchung belongs to at most one invoice.
            entity.HasIndex(e => new { e.MandantId, e.StornoVonId }).IsUnique().HasFilter("[StornoVonId] IS NOT NULL");
            entity.HasIndex(e => new { e.MandantId, e.BuchungId }).IsUnique().HasFilter("[BuchungId] IS NOT NULL");
            entity.HasIndex(e => new { e.MandantId, e.Status });
        });

        builder.Entity<RechnungPosition>(entity =>
        {
            entity.ToTable("RechnungPositionen", "core");
            entity.HasKey(e => new { e.RechnungId, e.Nr });
            entity.Property(e => e.Nr).ValueGeneratedNever();
            entity.HasOne<Mandant>().WithMany().HasForeignKey(e => e.MandantId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(e => e.Bezeichnung).HasMaxLength(Limits.Text);
            entity.Property(e => e.Menge).HasPrecision(12, 3);
            entity.Property(e => e.Einheit).HasMaxLength(RechnungPosition.EinheitMaxLength);
            entity.Property(e => e.Steuerschluessel).HasMaxLength(SteuerschluesselCode.MaxLength);
            entity.Property(e => e.Auftragsnummer).HasMaxLength(Limits.Number);
            entity.Property(e => e.ProvisionssatzProzent).HasPrecision(5, 2);
            entity.Property(e => e.SteuersatzProzent).HasPrecision(5, 2);
            MandantReferences.Refers<RechnungPosition, Kategorie>(entity, nameof(RechnungPosition.KategorieId));
            MandantReferences.Refers<RechnungPosition, Vermittlungsfall>(entity, nameof(RechnungPosition.VermittlungsfallId));
        });

        builder.Entity<Vermittlungsfall>(entity =>
        {
            FahrtenModel.Table(entity, "Vermittlungsfaelle");
            entity.Property(e => e.Bezeichnung).HasMaxLength(Limits.Text);
            entity.Property(e => e.Endkunde).HasMaxLength(Limits.Text);
            entity.Property(e => e.EndkundeOrt).HasMaxLength(Limits.Name);
            entity.Property(e => e.Auftragsnummer).HasMaxLength(Limits.Number);
            entity.Property(e => e.ProvisionssatzProzent).HasPrecision(5, 2);
            entity.Property(e => e.Stand).HasConversion<string>().HasMaxLength(EnumLength);
            entity.Property(e => e.Notiz).HasMaxLength(Limits.Note);
            entity.Property(e => e.Version).IsConcurrencyToken();
            entity.Ignore(e => e.Provision);

            MandantReferences.Refers<Vermittlungsfall, Geschaeftspartner>(entity, nameof(Vermittlungsfall.AuftraggeberId));
            MandantReferences.Refers<Vermittlungsfall, Rechnung>(entity, nameof(Vermittlungsfall.RechnungId));
            MandantReferences.Refers<Vermittlungsfall, Buchung>(entity, nameof(Vermittlungsfall.GutschriftBuchungId));

            // Settled by an own invoice or by the installer's credit note, never by both.
            entity.ToTable(table => table.HasCheckConstraint("CK_Vermittlungsfaelle_EineAbrechnung", "[RechnungId] IS NULL OR [GutschriftBuchungId] IS NULL"));
            entity.HasIndex(e => new { e.MandantId, e.AuftraggeberId });
        });

        builder.Entity<Rechnungseinstellungen>(entity =>
        {
            StammdatenModel.Table(entity, "Rechnungseinstellungen");
            entity.Property(e => e.Nummernmuster).HasMaxLength(Nummernkreis.MusterMaxLength);
            entity.Property(e => e.Schlusstext).HasMaxLength(Limits.Note);
            entity.HasOne<Kategorie>().WithMany().HasForeignKey(e => e.KategorieId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Bankkonto>().WithMany().HasForeignKey(e => e.BankkontoId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
