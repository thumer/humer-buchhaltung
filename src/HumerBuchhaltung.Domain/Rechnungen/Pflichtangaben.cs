using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Rechnungen;

/// <summary>What is missing or wrong before an invoice can be issued. The screens turn each into a sentence that says where to fix it.</summary>
public enum PflichtangabeCode
{
    /// <summary>No rule set for the year of the invoice date: no rates, no Kleinunternehmer rule.</summary>
    KeinRegelwerk,

    /// <summary>
    /// A Kleinunternehmer invoice dated in a year whose Kleinunternehmerregelung the application does not model (2024, see
    /// <see cref="Rechnungsregeln.Kleinunternehmer"/>): neither the limit nor the note on the exemption is known.
    /// </summary>
    KleinunternehmerOhneRegel,

    /// <summary>No Steuerprofil on the invoice date: whether Umsatzsteuer is charged is unknown.</summary>
    KeinSteuerprofil,

    /// <summary>The Steuerprofil says „kein Unternehmer“: such a Mandant writes no invoices.</summary>
    KeinUnternehmer,

    /// <summary>The issuer's name towards the tax office is missing (§ 11 Abs. 1 Z 3 lit. a UStG).</summary>
    AusstellerName,

    /// <summary>The issuer's address is incomplete (§ 11 Abs. 1 Z 3 lit. a UStG).</summary>
    AusstellerAnschrift,

    /// <summary>The issuer's UID is missing although it makes taxable supplies with Vorsteuerabzug (§ 11 Abs. 1 Z 3 lit. i UStG).</summary>
    AusstellerUid,

    /// <summary>No bank account for the payment note: the customer would not know where to pay.</summary>
    Bankkonto,

    /// <summary>No customer chosen.</summary>
    Empfaenger,

    /// <summary>The customer's address is incomplete (§ 11 Abs. 1 Z 3 lit. b UStG; not required on a reduced invoice).</summary>
    EmpfaengerAnschrift,

    /// <summary>Above 10.000 € gross the UID of a business customer belongs on the invoice (§ 11 Abs. 1 Z 3 lit. b UStG). A hint: a private customer has none.</summary>
    EmpfaengerUid,

    /// <summary>The day or period of the service is missing (§ 11 Abs. 1 Z 3 lit. d UStG).</summary>
    Leistungszeitraum,

    /// <summary>The invoice has no line.</summary>
    KeinePosition,

    /// <summary>A line does not say what was rendered (§ 11 Abs. 1 Z 3 lit. c UStG).</summary>
    PositionBezeichnung,

    /// <summary>A line has no Kategorie to be booked with.</summary>
    PositionKategorie,

    /// <summary>A line's Steuerschlüssel does not fit how the Mandant is taxed on the invoice date.</summary>
    PositionSteuerschluessel,

    /// <summary>The total is not above zero; a reduction is a Stornorechnung.</summary>
    BetragNichtPositiv,

    /// <summary>A case on the invoice has no order and commission yet, or is settled already.</summary>
    FallNichtAbrechenbar,

    /// <summary>A case on the invoice belongs to another Auftraggeber than the customer.</summary>
    FallAndererAuftraggeber,

    /// <summary>With this invoice the turnover of the year reaches the warning level of the Kleinunternehmer limit. A hint.</summary>
    KleinunternehmerNaehertSich,

    /// <summary>With this invoice the turnover passes the limit, not its tolerance: still exempt this year, not next year. A hint.</summary>
    KleinunternehmerGrenzeUeberschritten,

    /// <summary>
    /// With this invoice the turnover passes the limit plus tolerance: the exemption ends with this very turnover (UStR 2000
    /// Rz 996). Issued without Umsatzsteuer only when confirmed.
    /// </summary>
    KleinunternehmerToleranzUeberschritten,

    /// <summary>The turnover of the previous year passed the limit: no exemption this year. Issued without Umsatzsteuer only when confirmed.</summary>
    KleinunternehmerVorjahr,
}

/// <summary>One finding: its code, the field of the draft it belongs to, and whether it keeps the invoice from being issued.</summary>
public sealed record Pflichtangabe(PflichtangabeCode Code, string Field, bool Blockiert);

/// <summary>The issuer as the Stammdaten of the Mandant describe it.</summary>
public sealed record AusstellerAngaben(string? Name, string? Strasse, string? Plz, string? Ort, string? Uid, bool HatBankkonto);

/// <summary>The customer as its Geschäftspartner describes it.</summary>
public sealed record EmpfaengerAngaben(string? Name, string? Strasse, string? Plz, string? Ort, string? Uid);

/// <summary>A line as far as the check needs it.</summary>
public sealed record PositionAngaben(string? Bezeichnung, string? Steuerschluessel, bool HatKategorie);

/// <summary>Everything the check of an invoice reads; <see cref="Regeln"/> is null for a year without rule set.</summary>
public sealed record RechnungsPruefung(
    Rechnungsregeln? Regeln,
    UmsatzsteuerStatus? Status,
    AusstellerAngaben Aussteller,
    EmpfaengerAngaben? Empfaenger,
    DateOnly? LeistungBis,
    IReadOnlyList<PositionAngaben> Positionen,
    decimal Brutto);

