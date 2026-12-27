using System.Globalization;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Eigenverbrauch;

/// <summary>
/// Calculates the Eigenverbrauch of a year and site and checks it for plausibility. Pure: everything comes in through
/// <see cref="EigenverbrauchGrundlagen"/>. The valuation is a choice per year (<see cref="Bewertungsmethode"/>): an own value
/// per kWh with its source – the family's way, who take the average feed-in price of the year from their portal –, or the
/// purchase price from the supplier's invoices. The rules:
/// <list type="bullet">
/// <item><b>Quantities</b>: each quantity counts with its chosen source. Site consumption = Zukauf + Erzeugung − Verkauf;
/// self-consumed PV electricity (Eigenverbrauch) = Erzeugung − Verkauf.</item>
/// <item><b>Own value</b>: the value in Cent as entered (up to three decimals); no invoices are needed. Entered invoices
/// are shown with the purchase price they would give and the amount with it, for comparison only.</item>
/// <item><b>Which invoice lines count</b> for the purchase price: each line counts with the share of its days that lie in
/// the year, kWh and cost alike (kWh to three decimals, cost to the cent). A line within the year counts fully, a line
/// from November to February with its days in the year. Reason: the price should be that of the electricity bought in
/// the year; a line entered in two years is not counted twice; and since kWh and cost shrink by the same share, the
/// line's own price is kept and only its weight changes. It assumes an even consumption over the line's days, which
/// matters only for that weight.</item>
/// <item><b>Purchase price</b>: Σ cost ÷ Σ kWh of what counts, across a change of supplier or tariff, kept to six decimals.</item>
/// <item><b>Amount</b>: kWh × the price of the valuation, rounded once to the cent; Umsatzsteuer on it by the stated
/// treatment; gross = net + Umsatzsteuer. The purchase price is rounded first by <see cref="Rundungsregel"/> (from the
/// unrounded quotient, never rounded twice), and the amount with the unrounded price is shown for information. An own
/// value counts exactly as entered (<see cref="RundungsregelEigenerWert"/>): it is the family's figure, a feed-in tariff
/// with two decimals in Cent would otherwise be cut.</item>
/// <item><b>Findings</b> (requirement N-14): hints at the place they concern, never refusals – see the bands below. Those
/// about the invoices against the Zukauf count only when the invoices give the price.</item>
/// </list>
/// </summary>
public static class EigenverbrauchRechner
{
    /// <summary>The purchase price per kWh is rounded to three decimals in euro, a tenth of a cent per kWh (5,9 Cent).</summary>
    public const int PreisNachkommastellen = 3;

    /// <summary>The rounding of the purchase price (<see cref="Bewertungsmethode.Durchschnittspreis"/>).</summary>
    public const string Rundungsregel =
        "Der Zukaufspreis je kWh (Summe der Energiekosten netto ÷ Summe der kWh) wird kaufmännisch auf drei Nachkommastellen in Euro " +
        "gerundet, also auf eine Zehntelcent je kWh. Der Betrag ist kWh × gerundeter Preis, einmal kaufmännisch auf Cent gerundet.";

    /// <summary>The rounding with an own value (<see cref="Bewertungsmethode.EigenerWert"/>): none but the amount's.</summary>
    public const string RundungsregelEigenerWert =
        "Der eigene Wert je kWh gilt so, wie er eingetragen ist (bis zu drei Nachkommastellen in Cent). Der Betrag ist kWh × Wert, " +
        "einmal kaufmännisch auf Cent gerundet.";

    /// <summary>The rounding rule in words for a valuation.</summary>
    public static string RundungsregelFuer(Bewertungsmethode methode) =>
        methode == Bewertungsmethode.EigenerWert ? RundungsregelEigenerWert : Rundungsregel;

    /// <summary>The words every valuation is named with: the choice is the family's, the tax adviser has the last word.</summary>
    public const string BewertungHinweis = "gewählte Bewertung, mit dem Steuerberater klären";

    /// <summary>
    /// Production per kWp and year that is usual in Austria: about 900 to 1.200 kWh for a roof facing south;
    /// east-west roofs, shade or fog give less, high altitude and trackers more. Outside 700 to 1.400 a figure
    /// most likely belongs to another period or other plants.
    /// </summary>
    public const decimal ErtragJeKwpMin = 700m;

    public const decimal ErtragJeKwpMax = 1_400m;

    /// <summary>The self-consumed share of the production: a house without storage uses about 20 to 40 %, rarely above 70 %.</summary>
    public const decimal AnteilMin = 10m;

    public const decimal AnteilMaxOhneSpeicher = 70m;

    /// <summary>With a storage at the site, up to about 80 % are usual; above 90 % hardly anything would be fed in.</summary>
    public const decimal AnteilMaxMitSpeicher = 90m;

    /// <summary>Sources of one quantity that differ by more than this (percent of the chosen one) are worth a look.</summary>
    public const decimal QuellenToleranzProzent = 2m;

    /// <summary>The kWh of the invoices and the chosen Zukauf differ by more than this (percent): an invoice may be missing.</summary>
    public const decimal RechnungenToleranzProzent = 5m;

    /// <summary>
    /// A price per kWh net outside 2 to 50 Cent is most likely a typo (cent as euro, gross, a missing digit); for an own value
    /// as for the purchase price.
    /// </summary>
    public const decimal PreisMin = 0.02m;

    public const decimal PreisMax = 0.50m;

    /// <summary>Changes against last year above which a quantity or the price is worth a look, in percent.</summary>
    public const decimal VorjahrToleranzErzeugung = 25m;

    public const decimal VorjahrToleranzEigenverbrauch = 30m;

    public const decimal VorjahrToleranzPreis = 30m;

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Days a source may leave out at the start or end of the year: a meter read a few days off the turn.</summary>
    private const int AbdeckungSpielraum = 7;

