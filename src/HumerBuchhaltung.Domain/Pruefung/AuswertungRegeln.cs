using HumerBuchhaltung.Domain.Auswertung;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// Positions of the year that count in no line of the Einnahmen-Ausgaben-Rechnung (its „nicht zugeordnet“): their Kategorie
/// names no line for the year, or one the rule set does not have for its side. While there are any, the result is not final.
/// One hint per Kategorie.
/// </summary>
public sealed class KategorieOhneZeileRegel() : Pruefregel("KategorieOhneZeile", "Kategorie ohne Zeile")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var jahr = grundlagen.Umfang.Jahr;
        foreach (var gruppe in grundlagen.NichtZugeordnet.GroupBy(posten => (posten.KategorieId, posten.Kategorie)))
        {
            var anzahl = gruppe.Count();
            var grund = gruppe.First().Grund switch
            {
                NichtZugeordnetGrund.KeineZeile => $"führt {jahr} in keine Zeile der Einnahmen-Ausgaben-Rechnung",
                NichtZugeordnetGrund.ZeileNichtImRegelwerk => $"nennt für {jahr} eine Zeile, die es im Regelwerk {jahr} nicht gibt",
                NichtZugeordnetGrund.ZeilePasstNichtZurArt => $"nennt für {jahr} eine Zeile der anderen Seite (Einnahmen statt Ausgaben oder umgekehrt)",
                _ => "zählt in keiner Zeile",
            };
            var kategorie = gruppe.Key.KategorieId is { } id ? grundlagen.KategorieVon(id) : null;
            var verweis = kategorie is not null
                ? grundlagen.Verweis(kategorie)
                : new PruefVerweis(PruefVerweisArt.Kategorie, gruppe.Key.KategorieId?.ToString() ?? gruppe.Key.Kategorie, gruppe.Key.Kategorie, Jahr: jahr);
            yield return Hinweis(
                PruefSchwere.Fehler,
                $"Die Kategorie „{gruppe.Key.Kategorie}“ {grund}; {PruefText.Anzahl(anzahl, "Position zählt", "Positionen zählen")} dort nirgends. Bitte unter Stammdaten → Kategorien die Zeile für {jahr} wählen.",
                [verweis],
                Inv($"{jahr}"),
                Inv($"{anzahl}"));
        }
    }
}