/// <summary>
/// The mandatory details of an invoice (§ 11 UStG 1994, RIS, version in force since 24 December 2025; UStR 2000 Rz 1537–1556
/// and 1625–1627), checked before it is issued.
/// <list type="bullet">
/// <item><b>Normal invoice</b> (§ 11 Abs. 1 Z 3): name and address of issuer and recipient (lit. a, b), what was rendered
/// (lit. c), day or period of the service (lit. d), Entgelt and rate or the note on the exemption (lit. e), the tax (lit. f),
/// the date of issue (lit. g), a running number (lit. h), the issuer's UID when it makes supplies with Vorsteuerabzug
/// (lit. i), the recipient's UID above 10.000 € gross for a business customer (lit. b, Rz 1554).</item>
/// <item><b>Reduced invoice</b> (§ 11 Abs. 6): up to 400 € gross (Kleinbetragsrechnung), and since 2025 every invoice of a
/// Kleinunternehmer whatever its amount (Rz 1627), needs only the issuer, what and when, the amount and the rate or note.
/// Recipient, number and UIDs are not required there; the application still prints and numbers what it has, which is
/// allowed (Rz 1550) and keeps one number range.</item>
/// <item><b>Kleinunternehmer</b>: no UID of the issuer is needed (no Vorsteuerabzug, lit. i; WKO), no tax is shown – a
/// Kleinunternehmer that shows tax owes it (§ 11 Abs. 12) – and the note on the exemption is printed.</item>
/// </list>
/// The date of issue and the number are given by issuing itself; the bank account is no legal requirement, but without it the
/// customer would not know where to pay, so it is required here too.
/// </summary>
public static class Pflichtangaben
{
    public static IReadOnlyList<Pflichtangabe> Pruefen(RechnungsPruefung pruefung)
    {
        ArgumentNullException.ThrowIfNull(pruefung);
        var befunde = new List<Pflichtangabe>();
        void Fehlt(PflichtangabeCode code, string field, bool blockiert = true) => befunde.Add(new Pflichtangabe(code, field, blockiert));

        if (pruefung.Regeln is { Kleinunternehmer: null } && pruefung.Status == UmsatzsteuerStatus.Kleinunternehmer)
        {
            Fehlt(PflichtangabeCode.KleinunternehmerOhneRegel, "rechnungsdatum");
        }

        if (pruefung.Regeln is null)
        {
            Fehlt(PflichtangabeCode.KeinRegelwerk, "rechnungsdatum");
        }

        switch (pruefung.Status)
        {
            case null:
                Fehlt(PflichtangabeCode.KeinSteuerprofil, "rechnungsdatum");
                break;
            case UmsatzsteuerStatus.KeinUnternehmer:
                Fehlt(PflichtangabeCode.KeinUnternehmer, "rechnungsdatum");
                break;
            default:
                break;
        }

        var aussteller = pruefung.Aussteller;
        if (Checker.Clean(aussteller.Name) is null)
        {
            Fehlt(PflichtangabeCode.AusstellerName, "aussteller.name");
        }

        if (new[] { aussteller.Strasse, aussteller.Plz, aussteller.Ort }.Any(teil => Checker.Clean(teil) is null))
        {
            Fehlt(PflichtangabeCode.AusstellerAnschrift, "aussteller.anschrift");
        }

        if (pruefung.Status == UmsatzsteuerStatus.Regelbesteuerung && Checker.Clean(aussteller.Uid) is null)
        {
            Fehlt(PflichtangabeCode.AusstellerUid, "aussteller.uid");
        }

        if (!aussteller.HatBankkonto)
        {
            Fehlt(PflichtangabeCode.Bankkonto, "einstellungen.bankkontoId");
        }

        var reduziert = pruefung.Status == UmsatzsteuerStatus.Kleinunternehmer || (pruefung.Regeln?.IstKleinbetrag(pruefung.Brutto) ?? false);
        if (pruefung.Empfaenger is not { } empfaenger || Checker.Clean(empfaenger.Name) is null)
        {
            Fehlt(PflichtangabeCode.Empfaenger, "geschaeftspartnerId");
        }
        else
        {
            if (new[] { empfaenger.Strasse, empfaenger.Plz, empfaenger.Ort }.Any(teil => Checker.Clean(teil) is null))
            {
                Fehlt(PflichtangabeCode.EmpfaengerAnschrift, "geschaeftspartnerId", blockiert: !reduziert);
            }

            if (!reduziert && pruefung.Regeln is { } regeln && regeln.BrauchtEmpfaengerUid(pruefung.Brutto) && Checker.Clean(empfaenger.Uid) is null)
            {
                Fehlt(PflichtangabeCode.EmpfaengerUid, "geschaeftspartnerId", blockiert: false);
            }
        }

        if (pruefung.LeistungBis is null)
        {
            Fehlt(PflichtangabeCode.Leistungszeitraum, "leistungBis");
        }

        if (pruefung.Positionen.Count == 0)
        {
            Fehlt(PflichtangabeCode.KeinePosition, "positionen");
        }

        for (var index = 0; index < pruefung.Positionen.Count; index++)
        {
            var position = pruefung.Positionen[index];
            var prefix = string.Create(CultureInfo.InvariantCulture, $"positionen.{index}");
            if (Checker.Clean(position.Bezeichnung) is null)
            {
                Fehlt(PflichtangabeCode.PositionBezeichnung, $"{prefix}.bezeichnung");
            }

            if (!position.HatKategorie)
            {
                Fehlt(PflichtangabeCode.PositionKategorie, $"{prefix}.kategorieId");
            }

            if (pruefung.Status is { } status && Checker.Clean(position.Steuerschluessel) is { } code && !Rechnungssteuer.Erlaubt(status, code))
            {
                Fehlt(PflichtangabeCode.PositionSteuerschluessel, $"{prefix}.steuerschluessel");
            }
        }

        if (pruefung.Positionen.Count > 0 && pruefung.Brutto <= 0m)
        {
            Fehlt(PflichtangabeCode.BetragNichtPositiv, "positionen");
        }

        return befunde;
    }