    public static EigenverbrauchBerechnung Berechnen(EigenverbrauchGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        var jahr = grundlagen.Jahr;
        var befunde = new List<EigenverbrauchBefund>();
        var fehlt = new List<EigenverbrauchFehlt>();

        var mengen = Enum.GetValues<EigenverbrauchMenge>().Select(menge => Stand(menge, grundlagen.Quellen)).ToList();
        var laeuftNoch = grundlagen.Heute <= new DateOnly(jahr, 12, 31);
        var nochNichtBisJahresende = new List<EigenverbrauchMengeStand>();
        var zukauf = mengen[(int)EigenverbrauchMenge.Zukauf].Kwh;
        var erzeugung = mengen[(int)EigenverbrauchMenge.Erzeugung].Kwh;
        var verkauf = mengen[(int)EigenverbrauchMenge.Verkauf].Kwh;
        foreach (var stand in mengen)
        {
            if (stand.Kwh is null)
            {
                fehlt.Add(Fehlend(stand.Menge));
                befunde.Add(new(EigenverbrauchBefundCode.QuelleFehlt, EigenverbrauchBefundStufe.Fehlt, Bereich(stand.Menge), stand.Quellen.Count == 0
                    ? $"Für {Name(stand.Menge, mitArtikel: true)} ist noch keine Quelle eingetragen."
                    : $"Für {Name(stand.Menge, mitArtikel: true)} sind mehrere Quellen eingetragen, aber keine gewählt. Bitte die gültige wählen."));
            }
            else
            {
                if (Abweichung(stand) is { } abweichung)
                {
                    befunde.Add(abweichung);
                }

                if (laeuftNoch && FehltNurAmEnde(stand, jahr))
                {
                    // While the year runs, a source up to now is what there is: said once, calmly, below.
                    nochNichtBisJahresende.Add(stand);
                }
                else if (Abdeckung(stand, jahr) is { } abdeckung)
                {
                    befunde.Add(abdeckung);
                }
            }
        }

        decimal? eigenverbrauch = erzeugung is { } e && verkauf is { } v ? e - v : null;
        decimal? standortverbrauch = zukauf is { } z && eigenverbrauch is { } ev ? z + ev : null;
        if (eigenverbrauch < 0)
        {
            fehlt.Add(EigenverbrauchFehlt.VerkaufUeberErzeugung);
            befunde.Add(new(EigenverbrauchBefundCode.VerkaufUeberErzeugung, EigenverbrauchBefundStufe.Fehlt, EigenverbrauchBereich.Verkauf,
                $"Laut den gewählten Quellen wurde mehr eingespeist ({Kwh(verkauf!.Value)}) als erzeugt ({Kwh(erzeugung!.Value)}). Das ist nicht möglich; bitte die Quellen prüfen – oft gehört eine Zahl zu einem anderen Zeitraum oder Zähler."));
        }
        else if (eigenverbrauch == 0m)
        {
            fehlt.Add(EigenverbrauchFehlt.KeinEigenverbrauch);
            befunde.Add(new(EigenverbrauchBefundCode.KeinEigenverbrauch, EigenverbrauchBefundStufe.Fehlt, EigenverbrauchBereich.Ergebnis,
                $"Laut den gewählten Quellen wurde alles Erzeugte eingespeist ({Kwh(erzeugung!.Value)}): selbst verbraucht wurde nichts, es gibt nichts zu übernehmen. Stimmt das nicht, bitte Erzeugung und Verkauf prüfen."));
        }

        decimal? anteil = eigenverbrauch is >= 0 && erzeugung is > 0 ? Math.Round(eigenverbrauch.Value / erzeugung.Value * 100m, 1, MidpointRounding.AwayFromZero) : null;

        var rechnungen = grundlagen.Rechnungszeilen.OrderBy(zeile => zeile.Von).ThenBy(zeile => zeile.Id).Select(zeile => Anteil(zeile, jahr)).ToList();
        var preis = Preis(rechnungen);
        var eigenerWert = grundlagen.Methode == Bewertungsmethode.EigenerWert ? grundlagen.EigenerWert : null;
        // An own value counts as entered; only the computed purchase price is rounded to a tenth of a cent.
        var (bewertungExakt, bewertungGerundet) = grundlagen.Methode == Bewertungsmethode.EigenerWert
            ? (eigenerWert?.Cent / 100m, eigenerWert?.Cent / 100m)
            : (preis.Exakt, preis.Gerundet);
        if (grundlagen.Methode == Bewertungsmethode.EigenerWert)
        {
            EigenerWertBefunde(grundlagen, eigenerWert, fehlt, befunde);
        }
        else
        {
            if (preis.Exakt is null)
            {
                fehlt.Add(EigenverbrauchFehlt.Rechnungen);
                befunde.Add(new(EigenverbrauchBefundCode.RechnungenFehlen, EigenverbrauchBefundStufe.Fehlt, EigenverbrauchBereich.Rechnungen,
                    $"Für {Jahr(jahr)} ist noch keine Rechnung des Stromlieferanten eingetragen, die in das Jahr fällt. Ohne sie gibt es keinen Zukaufspreis."));
            }

            Ueberschneidungen(rechnungen, befunde);
        }

        if (grundlagen.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig && grundlagen.UmsatzsteuerSatzProzent is null)
        {
            fehlt.Add(EigenverbrauchFehlt.Steuerschluessel);
            befunde.Add(new(EigenverbrauchBefundCode.SteuerschluesselUnbekannt, EigenverbrauchBefundStufe.Fehlt, EigenverbrauchBereich.Ergebnis,
                $"Die Einstellungen nennen den Steuerschlüssel „{grundlagen.Steuerschluessel}“, den es im Regelwerk {Jahr(jahr)} für den Eigenverbrauch nicht gibt. Bitte in den Einstellungen die Umsatzsteuer neu wählen; bis dahin gibt es kein Ergebnis."));
        }

        if (laeuftNoch)
        {
            // The Einnahme counts on 31.12.: before that day it would be booked on a day still to come.
            fehlt.Add(EigenverbrauchFehlt.JahrLaeuftNoch);
            befunde.Add(new(EigenverbrauchBefundCode.JahrLaeuftNoch, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis,
                $"Das Jahr {Jahr(jahr)} läuft noch. Übernommen wird der Eigenverbrauch ab dem 1. Jänner {Jahr(jahr + 1)}, wenn alle Mengen des Jahres feststehen; bis dahin zeigt die Seite den Stand."));
            if (nochNichtBisJahresende.Count > 0)
            {
                var namen = nochNichtBisJahresende.Select(stand => Name(stand.Menge)).ToList();
                var bis = nochNichtBisJahresende.Max(stand => stand.Quellen.First(quelle => quelle.Gewaehlt).Bis!.Value);
                befunde.Add(new(EigenverbrauchBefundCode.QuelleDecktJahrNichtAb, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis,
                    $"{Aufzaehlung(namen)}: Stand bis {Tag(bis)}. Nach dem Jahresende bitte die Mengen des ganzen Jahres eintragen."));
            }
        }

        var (leistung, ertrag) = Erzeugung(grundlagen, erzeugung, eigenverbrauch, befunde);
        Anteilbefund(grundlagen, eigenverbrauch, erzeugung, anteil, befunde);
        if (grundlagen.Methode == Bewertungsmethode.Durchschnittspreis)
        {
            Rechnungsbefunde(preis, zukauf, befunde);
        }

        Vorjahrbefunde(grundlagen.Vorjahr, grundlagen.Methode, erzeugung, eigenverbrauch, bewertungExakt, befunde);

        // A running year, and a year whose own value waits to be confirmed, show their result as it stands; only the
        // transfer waits.
        EigenverbrauchErgebnis? ergebnis = null;
        decimal? mitExaktemPreis = null;
        decimal? mitZukaufspreis = null;
        if (fehlt.All(entry => entry is EigenverbrauchFehlt.JahrLaeuftNoch or EigenverbrauchFehlt.EigenerWertPruefen))
        {
            var kwh = eigenverbrauch!.Value;
            var netto = MoneyRounding.ToCents(kwh * bewertungGerundet!.Value);
            var umsatzsteuer = grundlagen.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig
                ? MoneyRounding.Umsatzsteuer(netto, grundlagen.UmsatzsteuerSatzProzent!.Value)
                : 0m;
            ergebnis = new EigenverbrauchErgebnis(kwh, bewertungGerundet.Value, netto, umsatzsteuer, netto + umsatzsteuer);
            mitExaktemPreis = MoneyRounding.ToCents(kwh * bewertungExakt!.Value);
            if (grundlagen.Methode == Bewertungsmethode.Durchschnittspreis && mitExaktemPreis != netto)
            {
                befunde.Add(new(EigenverbrauchBefundCode.ExakterPreis, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis,
                    $"Mit dem ungerundeten Zukaufspreis von {Cent(bewertungExakt.Value)} wären es {Euro(mitExaktemPreis.Value)} statt {Euro(netto)} netto."));
            }
            else if (grundlagen.Methode == Bewertungsmethode.Durchschnittspreis && bewertungExakt != bewertungGerundet)
            {
                befunde.Add(new(EigenverbrauchBefundCode.ExakterPreis, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis,
                    $"Mit dem ungerundeten Zukaufspreis von {Cent(bewertungExakt.Value)} ergibt sich derselbe Betrag."));
            }

            if (grundlagen.Methode == Bewertungsmethode.EigenerWert && preis.Gerundet is { } zukaufspreis)
            {
                // Calmly, for information: what the other valuation would give with the invoices entered.
                mitZukaufspreis = MoneyRounding.ToCents(kwh * zukaufspreis);
                befunde.Add(new(EigenverbrauchBefundCode.Bewertungsvergleich, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis,
                    $"Mit dem Zukaufspreis aus den Lieferantenrechnungen ({Cent(zukaufspreis)} je kWh) wären es {Euro(mitZukaufspreis.Value)} netto. Bewertet wird mit dem eigenen Wert."));
            }
        }

        return new EigenverbrauchBerechnung(
            jahr,
            mengen,
            standortverbrauch,
            eigenverbrauch,
            anteil,
            leistung,
            ertrag,
            rechnungen,
            preis,
            grundlagen.Umsatzsteuer,
            grundlagen.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig ? grundlagen.UmsatzsteuerSatzProzent ?? 0m : 0m,
            ergebnis,
            mitExaktemPreis,
            fehlt,
            [.. befunde.OrderBy(befund => befund.Bereich).ThenByDescending(befund => befund.Stufe)],
            RundungsregelFuer(grundlagen.Methode),
            grundlagen.Methode,
            eigenerWert,
            mitZukaufspreis,
            Bewertung(grundlagen.Methode, eigenerWert, preis.Gerundet));
    }