/// <summary>
/// More than the limit for geringwertige Wirtschaftsgüter of the year (from the rule set) in a line where the purchase of an asset
/// is easily booked as an expense (<c>GeringwertigeWirtschaftsgueter.WirktWieAnlagenkauf</c>, as the Einnahmen-Ausgaben-Rechnung
/// marks it): it probably belongs into the Anlagenverzeichnis and is depreciated.
/// </summary>
public sealed class GwgAlsAusgabeRegel() : Pruefregel("GwgAlsAusgabe", "Anschaffung als Ausgabe?")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var grenze = grundlagen.Regelwerk?.GeringwertigeWirtschaftsgueter.Grenze;
        foreach (var posten in grundlagen.Auswertungsposten.Where(posten => posten.Hinweis == PostenHinweis.UeberGwgGrenze))
        {
            var zeile = posten.Zeile ?? "einer Ausgabenzeile";
            if (posten.Zeile is { } code && grundlagen.Regelwerk is { } regelwerk && regelwerk.Gliederung.TryGet(code, out var line))
            {
                zeile = line.Label;
            }

            var grenzeText = grenze is { } betrag ? $" ({PruefText.Euro(betrag)} netto im Jahr {grundlagen.Umfang.Jahr})" : string.Empty;
            yield return Hinweis(
                PruefSchwere.BitteAnsehen,
                $"{Bezeichnung(grundlagen, posten)}: {PruefText.Euro(posten.Netto)} netto in „{zeile}“ – mehr als die Grenze für geringwertige Wirtschaftsgüter{grenzeText}. Ist es die Anschaffung eines Wirtschaftsguts, gehört sie ins Anlagenverzeichnis und wird abgeschrieben.",
                Verweise(grundlagen, posten),
                Zusatz(posten));
        }
    }

    internal static string Bezeichnung(PruefGrundlagen grundlagen, PruefAuswertungsposten posten)
    {
        var buchung = posten.BuchungId is { } id ? grundlagen.AlleBuchungen.FirstOrDefault(entry => entry.Id == id) : null;
        var text = buchung is null ? $"„{posten.Text}“" : $"{grundlagen.Bezeichnung(buchung)}, „{posten.Text}“";
        return text;
    }

    internal static IReadOnlyList<PruefVerweis> Verweise(PruefGrundlagen grundlagen, PruefAuswertungsposten posten)
    {
        var buchung = posten.BuchungId is { } id ? grundlagen.AlleBuchungen.FirstOrDefault(entry => entry.Id == id) : null;
        return buchung is not null ? [grundlagen.Verweis(buchung)]
            : posten.BuchungId is { } buchungId ? [PruefVerweis.Of(PruefVerweisArt.Buchung, buchungId, posten.Text, jahr: grundlagen.Umfang.Jahr)]
            : posten.WirtschaftsgutId is { } gut ? [PruefVerweis.Of(PruefVerweisArt.Wirtschaftsgut, gut, posten.Text, jahr: grundlagen.Umfang.Jahr)]
            : [new PruefVerweis(PruefVerweisArt.EinnahmenAusgaben, grundlagen.Umfang.Kennung, $"Einnahmen-Ausgaben-Rechnung {grundlagen.Umfang.Jahr}", Jahr: grundlagen.Umfang.Jahr)];
    }

    internal static string? Zusatz(PruefAuswertungsposten posten) => posten.Nr is { } nr ? Inv($"P{nr}") : null;
}

/// <summary>
/// The purchase of a Wirtschaftsgut whose Position feeds an expense line as well (as the Einnahmen-Ausgaben-Rechnung marks it):
/// the cost counts twice, as expense and through the depreciation.
/// </summary>
public sealed class AnschaffungAlsAusgabeRegel() : Pruefregel("AnschaffungAlsAusgabe", "Anschaffung zählt doppelt")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var posten in grundlagen.Auswertungsposten.Where(posten => posten.Hinweis == PostenHinweis.AnschaffungAlsAusgabe))
        {
            yield return Hinweis(
                PruefSchwere.Fehler,
                $"{GwgAlsAusgabeRegel.Bezeichnung(grundlagen, posten)}: Die Buchung ist die Anschaffung eines Wirtschaftsguts im Anlagenverzeichnis, die Position zählt aber zugleich als Ausgabe ({PruefText.Euro(posten.Netto)} netto) – so zählen die Kosten doppelt. Bitte für die Position eine Kategorie des Anlagenzugangs wählen.",
                GwgAlsAusgabeRegel.Verweise(grundlagen, posten),
                GwgAlsAusgabeRegel.Zusatz(posten));
        }
    }
}

/// <summary>
/// A technische Anlage with income in the year but no depreciation (from the Einnahmen-Ausgaben-Rechnung per Anlage): a
/// Wirtschaftsgut may be missing in the Anlagenverzeichnis. Right for a plant that is fully depreciated – then „bewusst so“.
/// </summary>
public sealed class AnlageOhneAbschreibungRegel() : Pruefregel("AnlageOhneAbschreibung", "Anlage ohne Abschreibung")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var jahr = grundlagen.Umfang.Jahr;
        foreach (var anlage in grundlagen.Anlagenergebnisse.Where(anlage => anlage.Einnahmen > 0m && anlage.Abschreibung == 0m))
        {
            yield return Hinweis(
                PruefSchwere.Hinweis,
                $"Die Anlage „{anlage.Name}“ hat {jahr} Einnahmen von {PruefText.Euro(anlage.Einnahmen)}, aber keine Abschreibung. Fehlt ihr Wirtschaftsgut im Anlagenverzeichnis? Ist sie schon ganz abgeschrieben, als bewusst so vermerken.",
                [PruefVerweis.Of(PruefVerweisArt.TechnischeAnlage, anlage.TechnischeAnlageId, anlage.Name, jahr: jahr)],
                Inv($"{jahr}"));
        }
    }
}

