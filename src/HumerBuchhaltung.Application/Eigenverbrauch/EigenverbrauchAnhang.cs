using System.Globalization;
using HumerBuchhaltung.Domain.Eigenverbrauch;

namespace HumerBuchhaltung.Application.Eigenverbrauch;

/// <summary>A label and its value, printed as one row.</summary>
public sealed record AnhangWert(string Bezeichnung, string Wert);

/// <summary>A table: its head and rows of text; the columns from <see cref="ZahlenAb"/> on hold figures and are right-aligned.</summary>
public sealed record AnhangTabelle(IReadOnlyList<string> Kopf, IReadOnlyList<IReadOnlyList<string>> Zeilen, int ZahlenAb, IReadOnlyList<string>? Summe = null);

/// <summary>One part of the annex: a heading, rows of values, a table and paragraphs, each optional.</summary>
public sealed record AnhangAbschnitt(string Ueberschrift, IReadOnlyList<AnhangWert> Werte, AnhangTabelle? Tabelle, IReadOnlyList<string> Absaetze);

/// <summary>
/// What the annex „Berechnung Eigenverbrauch JJJJ“ says, as text, before it is laid out as a PDF. The
/// figures come from the one <see cref="EigenverbrauchBerechnung"/> the screen showed and the snapshot keeps.
/// <see cref="Stichworte"/> repeat the key figures in plain ASCII for the document properties of the PDF.
/// </summary>
public sealed record EigenverbrauchAnhang(string Titel, string Untertitel, IReadOnlyList<AnhangAbschnitt> Abschnitte, string Stichworte)
{
    /// <summary>Every text of the annex in reading order, for searching it.</summary>
    public IEnumerable<string> Texte()
    {
        yield return Titel;
        yield return Untertitel;
        foreach (var abschnitt in Abschnitte)
        {
            yield return abschnitt.Ueberschrift;
            foreach (var wert in abschnitt.Werte)
            {
                yield return $"{wert.Bezeichnung}: {wert.Wert}";
            }

            if (abschnitt.Tabelle is { } tabelle)
            {
                yield return string.Join(" | ", tabelle.Kopf);
                foreach (var zeile in tabelle.Zeilen)
                {
                    yield return string.Join(" | ", zeile);
                }

                if (tabelle.Summe is { } summe)
                {
                    yield return string.Join(" | ", summe);
                }
            }

            foreach (var absatz in abschnitt.Absaetze)
            {
                yield return absatz;
            }
        }
    }
}

/// <summary>What the transfer adds to the calculation for the annex: who, when, which Buchung.</summary>
public sealed record EigenverbrauchAnhangDaten(
    string MandantName,
    string StandortName,
    EigenverbrauchJahrData Einstellungen,
    EigenverbrauchBerechnung Berechnung,
    string Belegnummer,
    DateOnly Buchungsdatum,
    string KategorieName,
    string PartnerName,
    string SteuerschluesselLabel,
    DateTimeOffset UebernommenAm,
    string UebernommenVon);