    /// <summary>
    /// The valuation in one sentence, as the page, the annex and the Buchung name it: „Eigener Wert je kWh: 2,9 Cent
    /// (Durchschnittlicher Einspeisepreis laut Portal) – gewählte Bewertung, mit dem Steuerberater klären.“
    /// </summary>
    public static string Bewertung(Bewertungsmethode methode, EigenverbrauchEigenerWert? eigenerWert, decimal? zukaufspreis) => methode switch
    {
        Bewertungsmethode.EigenerWert when eigenerWert is { } wert => $"Eigener Wert je kWh: {Cent(wert.Cent / 100m)} ({wert.Quelle}) – {BewertungHinweis}.",
        Bewertungsmethode.EigenerWert => $"Eigener Wert je kWh, noch nicht eingetragen – {BewertungHinweis}.",
        _ when zukaufspreis is { } preis => $"Zukaufspreis aus den Lieferantenrechnungen: {Cent(preis)} je kWh – {BewertungHinweis}.",
        _ => $"Zukaufspreis aus den Lieferantenrechnungen – {BewertungHinweis}.",
    };

    /// <summary>German name of a valuation.</summary>
    public static string Name(Bewertungsmethode methode) => methode switch
    {
        Bewertungsmethode.EigenerWert => "Eigener Wert je kWh",
        Bewertungsmethode.Durchschnittspreis => "Zukaufspreis aus den Lieferantenrechnungen",
        _ => throw new ArgumentOutOfRangeException(nameof(methode)),
    };

