using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>A word of a PDF page with its place: left and right edge and baseline in points, the baseline counted from the bottom.</summary>
public sealed record PdfWort(string Text, double Links, double Rechts, double Grundlinie);

/// <summary>The words of one page, as the text layer of the PDF has them.</summary>
public sealed record PdfSeite(int Nummer, IReadOnlyList<PdfWort> Woerter);

/// <summary>
/// Reads the PDF list of „Mein ELBA“ (Umsätze) from the words of its text layer, without guessing: every page has the
/// column titles „Datum“, „Buchungstext“, „Valuta“ and „Betrag“; a booking starts with its day in the first column and has
/// its Valuta and its amount with „EUR“ on the same row; the rows below it in the text column continue its text. Month
/// headings („Oktober 2026“) and the page's head and foot are skipped. The last page states the balance before and after
/// and the sums of credits and debits; when it does, the lines read must match them exactly, otherwise the file is refused.
/// </summary>
/// <remarks>
/// The PDF is the substitute for the CSV: it has no time stamp per line, and its text prints the name of the other side
/// without label. A PDF without text layer (a scan) or with rows that fit no rule is refused with the page – „CSV
/// exportieren“ is the way then.
/// </remarks>
public static partial class ElbaPdf
{
    /// <summary>Words whose baselines differ by less than this belong to one row.</summary>
    private const double Zeilentoleranz = 2.5;

    /// <summary>How far a word may stand from its column and still belong to it.</summary>
    private const double Spaltentoleranz = 12;