/// <summary>Builds the text of the annex from the calculation. A rule of the application: what the annex says, not how it looks.</summary>
public static class EigenverbrauchAnhangInhalt
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public static string Dateiname(int jahr) => string.Create(CultureInfo.InvariantCulture, $"Berechnung Eigenverbrauch {jahr}.pdf");

    public static EigenverbrauchAnhang Erstellen(EigenverbrauchAnhangDaten daten, TimeZoneInfo zeitzone)
    {
        ArgumentNullException.ThrowIfNull(daten);
        ArgumentNullException.ThrowIfNull(zeitzone);
        var b = daten.Berechnung;
        var ergebnis = b.Ergebnis ?? throw new ArgumentException("The annex is made of a calculation with a result.", nameof(daten));
        var jahr = b.Jahr.ToString(CultureInfo.InvariantCulture);
        var e = daten.Einstellungen;

        var eigenerWert = b.Methode == Bewertungsmethode.EigenerWert ? b.EigenerWert : null;
        var ergebnisWerte = new List<AnhangWert>
        {
            new("Selbst verbrauchter Strom", EigenverbrauchRechner.Kwh(ergebnis.Kwh)),
            new(eigenerWert is null ? "Zukaufspreis" : "Eigener Wert", $"{EigenverbrauchRechner.Cent(ergebnis.Durchschnittspreis)} je kWh"),
            new("Betrag netto", EigenverbrauchRechner.Euro(ergebnis.BetragNetto)),
        };
        if (b.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig)
        {
            ergebnisWerte.Add(new($"Umsatzsteuer {b.UmsatzsteuerSatzProzent.ToString("0.##", Deutsch)} %", EigenverbrauchRechner.Euro(ergebnis.Umsatzsteuer)));
            ergebnisWerte.Add(new("Betrag brutto", EigenverbrauchRechner.Euro(ergebnis.BetragBrutto)));
        }

        var mengen = b.Mengen.SelectMany(stand => stand.Quellen.Select(quelle => (IReadOnlyList<string>)
        [
            EigenverbrauchRechner.Name(stand.Menge),
            EigenverbrauchRechner.Name(quelle.Art) + (quelle.Note is { } note ? $" ({note})" : string.Empty) + (quelle.Gewaehlt ? " – gewählt" : string.Empty),
            EigenverbrauchRechner.Kwh(quelle.Kwh),
            quelle.DifferenzKwh is { } differenz ? $"{Vorzeichen(differenz, "#,##0.###")} kWh" + (quelle.DifferenzProzent is { } prozent ? $" ({Vorzeichen(prozent, "0.0#")} %)" : string.Empty) : string.Empty,
        ])).ToList();

        var rechnungen = b.Rechnungen.Select(zeile => (IReadOnlyList<string>)
        [
            $"{Datum(zeile.Von)} – {Datum(zeile.Bis)}",
            zeile.LieferantName ?? string.Empty,
            EigenverbrauchRechner.Kwh(zeile.Kwh),
            EigenverbrauchRechner.Euro(zeile.EnergiekostenNetto),
            zeile.TageImJahr == zeile.Tage ? "ganz" : $"{zeile.TageImJahr} von {zeile.Tage} Tagen",
            EigenverbrauchRechner.Kwh(zeile.KwhAngesetzt),
            EigenverbrauchRechner.Euro(zeile.KostenAngesetzt),
        ]).ToList();

        var bewertungstext = eigenerWert is { } wert
            ? $"mit einem eigenen Wert je kWh ({wert.Quelle})"
            : $"mit dem durchschnittlichen Energiepreis der Lieferantenrechnungen {jahr}";
        var rechnungenTabelle = new AnhangTabelle(
            ["Zeitraum", "Lieferant", "kWh", "Energiekosten netto", "im Jahr", "kWh angesetzt", "Kosten angesetzt"],
            rechnungen,
            2,
            ["Summe", string.Empty, string.Empty, string.Empty, string.Empty, EigenverbrauchRechner.Kwh(b.Preis.KwhSumme), EigenverbrauchRechner.Euro(b.Preis.KostenSumme)]);
        var anteilig = $"Eine Rechnung, deren Zeitraum über das Jahr hinausreicht, zählt mit dem Anteil ihrer Tage in {jahr}; kWh und Kosten im selben Verhältnis.";
        var exakt = b.Befunde.Where(befund => befund.Code == EigenverbrauchBefundCode.ExakterPreis).Select(befund => befund.Text).ToList();

        // The price of the valuation: the own value with its source, else the purchase price of the invoices. With an own
        // value, invoices entered are printed for comparison.
        var preisAbschnitte = eigenerWert is { } eigener
            ? new List<AnhangAbschnitt>
            {
                new("Eigener Wert je kWh", [
                        new("Wert", $"{EigenverbrauchRechner.Cent(eigener.Cent / 100m)} je kWh"),
                        new("Quelle", eigener.Quelle),

                        // A transfer made before the own value counted as entered kept the value rounded to a tenth of a cent.
                        .. ergebnis.Durchschnittspreis != eigener.Cent / 100m
                            ? new[] { new AnhangWert("Gerundet", $"{EigenverbrauchRechner.Cent(ergebnis.Durchschnittspreis)} je kWh") }
                            : [],
                    ],
                    null,
                    [b.Rundungsregel ?? EigenverbrauchRechner.RundungsregelEigenerWert, .. exakt]),
            }
            : [
                new("Rechnungen des Stromlieferanten", [], rechnungenTabelle, [anteilig]),
                new("Zukaufspreis", [
                        new("Energiekosten netto ÷ kWh", $"{EigenverbrauchRechner.Euro(b.Preis.KostenSumme)} ÷ {EigenverbrauchRechner.Kwh(b.Preis.KwhSumme)}"),
                        new("Genau", $"{EigenverbrauchRechner.Cent(b.Preis.Exakt!.Value)} je kWh"),
                        new("Gerundet", $"{EigenverbrauchRechner.Cent(ergebnis.Durchschnittspreis)} je kWh"),
                    ],
                    null,
                    [EigenverbrauchRechner.Rundungsregel, .. exakt]),
            ];
        if (eigenerWert is not null && b.Rechnungen.Count > 0)
        {
            preisAbschnitte.Add(new("Rechnungen des Stromlieferanten – zum Vergleich", [], rechnungenTabelle,
            [
                anteilig,
                .. b.Befunde.Where(befund => befund.Code == EigenverbrauchBefundCode.Bewertungsvergleich).Select(befund => befund.Text),
            ]));
        }

        var bewertungWerte = new List<AnhangWert> { new("Bewertung", $"{EigenverbrauchRechner.Name(b.Methode)} – {EigenverbrauchRechner.BewertungHinweis}") };
        if (eigenerWert is null)
        {
            bewertungWerte.Add(new("Preisbestandteile", Bestandteile(e.Preisbestandteile)));
            bewertungWerte.Add(new("Begründung", e.PreisbestandteileBegruendung ?? string.Empty));
        }

        List<AnhangAbschnitt> abschnitte =
        [
            new("Ergebnis", ergebnisWerte, null,
            [
                $"Der selbst verbrauchte Photovoltaikstrom (Erzeugung − Verkauf) wird {bewertungstext} bewertet: " +
                $"{EigenverbrauchRechner.Kwh(ergebnis.Kwh)} × {EigenverbrauchRechner.Cent(ergebnis.Durchschnittspreis)} = {EigenverbrauchRechner.Euro(ergebnis.BetragNetto)} netto.",
                b.Bewertung ?? EigenverbrauchRechner.Bewertung(b.Methode, eigenerWert, b.Preis.Gerundet),
            ]),
            new("Mengen am Hauszähler", [
                    new("Zukauf", Menge(b, EigenverbrauchMenge.Zukauf)),
                    new("Erzeugung", Menge(b, EigenverbrauchMenge.Erzeugung)),
                    new("Verkauf (Einspeisung)", Menge(b, EigenverbrauchMenge.Verkauf)),
                    new("Verbrauch am Standort (Zukauf + Erzeugung − Verkauf)", b.StandortverbrauchKwh is { } verbrauch ? EigenverbrauchRechner.Kwh(verbrauch) : "–"),
                    new("Eigenverbrauch (Erzeugung − Verkauf)", EigenverbrauchRechner.Kwh(ergebnis.Kwh)),
                ],
                new AnhangTabelle(["Menge", "Quelle", "kWh", "Abweichung zur gewählten"], mengen, 2),
                ["Liegen für eine Menge mehrere Quellen vor, zählt die gewählte; die Abweichung der anderen steht daneben."]),
            .. preisAbschnitte,
            new("Bewertung und Einstellungen", [
                    .. bewertungWerte,
                    new("Umsatzsteuer", b.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig
                        ? $"umsatzsteuerpflichtig ({daten.SteuerschluesselLabel})"
                        : "keine Umsatzsteuer – gewählte Behandlung; die UVA bleibt unberührt"),
                    new("Begründung", e.UmsatzsteuerBegruendung ?? string.Empty),
                ],
                null,
                e.Note is { } notiz ? [notiz] : []),
            new("Befunde der Plausibilitätsprüfung", [], null,
                [.. b.Befunde.Where(befund => befund.Code is not (EigenverbrauchBefundCode.ExakterPreis or EigenverbrauchBefundCode.Bewertungsvergleich)).Select(befund => $"{Stufe(befund.Stufe)}: {befund.Text}")]),
            new("Übernahme in die Buchhaltung", [
                    new("Buchung", $"{daten.Belegnummer} vom {Datum(daten.Buchungsdatum)}, Einnahme auf „{daten.KategorieName}“"),
                    new("Geschäftspartner", daten.PartnerName),
                    new("Übernommen", $"am {TimeZoneInfo.ConvertTime(daten.UebernommenAm, zeitzone).ToString("dd.MM.yyyy 'um' HH:mm", Deutsch)} von {daten.UebernommenVon}"),
                ],
                null,
                ["Die Buchung zählt am 31.12. als Einnahme des Jahres; es fließt kein Geld (Zahlungsweg „Entnahme“). Nach der Übernahme ändert sich diese Berechnung nicht mehr; eine Korrektur nimmt die Übernahme zurück."]),
        ];

        var stichworte = string.Create(
            CultureInfo.InvariantCulture,
            $"Eigenverbrauch {jahr}; Bewertung {b.Methode}; kWh {ergebnis.Kwh}; Preis {ergebnis.Durchschnittspreis} EUR/kWh; Netto {ergebnis.BetragNetto} EUR; Umsatzsteuer {ergebnis.Umsatzsteuer} EUR; Brutto {ergebnis.BetragBrutto} EUR; {daten.Belegnummer}");
        return new EigenverbrauchAnhang(
            $"Berechnung Eigenverbrauch {jahr}",
            $"{daten.MandantName} · Standort {daten.StandortName}",
            abschnitte,
            stichworte);
    }

    private static string Menge(EigenverbrauchBerechnung berechnung, EigenverbrauchMenge menge)
    {
        var stand = berechnung.Menge(menge);
        var gewaehlt = stand.Quellen.FirstOrDefault(quelle => quelle.Gewaehlt);
        return stand.Kwh is { } kwh ? $"{EigenverbrauchRechner.Kwh(kwh)} ({EigenverbrauchRechner.Name(gewaehlt!.Art)})" : "–";
    }

    private static string Bestandteile(Preisbestandteile? teile)
    {
        if (teile is not { } value)
        {
            return string.Empty;
        }

        var namen = new List<string>();
        if (value.HasFlag(Preisbestandteile.Energiepreis))
        {
            namen.Add("Energiepreis");
        }

        if (value.HasFlag(Preisbestandteile.Grundpreis))
        {
            namen.Add("Grundpreis");
        }

        if (value.HasFlag(Preisbestandteile.Netzentgelte))
        {
            namen.Add("Netzentgelte");
        }

        if (value.HasFlag(Preisbestandteile.AbgabenUndSteuern))
        {
            namen.Add("Abgaben und Steuern");
        }

        return string.Join(", ", namen);
    }

    private static string Stufe(EigenverbrauchBefundStufe stufe) => stufe switch
    {
        EigenverbrauchBefundStufe.Pruefen => "Bitte prüfen",
        EigenverbrauchBefundStufe.Fehlt => "Fehlt",
        _ => "Hinweis",
    };

    private static string Datum(DateOnly datum) => datum.ToString("dd.MM.yyyy", Deutsch);

    private static string Vorzeichen(decimal value, string format) => value.ToString($"+{format};−{format};0", Deutsch);
}