/// <summary>
/// The Kleinunternehmer limit or a limit of the GSVG exemption of the year near (a hint) or exceeded (Fehler), as their own
/// counters say: the rule only passes on what they found, with their sentence.
/// </summary>
public sealed class GrenzeRegel() : Pruefregel("Grenze", "Grenze nahe oder überschritten")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var jahr = grundlagen.Umfang.Jahr;
        foreach (var grenze in grundlagen.Grenzen)
        {
            var (art, titel) = grenze.Art == PruefGrenzeArt.Kleinunternehmer
                ? (PruefVerweisArt.Kleinunternehmer, $"Kleinunternehmergrenze {jahr}")
                : (PruefVerweisArt.Sozialversicherung, $"Ausnahme von der Pflichtversicherung {jahr}");
            var sofort = grenze.Toleranzgrenze is { } toleranz && grenze.Betrag > toleranz;
            yield return Hinweis(
                grenze.Ueberschritten ? PruefSchwere.Fehler : PruefSchwere.Hinweis,
                $"{titel}: {Satz(grenze, jahr)}",
                [new PruefVerweis(art, Inv($"{jahr}"), titel, Jahr: jahr)],
                grenze.Art.ToString(),
                grenze.Ueberschritten ? (sofort ? "sofort" : "ueberschritten") : "naehert-sich");
        }
    }

    private static string Satz(PruefGrenze grenze, int jahr)
    {
        var betrag = PruefText.Euro(grenze.Betrag);
        var limit = PruefText.Euro(grenze.Grenze);
        return grenze.Art switch
        {
            PruefGrenzeArt.Kleinunternehmer when !grenze.Ueberschritten =>
                $"Der Umsatz liegt bei {betrag} und nähert sich der Grenze von {limit}. Bitte im Blick behalten; wird sie überschritten, endet die Befreiung.",
            PruefGrenzeArt.Kleinunternehmer when grenze.Toleranzgrenze is { } toleranz && grenze.Betrag > toleranz =>
                $"Der Umsatz von {betrag} liegt über der Toleranzgrenze von {PruefText.Euro(toleranz)}: Die Befreiung endet sofort. Bitte mit der Steuerberatung klären, ab wann Umsatzsteuer zu verrechnen ist.",
            PruefGrenzeArt.Kleinunternehmer =>
                $"Der Umsatz von {betrag} liegt über der Grenze von {limit}, aber innerhalb der Toleranz: Die Befreiung endet mit Jahresende. Bitte das Steuerprofil für {jahr + 1} anpassen.",
            _ =>
                (grenze.Art, grenze.Ueberschritten) switch
                {
                    (PruefGrenzeArt.GsvgEinkuenfte, true) => $"Die Einkünfte (Ergebnis nach Grundfreibetrag) liegen mit {betrag} über der Grenze von {limit}. ",
                    (PruefGrenzeArt.GsvgEinkuenfte, false) => $"Die Einkünfte (Ergebnis nach Grundfreibetrag) nähern sich mit {betrag} der Grenze von {limit}. ",
                    (_, true) => $"Der Umsatz liegt mit {betrag} über der Grenze von {limit}. ",
                    _ => $"Der Umsatz nähert sich mit {betrag} der Grenze von {limit}. ",
                }
                + (grenze.Ueberschritten
                    ? "Damit fällt die Ausnahme für das ganze Jahr weg; bitte innerhalb eines Monats der SVS melden."
                    : "Bitte im Blick behalten; wird sie überschritten, fällt die Ausnahme für das ganze Jahr weg."),
        };
    }
}