    private static readonly string[] Monate =
        ["Jänner", "Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    private sealed record Spalten(double Text, double Valuta, double BetragRechts);

    private sealed class Eintrag(int seite, DateOnly buchungsdatum, DateOnly valuta, decimal betrag)
    {
        public int Seite { get; } = seite;

        public DateOnly Buchungsdatum { get; } = buchungsdatum;

        public DateOnly Valuta { get; } = valuta;

        public decimal Betrag { get; } = betrag;

        public List<string> Text { get; } = [];
    }

    public static Bankauszug Lesen(IReadOnlyList<PdfSeite> seiten)
    {
        ArgumentNullException.ThrowIfNull(seiten);
        if (seiten.Count == 0 || seiten.All(seite => seite.Woerter.Count == 0))
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.KeineTextschicht)]);
        }

        string? iban = null;
        DateOnly? zeitraumVon = null;
        DateOnly? zeitraumBis = null;
        var eintraege = new List<Eintrag>();
        decimal? anfang = null, ende = null, gutschriften = null, lastschriften = null;
        var abschluss = false;
        var mitteilung = false;
        int? ungeprueft = null;

        Spalten? spalten = null;
        foreach (var seite in seiten)
        {
            var zeilen = Zeilen(seite.Woerter);
            var kopf = zeilen.FindIndex(IstSpaltenkopf);
            if (kopf < 0)
            {
                // A last page may carry only the balances, a page may be empty; one with bookings needs its column titles.
                // Text that is neither is only let through when the balances at the end prove that no booking is missing.
                foreach (var zeile in zeilen)
                {
                    if (spalten is not null && Abschlusszeile(zeile, spalten) is { } posten)
                    {
                        abschluss = true;
                        Merken(posten);
                    }
                    else if (!abschluss && !IstKopfOderFuss(zeile))
                    {
                        ungeprueft ??= seite.Nummer;
                    }
                    else if (!abschluss && zeile.Any(wort => Datum(wort.Text) is not null) && zeile[^1].Text == "EUR")
                    {
                        return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.PdfAufbau, Seite: seite.Nummer)]);
                    }
                }

                continue;
            }

            spalten = SpaltenAus(zeilen[kopf]);
            if (eintraege.Count == 0 && iban is null)
            {
                var oben = string.Join(" ", zeilen.Take(kopf).SelectMany(zeile => zeile).Select(wort => wort.Text));
                iban = IbanAus(oben);
                (zeitraumVon, zeitraumBis) = ZeitraumAus(oben);
            }

            for (var index = kopf + 1; index < zeilen.Count; index++)
            {
                var zeile = zeilen[index];
                if (IstKopfOderFuss(zeile) || IstMonatsueberschrift(zeile))
                {
                    continue;
                }

                if (Abschlusszeile(zeile, spalten) is { } posten)
                {
                    abschluss = true;
                    Merken(posten);
                    continue;
                }

                if (abschluss)
                {
                    // After the balances only notes follow (when the list was made, by whom); nothing of a booking.
                    continue;
                }

                if (Buchungszeile(zeile, spalten) is { } neu)
                {
                    var eintrag = new Eintrag(seite.Nummer, neu.Datum, neu.Valuta, neu.Betrag);
                    eintrag.Text.AddRange(neu.Text);
                    eintraege.Add(eintrag);
                    mitteilung = false;
                    continue;
                }

                if (IstMitteilung(zeile, spalten))
                {
                    // A notice of the bank with a day but no amount (interest terms and the like): no booking; its text rows go with it.
                    mitteilung = true;
                    continue;
                }

                if (eintraege.Count > 0 && IstFortsetzung(zeile, spalten))
                {
                    if (!mitteilung)
                    {
                        Anhaengen(eintraege[^1].Text, zeile);
                    }

                    continue;
                }

                return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.PdfZeile, index + 1, seite.Nummer)]);
            }
        }

        if (eintraege.Count == 0)
        {
            // Text, but no booking in the form of the list: some other PDF.
            return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.PdfAufbau, Seite: 1)]);
        }

        if (eintraege.Count > Bankauszug.MaxZeilen)
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.ZuVieleZeilen, Gefunden: eintraege.Count)]);
        }

        var zeilenGelesen = new List<Bankzeile>(eintraege.Count);
        foreach (var eintrag in eintraege)
        {
            var text = Buchungstext.Normalisieren(string.Join(" ", eintrag.Text));
            if (text.Length > Buchungstext.MaxLength)
            {
                return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.TextZuLang, Seite: eintrag.Seite)]);
            }

            zeilenGelesen.Add(new Bankzeile(eintrag.Buchungsdatum, eintrag.Valuta, eintrag.Betrag, "EUR", text, null, Buchungstext.ZerlegenOhneParteiLabel(text)));
        }

        var kontrolle = anfang is null && ende is null && gutschriften is null && lastschriften is null
            ? null
            : new BankauszugKontrolle(anfang, ende, gutschriften, lastschriften);
        if (kontrolle is null && ungeprueft is { } ohneKopf)
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.PdfAufbau, Seite: ohneKopf)]);
        }

        if (kontrolle is not null && !Stimmt(kontrolle, zeilenGelesen))
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(LesefehlerGrund.PdfSummen)]);
        }

        return new Bankauszug(BankauszugArt.Pdf, iban, zeilenGelesen, kontrolle, [], zeitraumVon, zeitraumBis);

        // The first „Kontostand“ is the balance before the list, the second the one after it.
        void Merken(Posten posten)
        {
            switch (posten.Art)
            {
                case "Kontostand" when anfang is null:
                    anfang = posten.Betrag;
                    break;
                case "Kontostand":
                    ende = posten.Betrag;
                    break;
                case "Gutschriften":
                    gutschriften = posten.Betrag;
                    break;
                case "Lastschriften":
                    lastschriften = posten.Betrag;
                    break;
            }
        }
    }

    /// <summary>
    /// Whether the lines read match what the PDF states: credits and debits each add up to their sum, and the balance before
    /// plus both sums is the balance after. What the PDF does not state is not compared.
    /// </summary>
    public static bool Stimmt(BankauszugKontrolle kontrolle, IReadOnlyList<Bankzeile> zeilen)
    {
        ArgumentNullException.ThrowIfNull(kontrolle);
        ArgumentNullException.ThrowIfNull(zeilen);
        var plus = zeilen.Where(zeile => zeile.Betrag > 0).Sum(zeile => zeile.Betrag);
        var minus = zeilen.Where(zeile => zeile.Betrag < 0).Sum(zeile => zeile.Betrag);
        if (kontrolle.Gutschriften is { } g && g != plus)
        {
            return false;
        }

        // The list prints the debits with a minus; a positive figure means the same sum.
        if (kontrolle.Lastschriften is { } l && -Math.Abs(l) != minus)
        {
            return false;
        }

        return kontrolle is not { Anfangssaldo: { } anfang, Endsaldo: { } ende } || anfang + plus + minus == ende;
    }

    private static List<List<PdfWort>> Zeilen(IReadOnlyList<PdfWort> woerter)
    {
        var zeilen = new List<List<PdfWort>>();
        foreach (var wort in woerter.Where(wort => !string.IsNullOrWhiteSpace(wort.Text)).OrderByDescending(wort => wort.Grundlinie).ThenBy(wort => wort.Links))
        {
            if (zeilen.Count > 0 && Math.Abs(zeilen[^1][0].Grundlinie - wort.Grundlinie) < Zeilentoleranz)
            {
                zeilen[^1].Add(wort);
            }
            else
            {
                zeilen.Add([wort]);
            }
        }

        zeilen.ForEach(zeile => zeile.Sort((links, rechts) => links.Links.CompareTo(rechts.Links)));
        return zeilen;
    }

    private static bool IstSpaltenkopf(List<PdfWort> zeile)
    {
        var woerter = zeile.Select(wort => wort.Text).ToList();
        return woerter.Count == 4 && woerter[0] == "Datum" && woerter[1] == "Buchungstext" && woerter[2] == "Valuta" && woerter[3] == "Betrag";
    }

    private static Spalten SpaltenAus(List<PdfWort> kopf) => new(kopf[1].Links, kopf[2].Links, kopf[3].Rechts);

    /// <summary>The head of a page (when and what was printed) and its foot (the address and „3/9“).</summary>
    private static bool IstKopfOderFuss(List<PdfWort> zeile) =>
        zeile.Any(wort => wort.Text.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        || (zeile.Count == 1 && SeitenzahlPattern().IsMatch(zeile[0].Text));

    private static bool IstMonatsueberschrift(List<PdfWort> zeile) =>
        zeile.Count == 2 && Monate.Contains(zeile[0].Text) && JahrPattern().IsMatch(zeile[1].Text);

    private sealed record Neu(DateOnly Datum, DateOnly Valuta, decimal Betrag, IReadOnlyList<string> Text);

    /// <summary>The first row of a booking: its day left of the text, its Valuta in its column and its amount with „EUR“ at the right.</summary>
    private static Neu? Buchungszeile(List<PdfWort> zeile, Spalten spalten)
    {
        if (zeile.Count < 4
            || zeile[0].Rechts > spalten.Text + Spaltentoleranz
            || Datum(zeile[0].Text) is not { } datum
            || zeile[^1].Text != "EUR"
            || ElbaCsv.Betrag(zeile[^2].Text) is not { } betrag
            || Math.Abs(zeile[^2].Rechts - spalten.BetragRechts) > 3 * Spaltentoleranz)
        {
            return null;
        }

        var valutaWort = zeile.FindIndex(1, wort => Math.Abs(wort.Links - spalten.Valuta) < Spaltentoleranz);
        if (valutaWort < 0 || valutaWort != zeile.Count - 3 || Datum(zeile[valutaWort].Text) is not { } valuta)
        {
            return null;
        }

        var text = zeile.Skip(1).Take(valutaWort - 1).ToList();
        return text.All(wort => wort.Links >= spalten.Text - Spaltentoleranz && wort.Rechts < spalten.Valuta)
            ? new Neu(datum, valuta, betrag, [.. text.Select(wort => wort.Text)])
            : null;
    }

    /// <summary>
    /// Adds a continuation row to the text. A word the row before broke with a hyphen („Empfänger-“ / „Kennung:“) is joined
    /// again without blank, so that the label is recognised as in the CSV.
    /// </summary>
    private static void Anhaengen(List<string> text, List<PdfWort> zeile)
    {
        var woerter = zeile.Select(wort => wort.Text).ToList();
        if (text.Count > 0 && woerter.Count > 0 && text[^1] is { Length: >= 2 } letztes && letztes[^1] == '-' && char.IsLetter(letztes[^2]) && char.IsUpper(woerter[0][0]))
        {
            text[^1] = letztes + woerter[0];
            woerter.RemoveAt(0);
        }

        text.AddRange(woerter);
    }

    /// <summary>A notice of the bank: a day in the first column, text, and neither Valuta nor amount.</summary>
    private static bool IstMitteilung(List<PdfWort> zeile, Spalten spalten) =>
        zeile.Count >= 2
        && zeile[0].Rechts <= spalten.Text + Spaltentoleranz
        && Datum(zeile[0].Text) is not null
        && zeile.Skip(1).All(wort => wort.Links >= spalten.Text - Spaltentoleranz && wort.Rechts < spalten.Valuta - 2);

    /// <summary>A row that continues the text of the booking above: every word in the text column.</summary>
    private static bool IstFortsetzung(List<PdfWort> zeile, Spalten spalten) =>
        zeile.All(wort => wort.Links >= spalten.Text - Spaltentoleranz && wort.Rechts < spalten.Valuta - 2);

    private sealed record Posten(string Art, decimal Betrag);

    /// <summary>„Kontostand per …“, „Gutschriften“, „Lastschriften“ at the end of the list, each with its amount in euro.</summary>
    private static Posten? Abschlusszeile(List<PdfWort> zeile, Spalten spalten)
    {
        if (zeile.Count < 3
            || zeile[0].Links > spalten.Text - Spaltentoleranz
            || zeile[0].Text is not ("Kontostand" or "Gutschriften" or "Lastschriften")
            || zeile[^1].Text != "EUR"
            || ElbaCsv.Betrag(zeile[^2].Text) is not { } betrag)
        {
            return null;
        }

        return new Posten(zeile[0].Text, betrag);
    }

    private static DateOnly? Datum(string text) => ElbaCsv.Datum(text);

    /// <summary>The first IBAN in the head of the list, written in groups or without blanks.</summary>
    private static string? IbanAus(string text) =>
        IbanPattern().Match(text) is { Success: true } match ? Buchungstext.Kompakt(match.Value) : null;

    /// <summary>„Buchungstag: 01.10.2026 - 30.11.2026“ in the head: the days the list was asked for.</summary>
    private static (DateOnly? Von, DateOnly? Bis) ZeitraumAus(string text)
    {
        var match = ZeitraumPattern().Match(text);
        return match.Success ? (Datum(match.Groups["von"].Value), Datum(match.Groups["bis"].Value)) : (null, null);
    }

    [GeneratedRegex(@"^\d{1,3}/\d{1,3}$")]
    private static partial Regex SeitenzahlPattern();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex JahrPattern();

    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?: ?[0-9A-Z]{4}){3,7}(?: ?[0-9A-Z]{1,3})?\b")]
    private static partial Regex IbanPattern();

    [GeneratedRegex(@"(?<von>\d{2}\.\d{2}\.\d{4})\s*-\s*(?<bis>\d{2}\.\d{2}\.\d{4})")]
    private static partial Regex ZeitraumPattern();
}