    /// <summary>What an own value lacks or asks, and whether it is a price at all.</summary>
    private static void EigenerWertBefunde(EigenverbrauchGrundlagen grundlagen, EigenverbrauchEigenerWert? wert, List<EigenverbrauchFehlt> fehlt, List<EigenverbrauchBefund> befunde)
    {
        var jahr = Jahr(grundlagen.Jahr);
        if (wert is null)
        {
            fehlt.Add(EigenverbrauchFehlt.EigenerWert);
            befunde.Add(new(EigenverbrauchBefundCode.EigenerWertFehlt, EigenverbrauchBefundStufe.Fehlt, EigenverbrauchBereich.Ergebnis,
                $"Bewertet wird mit einem eigenen Wert je kWh; für {jahr} ist noch keiner eingetragen. Bitte in den Einstellungen den Wert in Cent und seine Quelle angeben, zum Beispiel den durchschnittlichen Einspeisepreis des Jahres laut Portal."));
            return;
        }

        if (wert.ZuPruefen)
        {
            fehlt.Add(EigenverbrauchFehlt.EigenerWertPruefen);
            befunde.Add(new(EigenverbrauchBefundCode.EigenerWertPruefen, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Ergebnis,
                $"Der eigene Wert von {Cent(wert.Cent / 100m)} je kWh ({wert.Quelle}) ist aus dem Vorjahr vorgeschlagen. Bitte für {jahr} prüfen und bestätigen oder ändern; erst dann lässt sich das Jahr übernehmen."));
        }

        var euro = wert.Cent / 100m;
        if (euro is < PreisMin or > PreisMax)
        {
            befunde.Add(new(EigenverbrauchBefundCode.PreisUngewoehnlich, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Ergebnis,
                $"Ein eigener Wert von {Cent(euro)} je kWh liegt außerhalb dessen, was ein Strompreis sein kann ({Cent(PreisMin)} bis {Cent(PreisMax)} netto). Ist der Wert in Cent und ohne Umsatzsteuer eingetragen?"));
        }
    }