    /// <summary>The codes a person may confirm away (<see cref="Kleinunternehmergrenze"/>): issuing without Umsatzsteuer all the same.</summary>
    public static bool IstBestaetigbar(PflichtangabeCode code) =>
        code is PflichtangabeCode.KleinunternehmerToleranzUeberschritten or PflichtangabeCode.KleinunternehmerVorjahr;

    /// <summary>
    /// What the invoice of a Kleinunternehmer means for the limit of its year (§ 6 Abs. 1 Z 27 UStG; UStR 2000 Rz 996):
    /// <paramref name="stand"/> is the counter of the year of its service without it, <paramref name="brutto"/> its amount.
    /// <list type="bullet">
    /// <item>Reaching the warning level or passing the limit within the tolerance: a hint. Within the tolerance the exemption
    /// stays to the end of the year and ends with the next year.</item>
    /// <item>Passing limit plus tolerance: the exemption ends with this turnover, in its full amount, and applies to nothing
    /// performed later; earlier turnovers of the year stay exempt (Rz 996, example 2). Blocking unless confirmed: the
    /// invoice belongs under Regelbesteuerung, with Umsatzsteuer – the Steuerprofil is changed first. Confirming is for a
    /// counter that is too high (a Hilfsgeschäft, which does not count, is in it).</item>
    /// <item>The previous year passed the limit: no exemption this year at all. Blocking unless confirmed, as above.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<Pflichtangabe> Kleinunternehmergrenze(KleinunternehmerStand stand, decimal brutto)
    {
        ArgumentNullException.ThrowIfNull(stand);
        var regel = stand.Regel;
        var danach = stand.Umsatz + brutto;
        var befunde = new List<Pflichtangabe>();
        if (stand.VorjahrUeberschritten)
        {
            befunde.Add(new Pflichtangabe(PflichtangabeCode.KleinunternehmerVorjahr, "grenzeBestaetigt", true));
        }

        if (danach > regel.Toleranzgrenze)
        {
            befunde.Add(new Pflichtangabe(PflichtangabeCode.KleinunternehmerToleranzUeberschritten, "grenzeBestaetigt", true));
        }
        else if (danach > regel.Umsatzgrenze)
        {
            befunde.Add(new Pflichtangabe(PflichtangabeCode.KleinunternehmerGrenzeUeberschritten, "grenzeBestaetigt", false));
        }
        else if (danach >= regel.Warngrenze)
        {
            befunde.Add(new Pflichtangabe(PflichtangabeCode.KleinunternehmerNaehertSich, "grenzeBestaetigt", false));
        }

        return befunde;
    }
}

/// <summary>Which Steuerschlüssel an invoice may carry, by how the Mandant is taxed on its date.</summary>
public static class Rechnungssteuer
{
    /// <summary>The key a line gets when none is chosen: „KU“ for a Kleinunternehmer, 20 % otherwise; null where no invoice is written.</summary>
    public static string? Standard(UmsatzsteuerStatus status) => status switch
    {
        UmsatzsteuerStatus.Kleinunternehmer => RegelwerkBausteine.Kleinunternehmer,
        UmsatzsteuerStatus.Regelbesteuerung => "USt20",
        _ => null,
    };

    /// <summary>The keys allowed: only „KU“ for a Kleinunternehmer (it must not show tax), 20 % and 10 % under Regelbesteuerung.</summary>
    public static IReadOnlyList<string> Erlaubte(UmsatzsteuerStatus status) => status switch
    {
        UmsatzsteuerStatus.Kleinunternehmer => [RegelwerkBausteine.Kleinunternehmer],
        UmsatzsteuerStatus.Regelbesteuerung => ["USt20", "USt10"],
        _ => [],
    };

    public static bool Erlaubt(UmsatzsteuerStatus status, string code) => Erlaubte(status).Contains(code, StringComparer.Ordinal);
}
