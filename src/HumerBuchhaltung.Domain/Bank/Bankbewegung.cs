using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>Where a bank line stands.</summary>
public enum BankbewegungStand
{
    /// <summary>Not cleared yet: no Buchung, no Vorschlag, not marked as no business transaction.</summary>
    Offen,

    /// <summary>Assigned to one or more Buchungen (<see cref="Bankzuordnung"/>), confirmed by a person.</summary>
    Zugeordnet,

    /// <summary>A Vorschlag made from it waits in the Eingang; confirming it there makes the line assigned.</summary>
    ImEingang,

    /// <summary>A person said it is no business transaction (private, a transfer between own accounts, a returned payment).</summary>
    KeinGeschaeftsfall,
}

/// <summary>Why a bank line is no business transaction.</summary>
public enum KeinGeschaeftsfallGrund
{
    /// <summary>Money taken out for private use or put in from private money (Privatentnahme, Privateinlage).</summary>
    Privat,

    /// <summary>A transfer between accounts of the same Mandant.</summary>
    Umbuchung,

    /// <summary>The payment came back (returned debit); the line and the one it reverses cancel each other.</summary>
    Rueckbuchung,

    Sonstiges,
}

/// <summary>
/// One line of a bank statement of an account of the Mandant, as imported: the day, the Valuta, the amount (negative for
/// money going out), the text and its labelled parts, and the fingerprint that recognises it in later files. Where it
/// stands (<see cref="Stand"/>) changes only by a person's step; the line itself is never changed.
/// </summary>
public sealed class Bankbewegung : IBuchhaltungsdaten
{
    public const int GegenparteiMaxLength = 200;
    public const int IbanMaxLength = 34;
    public const int BicMaxLength = 11;
    public const int ReferenzMaxLength = 500;
    public const int KurzMaxLength = 200;
    public const int ZeitstempelLength = 23;
    public const int NotizMaxLength = 500;

    private static readonly CultureInfo Austrian = CultureInfo.GetCultureInfo("de-AT");

    private Bankbewegung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid BankkontoId { get; private set; }

    /// <summary>The import that brought the line.</summary>
    public Guid BankimportId { get; private set; }

    public DateOnly Buchungsdatum { get; private set; }

    public DateOnly? Valuta { get; private set; }

    public decimal Betrag { get; private set; }

    public string Waehrung { get; private set; } = "EUR";

    public string Text { get; private set; } = string.Empty;

    /// <summary>The time stamp of the bank (CSV only), as written there.</summary>
    public string? BankZeitstempel { get; private set; }

    public string? Vorspann { get; private set; }

    public string? Gegenpartei { get; private set; }

    public string? GegenIban { get; private set; }

    public string? GegenBic { get; private set; }

    public string? Zahlungsreferenz { get; private set; }

    public string? Verwendungszweck { get; private set; }

    public string? Auftraggeberreferenz { get; private set; }

    public string? Mandat { get; private set; }

    public string? CreditorId { get; private set; }

    /// <summary>See <see cref="Bankfingerabdruck"/>; unique per account.</summary>
    public string Fingerabdruck { get; private set; } = string.Empty;

    public BankbewegungStand Stand { get; private set; }

    /// <summary>With <see cref="BankbewegungStand.KeinGeschaeftsfall"/>: why.</summary>
    public KeinGeschaeftsfallGrund? Grund { get; private set; }

    /// <summary>A person's note, for example what a private withdrawal was for.</summary>
    public string? Notiz { get; private set; }

    /// <summary>With <see cref="BankbewegungStand.ImEingang"/>: the Vorschlag made from the line.</summary>
    public Guid? VorschlagBuchungId { get; private set; }

    /// <summary>A returned payment: the line it reverses (both lines name each other).</summary>
    public Guid? RueckbuchungZuId { get; private set; }

    public Guid? GeklaertVon { get; private set; }

    public DateTimeOffset? GeklaertAm { get; private set; }

    /// <summary>Grows with every step; a step based on an older version is refused.</summary>
    public int Version { get; private set; }

    public string DisplayLabel => string.Create(Austrian, $"Bankzeile vom {Buchungsdatum:dd.MM.yyyy} über {Betrag:#,##0.00} €");

    /// <summary>The labelled parts as read, for the rules that look at them.</summary>
    public BankzeileTeile Teile => new(Vorspann, Gegenpartei, GegenIban, GegenBic, Zahlungsreferenz, Verwendungszweck, Auftraggeberreferenz, Mandat, CreditorId);

    public static Bankbewegung Erfassen(Guid id, Guid mandantId, Guid bankkontoId, Guid bankimportId, Bankzeile zeile, string fingerabdruck)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        if (id == Guid.Empty || mandantId == Guid.Empty || bankkontoId == Guid.Empty || bankimportId == Guid.Empty)
        {
            throw new ArgumentException("A bank line needs its ID, Mandant, account and import.", nameof(id));
        }

        if (fingerabdruck is not { Length: Bankfingerabdruck.Length })
        {
            throw new ArgumentException("A bank line needs its fingerprint.", nameof(fingerabdruck));
        }