    /// <summary>The average price of invoice lines as they count: the exact quotient to six decimals, and rounded by the rule.</summary>
    public static EigenverbrauchPreis Preis(IReadOnlyList<EigenverbrauchRechnungAnteil> rechnungen)
    {
        ArgumentNullException.ThrowIfNull(rechnungen);
        var kwh = rechnungen.Sum(zeile => zeile.KwhAngesetzt);
        var kosten = rechnungen.Sum(zeile => zeile.KostenAngesetzt);
        if (kwh <= 0m)
        {
            return new EigenverbrauchPreis(kwh, kosten, null, null);
        }

        var quotient = kosten / kwh;
        return new EigenverbrauchPreis(
            kwh,
            kosten,
            Math.Round(quotient, EigenverbrauchJahr.PreisDecimalPlaces, MidpointRounding.AwayFromZero),
            Math.Round(quotient, PreisNachkommastellen, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// The part of an invoice line that lies in <paramref name="jahr"/>, by days. The shares of the years a line touches
    /// add up exactly to the line: each year takes what is rounded up to its end, less what the years before took, so a
    /// cent is never lost or counted twice (100,01 € over two equal halves gives 50,01 € and 50,00 €).
    /// </summary>
    public static EigenverbrauchRechnungAnteil Anteil(EigenverbrauchRechnungszeileSnapshot zeile, int jahr)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        var tage = zeile.Bis.DayNumber - zeile.Von.DayNumber + 1;
        var bisJahresende = TageBis(zeile, jahr);
        var bisVorjahr = TageBis(zeile, jahr - 1);
        var imJahr = bisJahresende - bisVorjahr;
        decimal KwhBis(int tageBis) => Math.Round(zeile.Kwh * tageBis / tage, EigenverbrauchChecks.KwhDecimalPlaces, MidpointRounding.AwayFromZero);
        decimal KostenBis(int tageBis) => MoneyRounding.ToCents(zeile.EnergiekostenNetto * tageBis / tage);
        var (kwh, kosten) = imJahr == tage
            ? (zeile.Kwh, zeile.EnergiekostenNetto)
            : (KwhBis(bisJahresende) - KwhBis(bisVorjahr), KostenBis(bisJahresende) - KostenBis(bisVorjahr));
        return new EigenverbrauchRechnungAnteil(
            zeile.Id,
            zeile.Von,
            zeile.Bis,
            zeile.LieferantId,
            zeile.LieferantName,
            zeile.Kwh,
            zeile.EnergiekostenNetto,
            tage,
            imJahr,
            kwh,
            kosten,
            Math.Round(zeile.EnergiekostenNetto / zeile.Kwh, EigenverbrauchJahr.PreisDecimalPlaces, MidpointRounding.AwayFromZero),
            zeile.BuchungId,
            zeile.BelegId,
            zeile.Note);
    }

    /// <summary>German name of a quantity, as the screen and the annex use it.</summary>
    public static string Name(EigenverbrauchMenge menge, bool mitArtikel = false) => (menge, mitArtikel) switch
    {
        (EigenverbrauchMenge.Zukauf, false) => "Zukauf",
        (EigenverbrauchMenge.Zukauf, true) => "den Zukauf",
        (EigenverbrauchMenge.Erzeugung, false) => "Erzeugung",
        (EigenverbrauchMenge.Erzeugung, true) => "die Erzeugung",
        (EigenverbrauchMenge.Verkauf, false) => "Verkauf (Einspeisung)",
        (EigenverbrauchMenge.Verkauf, true) => "den Verkauf (die Einspeisung)",
        _ => throw new ArgumentOutOfRangeException(nameof(menge)),
    };

    /// <summary>German name of the kind of a source.</summary>
    public static string Name(EigenverbrauchQuellenArt art) => art switch
    {
        EigenverbrauchQuellenArt.Zaehlerstand => "Zählerstand",
        EigenverbrauchQuellenArt.Lieferantenrechnungen => "Lieferantenrechnungen",
        EigenverbrauchQuellenArt.Netzbetreiber => "Netzbetreiber",
        EigenverbrauchQuellenArt.Wechselrichterportal => "Wechselrichterportal",
        EigenverbrauchQuellenArt.Sonstige => "Sonstige",
        _ => throw new ArgumentOutOfRangeException(nameof(art)),
    };

    public static string Kwh(decimal kwh) => kwh.ToString("#,##0.###", Deutsch) + " kWh";

    /// <summary>A price per kWh in cent: 0,059 → „5,9 Cent“.</summary>
    public static string Cent(decimal preis) => (preis * 100m).ToString("0.0###", Deutsch) + " Cent";

    public static string Euro(decimal betrag) => betrag.ToString("#,##0.00", Deutsch) + " €";

    public static string Prozent(decimal prozent) => prozent.ToString("0.0", Deutsch) + " %";

    private static string MitVorzeichen(decimal value, string format) => value.ToString($"+{format};−{format};0", Deutsch);

    private static string Jahr(int jahr) => jahr.ToString(CultureInfo.InvariantCulture);

    private static EigenverbrauchMengeStand Stand(EigenverbrauchMenge menge, IReadOnlyList<EigenverbrauchQuelleSnapshot> quellen)
    {
        // In the order entered (the IDs grow with time), whatever order they were read in.
        var eigene = quellen.Where(quelle => quelle.Menge == menge).OrderBy(quelle => quelle.Id).ToList();
        var gewaehlt = eigene.FirstOrDefault(quelle => quelle.Gewaehlt);
        return new EigenverbrauchMengeStand(
            menge,
            gewaehlt?.Kwh,
            [
                .. eigene.Select(quelle =>
                {
                    decimal? differenz = gewaehlt is null || quelle.Gewaehlt ? null : quelle.Kwh - gewaehlt.Kwh;
                    decimal? prozent = differenz is { } d && gewaehlt!.Kwh != 0m ? Math.Round(d / gewaehlt.Kwh * 100m, 2, MidpointRounding.AwayFromZero) : null;
                    return new EigenverbrauchQuelleVergleich(quelle.Id, quelle.Art, quelle.Kwh, quelle.ZaehlerstandBeginn, quelle.ZaehlerstandEnde, quelle.Von, quelle.Bis, quelle.Gewaehlt, differenz, prozent, quelle.Note);
                }),
            ]);
    }

    private static EigenverbrauchBefund? Abweichung(EigenverbrauchMengeStand stand)
    {
        var gewaehlt = stand.Quellen.First(quelle => quelle.Gewaehlt);
        var andere = stand.Quellen.Where(quelle => !quelle.Gewaehlt && quelle.DifferenzKwh != 0m).ToList();
        if (andere.Count == 0)
        {
            return null;
        }

        var teile = andere.Select(quelle => quelle.DifferenzProzent is { } prozent
            ? $"{Name(quelle.Art)} {MitVorzeichen(quelle.DifferenzKwh!.Value, "#,##0.###")} kWh ({MitVorzeichen(prozent, "0.0#")} %)"
            : $"{Name(quelle.Art)} {MitVorzeichen(quelle.DifferenzKwh!.Value, "#,##0.###")} kWh");
        var pruefen = andere.Any(quelle => quelle.DifferenzProzent is not { } prozent || Math.Abs(prozent) > QuellenToleranzProzent);
        return new EigenverbrauchBefund(
            EigenverbrauchBefundCode.QuellenWeichenAb,
            pruefen ? EigenverbrauchBefundStufe.Pruefen : EigenverbrauchBefundStufe.Information,
            Bereich(stand.Menge),
            $"Die Quellen für {Name(stand.Menge, mitArtikel: true)} weichen von der gewählten ({Name(gewaehlt.Art)}, {Kwh(gewaehlt.Kwh)}) ab: {string.Join("; ", teile)}." +
            (pruefen ? $" Mehr als {QuellenToleranzProzent.ToString("0", Deutsch)} %: bitte prüfen, welche Zahl gilt." : string.Empty));
    }

    /// <summary>
    /// Production per kWp of the site's PV plants that can give Eigenverbrauch, and whether the figure belongs to more plants
    /// instead. A plant with Volleinspeisung has its own pair of meters and gives nothing to the Eigenverbrauch, so its power
    /// does not count; a plant without a statement of its Einspeisung counts. A site with nothing but Volleinspeisung is
    /// checked against those plants, because the figure can only be theirs.
    /// </summary>
    private static (decimal? Leistung, decimal? Ertrag) Erzeugung(EigenverbrauchGrundlagen grundlagen, decimal? erzeugung, decimal? eigenverbrauch, List<EigenverbrauchBefund> befunde)
    {
        var jahresbeginn = new DateOnly(grundlagen.Jahr, 1, 1);
        var jahresende = new DateOnly(grundlagen.Jahr, 12, 31);
        bool GanzesJahr(EigenverbrauchAnlage anlage) => !(anlage.InBetriebSeit > jahresbeginn);
        var inBetrieb = grundlagen.Anlagen.Where(anlage => !anlage.IstSpeicher && !(anlage.InBetriebSeit > jahresende)).ToList();
        var pv = inBetrieb.Where(anlage => anlage.PowerKwp is > 0).ToList();
        var volleinspeiser = pv.Where(anlage => anlage.AmStandort && anlage.IstVolleinspeisung).ToList();
        var mitEigenverbrauch = pv.Where(anlage => anlage.AmStandort && !anlage.IstVolleinspeisung).ToList();
        var ueberschussOhneLeistung = inBetrieb.Any(anlage => anlage is { AmStandort: true, Einspeisung: Einspeisung.Ueberschuss, PowerKwp: not > 0 });
        if (mitEigenverbrauch.Count == 0 && (volleinspeiser.Count == 0 || ueberschussOhneLeistung))
        {
            befunde.Add(new(EigenverbrauchBefundCode.KeineLeistung, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Erzeugung,
                volleinspeiser.Count == 0
                    ? "Für diesen Standort ist keine Photovoltaikanlage mit Leistung (kWp) in den Stammdaten eingetragen; die Erzeugung lässt sich daher nicht je kWp prüfen."
                    : $"Für die Überschussanlage dieses Standorts ist in den Stammdaten keine Leistung (kWp) eingetragen; die Erzeugung lässt sich daher nicht je kWp prüfen. {ZaehltNichtMit(volleinspeiser)}"));
            return (null, null);
        }

        var nurVolleinspeisung = mitEigenverbrauch.Count == 0;
        if (nurVolleinspeisung && eigenverbrauch is > 0m and { } rest)
        {
            befunde.Add(new(EigenverbrauchBefundCode.NurVolleinspeisung, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Erzeugung,
                $"An diesem Standort gibt es laut Stammdaten nur Volleinspeisung ({MitLeistung(volleinspeiser)}); dort bleibt nichts für den Eigenverbrauch. " +
                $"Erzeugung − Verkauf ergibt aber {Kwh(rest)}. Bitte beide Zahlen und die Einspeisung der Anlage in den Stammdaten prüfen."));
        }

        var zaehlend = nurVolleinspeisung ? volleinspeiser : mitEigenverbrauch;
        var unterjaehrig = zaehlend.Where(anlage => !GanzesJahr(anlage)).ToList();
        if (unterjaehrig.Count > 0)
        {
            befunde.AddRange(unterjaehrig.Select(anlage => new EigenverbrauchBefund(EigenverbrauchBefundCode.AnlageUnterjaehrig, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Erzeugung,
                $"{anlage.Name} läuft erst seit {anlage.InBetriebSeit!.Value.ToString("dd.MM.yyyy", Deutsch)}; die Erzeugung je kWp ist für {Jahr(grundlagen.Jahr)} deshalb nicht mit einem ganzen Jahr vergleichbar.")));
            return (null, null);
        }

        var leistung = Leistung(zaehlend);
        if (erzeugung is not { } kwh)
        {
            return (leistung, null);
        }

        // Plants with Volleinspeisung beside those that count: every sentence says that they are left out.
        var danebenVolleinspeisung = !nurVolleinspeisung && volleinspeiser.Count > 0;
        var ertrag = JeKwp(kwh, leistung);
        var welche = nurVolleinspeisung ? " (nur Volleinspeisung)" : danebenVolleinspeisung ? " (ohne Volleinspeisung)" : string.Empty;
        var basis = $"Erzeugung {Kwh(kwh)} bei {Kwp(leistung)} am Standort{welche}: {ertrag.ToString("#,##0", Deutsch)} kWh je kWp";
        var band = $"{ErtragJeKwpMin.ToString("#,##0", Deutsch)} bis {ErtragJeKwpMax.ToString("#,##0", Deutsch)} kWh je kWp";
        var zusatz = danebenVolleinspeisung ? $" {ZaehltNichtMit(volleinspeiser)}" : string.Empty;
        if (ertrag < ErtragJeKwpMin)
        {
            befunde.Add(new(EigenverbrauchBefundCode.ErtragJeKwpNiedrig, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Erzeugung,
                $"{basis} – wenig; üblich sind in Österreich {band}. Fehlt ein Teil des Jahres, oder gehört die Zahl zu einem anderen Zeitraum?{zusatz}"));
        }
        else if (ertrag > ErtragJeKwpMax)
        {
            var zusammen = Leistung([.. mitEigenverbrauch, .. volleinspeiser.Where(GanzesJahr)]);
            if (zusammen > leistung && ImBand(JeKwp(kwh, zusammen)))
            {
                befunde.Add(new(EigenverbrauchBefundCode.ErtragPasstNurMitVolleinspeisung, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Erzeugung,
                    $"{basis} – sehr viel; üblich sind in Österreich {band}. Die Zahl passt nur zusammen mit der Volleinspeisung " +
                    $"({Kwp(zusammen)}, {JeKwp(kwh, zusammen).ToString("#,##0", Deutsch)} kWh je kWp). Enthält die Erzeugung auch den Strom von {Aufzaehlung([.. volleinspeiser.Where(GanzesJahr).Select(anlage => anlage.Name)])}, " +
                    "der Verkauf aber nicht, dann ist der Eigenverbrauch zu hoch. Bitte Erzeugung und Verkauf nur für die Anlagen ohne Volleinspeisung eintragen."));
                return (leistung, ertrag);
            }

            befunde.Add(new(EigenverbrauchBefundCode.ErtragJeKwpHoch, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Erzeugung,
                $"{basis} – sehr viel; üblich sind in Österreich {band}. Gehört die Zahl vielleicht zu mehr Anlagen als {(danebenVolleinspeisung ? "diesen" : "denen dieses Standorts")}?{zusatz}"));
            var alle = Leistung(pv.Where(GanzesJahr));
            if (alle > leistung && ImBand(JeKwp(kwh, alle)))
            {
                befunde.Add(new(EigenverbrauchBefundCode.ErtragPasstZuAllenAnlagen, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Erzeugung,
                    $"Die Erzeugung passt zu allen Photovoltaikanlagen zusammen ({Kwp(alle)}, {JeKwp(kwh, alle).ToString("#,##0", Deutsch)} kWh je kWp). Für den Eigenverbrauch zählt nur die Erzeugung der Anlagen am Standort des Hauszählers."));
            }
        }
        else
        {
            befunde.Add(new(EigenverbrauchBefundCode.ErtragJeKwp, EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Erzeugung,
                $"{basis}, im üblichen Bereich von {band}.{zusatz}"));
        }

        return (leistung, ertrag);
    }

    private static decimal Leistung(IEnumerable<EigenverbrauchAnlage> anlagen) => anlagen.Sum(anlage => anlage.PowerKwp!.Value);

    private static decimal JeKwp(decimal kwh, decimal leistung) => Math.Round(kwh / leistung, 0, MidpointRounding.AwayFromZero);

    private static bool ImBand(decimal ertrag) => ertrag is >= ErtragJeKwpMin and <= ErtragJeKwpMax;

    /// <summary>„PV Carport, 12 kWp; PV Stadl, 9,9 kWp“.</summary>
    private static string MitLeistung(IEnumerable<EigenverbrauchAnlage> anlagen) =>
        string.Join("; ", anlagen.Select(anlage => $"{anlage.Name}, {Kwp(anlage.PowerKwp!.Value)}"));

    private static string ZaehltNichtMit(IEnumerable<EigenverbrauchAnlage> volleinspeiser) =>
        $"Volleinspeisung zählt hier nicht mit ({MitLeistung(volleinspeiser)}), weil sie nichts zum Eigenverbrauch beiträgt.";

    private static void Anteilbefund(EigenverbrauchGrundlagen grundlagen, decimal? eigenverbrauch, decimal? erzeugung, decimal? anteil, List<EigenverbrauchBefund> befunde)
    {
        if (anteil is not { } prozent)
        {
            return;
        }

        var speicher = grundlagen.Anlagen.Any(anlage => anlage.AmStandort && anlage.IstSpeicher);
        var max = speicher ? AnteilMaxMitSpeicher : AnteilMaxOhneSpeicher;
        var basis = $"Selbst verbraucht {Kwh(eigenverbrauch!.Value)} von {Kwh(erzeugung!.Value)} erzeugt: {Prozent(prozent)}";
        var ueblich = $"üblich sind {AnteilMin.ToString("0", Deutsch)} bis {max.ToString("0", Deutsch)} % ({(speicher ? "mit Speicher" : "ohne Speicher")})";
        var auffaellig = prozent < AnteilMin || prozent > max;
        befunde.Add(new(EigenverbrauchBefundCode.Eigenverbrauchsanteil, auffaellig ? EigenverbrauchBefundStufe.Pruefen : EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Ergebnis,
            auffaellig
                ? $"{basis} – ungewöhnlich {(prozent < AnteilMin ? "wenig" : "viel")}; {ueblich}. Bitte Erzeugung und Verkauf prüfen."
                : $"{basis}; {ueblich}."));
    }

    private static void Rechnungsbefunde(EigenverbrauchPreis preis, decimal? zukauf, List<EigenverbrauchBefund> befunde)
    {
        if (preis.Exakt is not { } exakt)
        {
            return;
        }

        if (exakt is < PreisMin or > PreisMax)
        {
            befunde.Add(new(EigenverbrauchBefundCode.PreisUngewoehnlich, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Rechnungen,
                $"Ein Durchschnittspreis von {Cent(exakt)} je kWh liegt außerhalb dessen, was ein Energiepreis sein kann ({Cent(PreisMin)} bis {Cent(PreisMax)} netto). Sind Kosten und kWh richtig eingetragen, die Kosten in Euro und ohne Umsatzsteuer?"));
        }

        if (zukauf is not { } z)
        {
            return;
        }

        var differenz = preis.KwhSumme - z;
        var prozent = z == 0m ? (decimal?)null : Math.Round(differenz / z * 100m, 2, MidpointRounding.AwayFromZero);
        var auffaellig = prozent is not { } p || Math.Abs(p) > RechnungenToleranzProzent;
        var basis = $"Laut Rechnungen {Kwh(preis.KwhSumme)} gekauft, gewählter Zukauf {Kwh(z)}";
        befunde.Add(new(EigenverbrauchBefundCode.RechnungenUndZukauf, auffaellig ? EigenverbrauchBefundStufe.Pruefen : EigenverbrauchBefundStufe.Information, EigenverbrauchBereich.Rechnungen,
            differenz == 0m
                ? $"{basis}: gleich."
                : $"{basis}: Unterschied {MitVorzeichen(differenz, "#,##0.###")} kWh{(prozent is { } wert ? $" ({MitVorzeichen(wert, "0.0#")} %)" : string.Empty)}." +
                  (auffaellig ? " Bitte prüfen, ob alle Rechnungen des Jahres eingetragen sind und der Zukauf zum selben Zeitraum gehört." : " Kleine Unterschiede entstehen durch Ablesetage und Schätzungen.")));
    }

    /// <param name="preis">The price of this year's valuation; compared with the price last year was valued with.</param>
    private static void Vorjahrbefunde(EigenverbrauchVorjahr? vorjahr, Bewertungsmethode methode, decimal? erzeugung, decimal? eigenverbrauch, decimal? preis, List<EigenverbrauchBefund> befunde)
    {
        if (vorjahr is null)
        {
            return;
        }

        var jahr = Jahr(vorjahr.Jahr);
        Vergleich(EigenverbrauchBereich.Erzeugung, "Erzeugung", vorjahr.ErzeugungKwh, erzeugung, VorjahrToleranzErzeugung, Kwh);
        Vergleich(EigenverbrauchBereich.Ergebnis, "Eigenverbrauch", vorjahr.EigenverbrauchKwh, eigenverbrauch, VorjahrToleranzEigenverbrauch, Kwh);
        if (methode == Bewertungsmethode.EigenerWert)
        {
            Vergleich(EigenverbrauchBereich.Ergebnis, "Wert je kWh", vorjahr.Durchschnittspreis, preis, VorjahrToleranzPreis, Cent);
        }
        else
        {
            Vergleich(EigenverbrauchBereich.Rechnungen, "Durchschnittspreis", vorjahr.Durchschnittspreis, preis, VorjahrToleranzPreis, Cent);
        }

        void Vergleich(EigenverbrauchBereich bereich, string was, decimal? damals, decimal? heuer, decimal toleranz, Func<decimal, string> format)
        {
            if (damals is not { } alt || heuer is not { } neu || alt <= 0m)
            {
                return;
            }

            var prozent = Math.Round((neu - alt) / alt * 100m, 1, MidpointRounding.AwayFromZero);
            var auffaellig = Math.Abs(prozent) > toleranz;
            befunde.Add(new(EigenverbrauchBefundCode.Vorjahr, auffaellig ? EigenverbrauchBefundStufe.Pruefen : EigenverbrauchBefundStufe.Information, bereich,
                $"{was} {jahr}: {format(alt)}, jetzt {format(neu)} ({MitVorzeichen(prozent, "0.0")} %)." +
                (auffaellig ? $" Mehr als {toleranz.ToString("0", Deutsch)} % Unterschied zum Vorjahr: bitte prüfen." : string.Empty)));
        }
    }

    private static string Kwp(decimal kwp) => kwp.ToString("#,##0.##", Deutsch) + " kWp";

    private static EigenverbrauchFehlt Fehlend(EigenverbrauchMenge menge) => menge switch
    {
        EigenverbrauchMenge.Zukauf => EigenverbrauchFehlt.Zukauf,
        EigenverbrauchMenge.Erzeugung => EigenverbrauchFehlt.Erzeugung,
        _ => EigenverbrauchFehlt.Verkauf,
    };

    private static EigenverbrauchBereich Bereich(EigenverbrauchMenge menge) => menge switch
    {
        EigenverbrauchMenge.Zukauf => EigenverbrauchBereich.Zukauf,
        EigenverbrauchMenge.Erzeugung => EigenverbrauchBereich.Erzeugung,
        _ => EigenverbrauchBereich.Verkauf,
    };

    /// <summary>The days of the line from its first day up to the end of <paramref name="jahr"/>.</summary>
    private static int TageBis(EigenverbrauchRechnungszeileSnapshot zeile, int jahr)
    {
        var ende = Min(zeile.Bis, new DateOnly(jahr, 12, 31));
        return Math.Max(0, ende.DayNumber - zeile.Von.DayNumber + 1);
    }

    /// <summary>Two invoice lines that cover the same days: a period would count twice.</summary>
    private static void Ueberschneidungen(IReadOnlyList<EigenverbrauchRechnungAnteil> rechnungen, List<EigenverbrauchBefund> befunde)
    {
        for (var index = 1; index < rechnungen.Count; index++)
        {
            var vorher = rechnungen.Take(index).FirstOrDefault(zeile => zeile.Bis >= rechnungen[index].Von);
            if (vorher is null)
            {
                continue;
            }

            var zeile = rechnungen[index];
            var bis = Min(vorher.Bis, zeile.Bis);
            befunde.Add(new(EigenverbrauchBefundCode.RechnungenUeberschneiden, EigenverbrauchBefundStufe.Pruefen, EigenverbrauchBereich.Rechnungen,
                $"Die Rechnungen {Zeitraum(vorher.Von, vorher.Bis)} und {Zeitraum(zeile.Von, zeile.Bis)} überschneiden sich vom {Tag(zeile.Von)} bis {Tag(bis)}: Zählen diese Tage doppelt? Bitte eine der beiden Rechnungen prüfen."));
        }
    }

    /// <summary>
    /// The chosen source of a quantity names a period that leaves out more than a week at the start or the end of the
    /// year: it is used as it is, but the year may not be complete. A meter read a few days off the year's turn is fine.
    /// </summary>
    private static EigenverbrauchBefund? Abdeckung(EigenverbrauchMengeStand stand, int jahr)
    {
        var gewaehlt = stand.Quellen.First(quelle => quelle.Gewaehlt);
        const int Spielraum = AbdeckungSpielraum;
        var fehltAmAnfang = gewaehlt.Von is { } von ? von.DayNumber - new DateOnly(jahr, 1, 1).DayNumber : 0;
        var fehltAmEnde = gewaehlt.Bis is { } bis ? new DateOnly(jahr, 12, 31).DayNumber - bis.DayNumber : 0;
        if (fehltAmAnfang <= Spielraum && fehltAmEnde <= Spielraum)
        {
            return null;
        }

        var fehlend = Math.Max(0, fehltAmAnfang) + Math.Max(0, fehltAmEnde);
        return new EigenverbrauchBefund(EigenverbrauchBefundCode.QuelleDecktJahrNichtAb, EigenverbrauchBefundStufe.Pruefen, Bereich(stand.Menge),
            $"Die gewählte Quelle für {Name(stand.Menge, mitArtikel: true)} gilt für {Zeitraum(gewaehlt.Von ?? new DateOnly(jahr, 1, 1), gewaehlt.Bis ?? new DateOnly(jahr, 12, 31))}; " +
            $"zum ganzen Jahr {Jahr(jahr)} fehlen {fehlend.ToString(CultureInfo.InvariantCulture)} Tage. Gezählt wird die Menge, wie sie eingetragen ist – stimmt sie für das ganze Jahr?");
    }

    /// <summary>The chosen source starts with the year (within the leeway) and ends before its end: what a running year has.</summary>
    private static bool FehltNurAmEnde(EigenverbrauchMengeStand stand, int jahr)
    {
        var gewaehlt = stand.Quellen.First(quelle => quelle.Gewaehlt);
        var anfangOk = gewaehlt.Von is not { } von || von.DayNumber - new DateOnly(jahr, 1, 1).DayNumber <= AbdeckungSpielraum;
        return anfangOk && gewaehlt.Bis is { } bis && new DateOnly(jahr, 12, 31).DayNumber - bis.DayNumber > AbdeckungSpielraum;
    }

    private static string Aufzaehlung(IReadOnlyList<string> teile) =>
        teile.Count == 1 ? teile[0] : $"{string.Join(", ", teile.Take(teile.Count - 1))} und {teile[^1]}";

    private static string Tag(DateOnly tag) => tag.ToString("dd.MM.yyyy", Deutsch);

    private static string Zeitraum(DateOnly von, DateOnly bis) => $"{Tag(von)} – {Tag(bis)}";

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
