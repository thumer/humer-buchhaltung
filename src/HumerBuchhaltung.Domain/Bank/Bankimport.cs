using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>
/// One import of a statement into an account: who, when, from what kind of file, the days its lines span and how many were
/// new, known already or questionable (and of those, how many a person took anyway). The name of the file is not kept: the
/// bank puts the account number into it, and the checksum tells two files apart. Never changed after it is stored.
/// </summary>
public sealed class Bankimport : IBuchhaltungsdaten
{
    public const int PruefsummeLength = 64;

    private Bankimport()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid BankkontoId { get; private set; }

    public BankauszugArt Art { get; private set; }

    /// <summary>SHA-256 of the file as uploaded, hex.</summary>
    public string DateiPruefsumme { get; private set; } = string.Empty;

    /// <summary>The first and last Buchungsdatum of the lines of the file.</summary>
    public DateOnly Von { get; private set; }

    public DateOnly Bis { get; private set; }

    public int Zeilen { get; private set; }

    public int Neu { get; private set; }

    public int SchonVorhanden { get; private set; }

    /// <summary>Questionable lines of the file (<see cref="Dublettenstand.Fraglich"/>).</summary>
    public int Fraglich { get; private set; }

    /// <summary>Of the questionable lines, those a person imported anyway; counted in <see cref="Neu"/> too.</summary>
    public int FraglichUebernommen { get; private set; }

    public Guid ImportiertVon { get; private set; }

    public DateTimeOffset ImportiertAm { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Bankimport {Art} {Von:dd.MM.yyyy}–{Bis:dd.MM.yyyy}");

    public static Bankimport Create(
        Guid id,
        Guid mandantId,
        Guid bankkontoId,
        BankauszugArt art,
        string dateiPruefsumme,
        DateOnly von,
        DateOnly bis,
        int zeilen,
        int neu,
        int schonVorhanden,
        int fraglich,
        int fraglichUebernommen,
        Confirmation durch)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(dateiPruefsumme?.Length ?? 0, PruefsummeLength);
        ArgumentOutOfRangeException.ThrowIfNegative(neu);
        ArgumentOutOfRangeException.ThrowIfNegative(schonVorhanden);
        ArgumentOutOfRangeException.ThrowIfNegative(fraglich);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fraglichUebernommen, fraglich);
        ArgumentOutOfRangeException.ThrowIfNotEqual(neu - fraglichUebernommen + schonVorhanden + fraglich, zeilen);
        if (bis < von || id == Guid.Empty || mandantId == Guid.Empty || bankkontoId == Guid.Empty)
        {
            throw new ArgumentException("An import names its account and spans at least one day.", nameof(von));
        }

        return new Bankimport
        {
            Id = id,
            MandantId = mandantId,
            BankkontoId = bankkontoId,
            Art = art,
            DateiPruefsumme = dateiPruefsumme!,
            Von = von,
            Bis = bis,
            Zeilen = zeilen,
            Neu = neu,
            SchonVorhanden = schonVorhanden,
            Fraglich = fraglich,
            FraglichUebernommen = fraglichUebernommen,
            ImportiertVon = durch.UserId,
            ImportiertAm = durch.At,
        };
    }
}

/// <summary>
/// A bank line paid (part of) a Buchung: <see cref="Betrag"/> of the line, with the sign of the line, belongs to that
/// Buchung. A line may pay several Buchungen of one partner (Sammelzahlung), several lines one Buchung (Teilzahlung).
/// <see cref="ZahlungGesetzt"/> says whether this step recorded the payment on the Buchung – then taking it back restores
/// <see cref="VorherZahlungsdatum"/> and <see cref="VorherZahlungsweg"/> through the books. The Buchung is named without a
/// foreign key on purpose: a Vorschlag made from a line can be rejected (deleted) in the Eingang, and the line then counts
/// as open again.
/// </summary>
public sealed class Bankzuordnung : IBuchhaltungsdaten
{
    private Bankzuordnung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid BankbewegungId { get; private set; }

    public Guid BuchungId { get; private set; }

    /// <summary>The invoice whose Buchung it is, when the payment was confirmed on the invoice.</summary>
    public Guid? RechnungId { get; private set; }

    public decimal Betrag { get; private set; }

    public bool ZahlungGesetzt { get; private set; }

    public DateOnly? VorherZahlungsdatum { get; private set; }

    public Zahlungsweg? VorherZahlungsweg { get; private set; }

    public Guid ZugeordnetVon { get; private set; }

    public DateTimeOffset ZugeordnetAm { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Zuordnung {Betrag:0.00} zur Buchung {BuchungId}");

    public static Bankzuordnung Create(
        Guid id,
        Guid mandantId,
        Guid bankbewegungId,
        Guid buchungId,
        Guid? rechnungId,
        decimal betrag,
        bool zahlungGesetzt,
        DateOnly? vorherZahlungsdatum,
        Zahlungsweg? vorherZahlungsweg,
        Confirmation durch)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || bankbewegungId == Guid.Empty || buchungId == Guid.Empty)
        {
            throw new ArgumentException("An assignment names its line and its Buchung.", nameof(id));
        }

        if (betrag == 0m || betrag != decimal.Round(betrag, 2))
        {
            throw new ArgumentOutOfRangeException(nameof(betrag), "An assignment carries whole cents, never zero.");
        }

        return new Bankzuordnung
        {
            Id = id,
            MandantId = mandantId,
            BankbewegungId = bankbewegungId,
            BuchungId = buchungId,
            RechnungId = rechnungId,
            Betrag = betrag,
            ZahlungGesetzt = zahlungGesetzt,
            VorherZahlungsdatum = zahlungGesetzt ? vorherZahlungsdatum : null,
            VorherZahlungsweg = zahlungGesetzt ? vorherZahlungsweg : null,
            ZugeordnetVon = durch.UserId,
            ZugeordnetAm = durch.At,
        };
    }
}