        if (zeile.Betrag != decimal.Round(zeile.Betrag, 2) || zeile.Text.Length > Buchungstext.MaxLength)
        {
            throw new ArgumentException("Bank lines carry whole cents and a text of at most the length kept.", nameof(zeile));
        }

        var teile = zeile.Teile;
        return new Bankbewegung
        {
            Id = id,
            MandantId = mandantId,
            BankkontoId = bankkontoId,
            BankimportId = bankimportId,
            Buchungsdatum = zeile.Buchungsdatum,
            Valuta = zeile.Valuta,
            Betrag = zeile.Betrag,
            Waehrung = zeile.Waehrung,
            Text = zeile.Text,
            BankZeitstempel = Kurz(zeile.BankZeitstempel, ZeitstempelLength),
            Vorspann = Kurz(teile.Vorspann, KurzMaxLength),
            Gegenpartei = Kurz(teile.Gegenpartei, GegenparteiMaxLength),
            GegenIban = teile.GegenIban is { Length: <= IbanMaxLength } iban ? iban : null,
            GegenBic = teile.GegenBic is { Length: <= BicMaxLength } bic ? bic : null,
            Zahlungsreferenz = Kurz(teile.Zahlungsreferenz, ReferenzMaxLength),
            Verwendungszweck = Kurz(teile.Verwendungszweck, ReferenzMaxLength),
            Auftraggeberreferenz = Kurz(teile.Auftraggeberreferenz, KurzMaxLength),
            Mandat = Kurz(teile.Mandat, KurzMaxLength),
            CreditorId = Kurz(teile.CreditorId, KurzMaxLength),
            Fingerabdruck = fingerabdruck,
            Stand = BankbewegungStand.Offen,
        };
    }

    /// <summary>Open → assigned to Buchungen; the assignments themselves are <see cref="Bankzuordnung"/> records.</summary>
    public void Zuordnen(Confirmation durch)
    {
        EnsureOffen();
        Stand = BankbewegungStand.Zugeordnet;
        Geklaert(durch);
    }

    /// <summary>Open → a Vorschlag made from the line waits in the Eingang.</summary>
    public void InDenEingang(Guid vorschlagBuchungId, Confirmation durch)
    {
        EnsureOffen();
        if (vorschlagBuchungId == Guid.Empty)
        {
            throw new ArgumentException("The Vorschlag is named.", nameof(vorschlagBuchungId));
        }

        Stand = BankbewegungStand.ImEingang;
        VorschlagBuchungId = vorschlagBuchungId;
        Geklaert(durch);
    }

    /// <summary>Open → no business transaction, with the reason and an optional note.</summary>
    public void KeinGeschaeftsfall(KeinGeschaeftsfallGrund grund, string? notiz, Confirmation durch)
    {
        EnsureOffen();
        if (!Enum.IsDefined(grund) || grund == KeinGeschaeftsfallGrund.Rueckbuchung)
        {
            throw new ArgumentException("A returned payment names the line it reverses; see AlsRueckbuchung.", nameof(grund));
        }

        Stand = BankbewegungStand.KeinGeschaeftsfall;
        Grund = grund;
        Notiz = Kurz(notiz, NotizMaxLength);
        Geklaert(durch);
    }

    /// <summary>Open → no business transaction because it reverses <paramref name="gegenzeile"/> (or is reversed by it).</summary>
    public void AlsRueckbuchung(Bankbewegung gegenzeile, Confirmation durch)
    {
        ArgumentNullException.ThrowIfNull(gegenzeile);
        if (gegenzeile.Id == Id || gegenzeile.BankkontoId != BankkontoId || gegenzeile.Betrag != -Betrag)
        {
            throw new ArgumentException("A returned payment reverses another line of the same account with the opposite amount.", nameof(gegenzeile));
        }

        EnsureOffen();
        Stand = BankbewegungStand.KeinGeschaeftsfall;
        Grund = KeinGeschaeftsfallGrund.Rueckbuchung;
        RueckbuchungZuId = gegenzeile.Id;
        Geklaert(durch);
    }

    /// <summary>Back to open, whatever it was: the caller has taken back what hangs on it (assignments, the Vorschlag).</summary>
    public void Oeffnen()
    {
        Stand = BankbewegungStand.Offen;
        Grund = null;
        Notiz = null;
        VorschlagBuchungId = null;
        RueckbuchungZuId = null;
        GeklaertVon = null;
        GeklaertAm = null;
        Version++;
    }

    private void EnsureOffen()
    {
        if (Stand != BankbewegungStand.Offen)
        {
            throw new RuleViolationException(RuleViolation.InvalidStatusTransition, "Only an open bank line is cleared; take the step back first.");
        }
    }

    private void Geklaert(Confirmation durch)
    {
        if (durch.UserId == Guid.Empty)
        {
            throw new ArgumentException("A step on a bank line names the person who made it.", nameof(durch));
        }

        GeklaertVon = durch.UserId;
        GeklaertAm = durch.At;
        Version++;
    }

    private static string? Kurz(string? text, int maxLength) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Length <= maxLength ? text.Trim() : text[..maxLength].Trim();
}
