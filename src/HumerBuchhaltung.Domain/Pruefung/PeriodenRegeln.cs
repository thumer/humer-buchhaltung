using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// A typo in the year of a date (T4a): two dates of a Buchung lie a year or more apart, yet day and month nearly match – most
/// likely one of them has the wrong year („2023“ for „2026“). Also a date far from the day the Buchung came into the books, or a
/// row of the takeover dated years away from the quarter of the workbook it stood in. Reads the Buchungen of the scope and those
/// entered in the year of the scope that count elsewhere by their dates (<see cref="PruefGrundlagen.ImJahrErfasst"/>).
/// </summary>
/// <remarks>
/// <para>
/// Two dates: more than <see cref="MindestAbstandTage"/> days apart and, put into the same year, within
/// <see cref="TagUndMonatTage"/> days of each other. A Leistungsdatum up to <see cref="VorausTage"/> days (about 13 months) after
/// the other date is a bill in advance, no typo.
/// </para>
/// <para>
/// Against the day the Buchung came into the books, by its Belegdatum (a service may lie long back, a payment may be entered
/// late): more than <see cref="VorErfassungTage"/> days before it, or more than
/// <see cref="VorErfassungMusterTage"/> days before it with day and month within <see cref="ErfassungMusterTage"/> days of that day
/// (exactly a year back); a Belegdatum more than <see cref="NachErfassungTage"/> days after it. A payment or a service may lie
/// ahead of the day of entry, a document hardly. Not for the takeover: its rows are entered late by nature; they are measured
/// against the quarter of their workbook, more than <see cref="AusserhalbAufstellungTage"/> days outside it.
/// </para>
/// </remarks>
public sealed class DatumJahrRegel() : Pruefregel("DatumJahr", "Datum mit falschem Jahr?")
{
    public const int MindestAbstandTage = 300;

    public const int TagUndMonatTage = 62;

    public const int VorausTage = 400;

    public const int VorErfassungTage = 400;

    public const int VorErfassungMusterTage = 330;

    public const int ErfassungMusterTage = 31;

    public const int NachErfassungTage = 62;

    public const int AusserhalbAufstellungTage = 300;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Concat(grundlagen.ImJahrErfasst).DistinctBy(buchung => buchung.Id).Where(buchung => !buchung.IstStorno))
        {
            if (Befund(buchung) is { } satz)
            {
                yield return Hinweis(PruefSchwere.BitteAnsehen, $"{grundlagen.Bezeichnung(buchung)}: {satz}", [grundlagen.Verweis(buchung)], standZusatz: buchung.Termine);
            }
        }
    }

    /// <summary>What is wrong with the dates of the Buchung, or null. Also used by the other rules of dates, so that a typo is reported once.</summary>
    internal static string? Befund(PruefBuchung buchung)
    {
        var daten = Daten(buchung);
        foreach (var (name, tag) in daten)
        {
            foreach (var (andererName, andererTag) in daten.Where(entry => entry.Name != name && entry.Tag.Year != tag.Year))
            {
                if (Math.Abs(tag.DayNumber - andererTag.DayNumber) <= MindestAbstandTage
                    || Math.Abs(ImJahr(tag, andererTag.Year).DayNumber - andererTag.DayNumber) > TagUndMonatTage
                    || Vorausrechnung(name, tag, andererName, andererTag))
                {
                    continue;
                }

                // With three dates, the odd one out is the wrong one; with two it cannot be told.
                var jahre = Math.Abs(tag.Year - andererTag.Year);
                var mitJahr = daten.Count(entry => entry.Tag.Year == tag.Year);
                var mitAnderemJahr = daten.Count(entry => entry.Tag.Year == andererTag.Year);
                (string Name, DateOnly Tag, DateOnly Neben)? einzeln = mitJahr == 1 && mitAnderemJahr >= 2 ? (name, tag, andererTag)
                    : mitAnderemJahr == 1 && mitJahr >= 2 ? (andererName, andererTag, tag)
                    : null;
                return einzeln is { } falsch
                    ? $"Das {falsch.Name} {PruefText.Datum(falsch.Tag)} weicht um {JahreText(jahre)} von den übrigen Daten ab ({PruefText.Datum(falsch.Neben)}), Tag und Monat passen aber fast. Ein Tippfehler im Jahr? Bitte das Datum laut Beleg eintragen."
                    : $"{name} {PruefText.Datum(tag)} und {andererName} {PruefText.Datum(andererTag)} liegen {JahreText(jahre)} auseinander, Tag und Monat passen aber fast. Ein Tippfehler im Jahr? Bitte das Datum laut Beleg eintragen.";
            }
        }

        return buchung.Herkunft == Herkunft.Uebernahme ? GegenAufstellung(buchung, daten) : GegenErfassung(buchung, daten);
    }

    /// <summary>A Leistungsdatum up to about 13 months after the other date: a bill or a credit in advance.</summary>
    private static bool Vorausrechnung(string name, DateOnly tag, string andererName, DateOnly andererTag) =>
        (name == "Leistungsdatum" && tag > andererTag && tag.DayNumber - andererTag.DayNumber <= VorausTage)
        || (andererName == "Leistungsdatum" && andererTag > tag && andererTag.DayNumber - tag.DayNumber <= VorausTage);

    /// <summary>A row of the takeover: its dates against the quarter of the workbook it stood in.</summary>
    private static string? GegenAufstellung(PruefBuchung buchung, List<(string Name, DateOnly Tag)> daten)
    {
        if (buchung.ErwarteterZeitraum is not { } aufstellung)
        {
            return null;
        }

        var fruehestes = daten.MinBy(entry => entry.Tag);
        if (aufstellung.Von.DayNumber - fruehestes.Tag.DayNumber > AusserhalbAufstellungTage)
        {
            return $"Das {fruehestes.Name} {PruefText.Datum(fruehestes.Tag)} liegt {JahreText(Math.Max(1, aufstellung.Von.Year - fruehestes.Tag.Year))} vor dem {aufstellung.Bezeichnung}, in dessen Aufstellung die Buchung stand. Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen.";
        }

        var spaetestes = daten.Where(entry => entry.Name != "Leistungsdatum").MaxBy(entry => entry.Tag);
        return spaetestes.Tag.DayNumber - aufstellung.Bis.DayNumber > AusserhalbAufstellungTage
            ? $"Das {spaetestes.Name} {PruefText.Datum(spaetestes.Tag)} liegt weit nach dem {aufstellung.Bezeichnung}, in dessen Aufstellung die Buchung stand. Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen."
            : null;
    }

    /// <summary>A Buchung entered or handed in: its dates against the day it came into the books.</summary>
    private static string? GegenErfassung(PruefBuchung buchung, List<(string Name, DateOnly Tag)> daten)
    {
        if ((buchung.ErfasstAm ?? buchung.BestaetigtAm) is not { } moment)
        {
            return null;
        }

        // The date of the document: a service may lie long back (a credit for December), a payment may be entered late.
        var erfasst = DateOnly.FromDateTime(moment.DateTime);
        var beleg = buchung.Belegdatum;
        var davor = erfasst.DayNumber - beleg.DayNumber;
        if (davor > VorErfassungTage)
        {
            return $"Das Belegdatum {PruefText.Datum(beleg)} liegt mehr als ein Jahr vor dem Tag, an dem die Buchung erfasst wurde ({PruefText.Datum(erfasst)}). Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen.";
        }

        if (davor > VorErfassungMusterTage && Math.Abs(ImJahr(beleg, erfasst.Year).DayNumber - erfasst.DayNumber) <= ErfassungMusterTage)
        {
            return $"Das Belegdatum {PruefText.Datum(beleg)} liegt fast genau ein Jahr vor dem Tag, an dem die Buchung erfasst wurde ({PruefText.Datum(erfasst)}). Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen.";
        }

        return buchung.Belegdatum.DayNumber - erfasst.DayNumber > NachErfassungTage
            ? $"Das Belegdatum {PruefText.Datum(buchung.Belegdatum)} liegt weit nach dem Tag, an dem die Buchung erfasst wurde ({PruefText.Datum(erfasst)}). Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen."
            : null;
    }

    internal static List<(string Name, DateOnly Tag)> Daten(PruefBuchung buchung)
    {
        var daten = new List<(string Name, DateOnly Tag)> { ("Belegdatum", buchung.Belegdatum) };
        if (buchung.Leistungsdatum is { } leistung)
        {
            daten.Add(("Leistungsdatum", leistung));
        }

        if (buchung.Zahlungsdatum is { } zahlung)
        {
            daten.Add(("Zahlungsdatum", zahlung));
        }

        return daten;
    }

    private static DateOnly ImJahr(DateOnly tag, int jahr) => new(jahr, tag.Month, Math.Min(tag.Day, DateTime.DaysInMonth(jahr, tag.Month)));

    private static string JahreText(int jahre) => jahre == 1 ? "ein Jahr" : PruefText.Anzahl(jahre, "Jahr", "Jahre");
}

/// <summary>Belegdatum and Zahlungsdatum far apart: a payment half a year before or after its document is unusual for these books.</summary>
/// <remarks>
/// Threshold <see cref="MaxTage"/>: invoices are paid within weeks, credit notes for a quarter at most a few months later; an
/// annual bill paid in advance stays within it. A typo in the year is reported by <see cref="DatumJahrRegel"/> instead.
/// </remarks>
public sealed class DatumAbstandRegel() : Pruefregel("DatumAbstand", "Beleg und Zahlung weit auseinander")
{
    public const int MaxTage = 180;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => !buchung.IstStorno && buchung.Zahlungsdatum is not null))
        {
            var tage = Math.Abs(buchung.Zahlungsdatum!.Value.DayNumber - buchung.Belegdatum.DayNumber);
            if (tage <= MaxTage || DatumJahrRegel.Befund(buchung) is not null)
            {
                continue;
            }

            yield return Hinweis(
                PruefSchwere.Hinweis,
                $"{grundlagen.Bezeichnung(buchung)}: Belegdatum {PruefText.Datum(buchung.Belegdatum)} und Zahlungsdatum {PruefText.Datum(buchung.Zahlungsdatum.Value)} liegen {PruefText.Anzahl(tage, "Tag", "Tage")} auseinander. Stimmen beide Daten? Bei der Ist-Besteuerung zählt die Buchung im Zeitraum der Zahlung.",
                [grundlagen.Verweis(buchung)],
                    standZusatz: buchung.Termine);
        }
    }
}

/// <summary>
/// A Leistungsdatum that does not fit the Belegdatum: more than a year apart (unplausibel), or the service more than half a
/// year after its document (a bill in advance, possible, but worth a look because it decides the period under Sollbesteuerung).
/// </summary>
public sealed class LeistungsdatumRegel() : Pruefregel("LeistungsdatumUnplausibel", "Leistungsdatum unplausibel")
{
    public const int MaxAbstandTage = 366;

    public const int MaxNachBelegTage = 183;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => !buchung.IstStorno && buchung.Leistungsdatum is not null))
        {
            if (DatumJahrRegel.Befund(buchung) is not null)
            {
                continue;
            }

            var leistung = buchung.Leistungsdatum!.Value;
            var nachBeleg = leistung.DayNumber - buchung.Belegdatum.DayNumber;
            if (Math.Abs(nachBeleg) > MaxAbstandTage)
            {
                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"{grundlagen.Bezeichnung(buchung)}: Das Leistungsdatum {PruefText.Datum(leistung)} liegt mehr als ein Jahr {(nachBeleg > 0 ? "nach" : "vor")} dem Belegdatum. Bitte das Leistungsdatum laut Beleg prüfen; es entscheidet bei der Soll-Besteuerung über den Zeitraum.",
                    [grundlagen.Verweis(buchung)],
                    standZusatz: buchung.Termine);
            }
            else if (nachBeleg > MaxNachBelegTage)
            {
                yield return Hinweis(
                    PruefSchwere.Hinweis,
                    $"{grundlagen.Bezeichnung(buchung)}: Das Leistungsdatum {PruefText.Datum(leistung)} liegt {PruefText.Anzahl(nachBeleg, "Tag", "Tage")} nach dem Belegdatum. Bei einer Vorausrechnung ist das richtig; sonst bitte das Leistungsdatum prüfen.",
                    [grundlagen.Verweis(buchung)],
                    standZusatz: buchung.Termine);
            }
        }
    }
}

/// <summary>
/// A Vorgang that counts in another period than the one it stood in where it came from (T4b): a row of the quarter workbook of
/// the takeover whose date puts it into another quarter. If the old quarter was reported with it, it would count twice.
/// </summary>
public sealed class ZeitraumFalschRegel() : Pruefregel("ZeitraumFalsch", "Im falschen Zeitraum?")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.ErwarteterZeitraum is not null))
        {
            // A typo in the year is said once, by its own rule.
            var erwartet = buchung.ErwarteterZeitraum!;
            if (erwartet.Enthaelt(buchung.Stichtag) || DatumJahrRegel.Befund(buchung) is not null)
            {
                continue;
            }

            var zaehltIn = buchung.Zeitraum is { } kennung && Voranmeldungszeitraum.TryParse(kennung, out var zeitraum)
                ? zeitraum.Label
                : $"dem Zeitraum des {PruefText.Datum(buchung.Stichtag)}";
            yield return Hinweis(
                PruefSchwere.BitteAnsehen,
                buchung.StichtagVorlaeufig
                    ? $"{grundlagen.Bezeichnung(buchung)}: Sie stand in der Aufstellung für {erwartet.Bezeichnung}, ihr Belegdatum liegt aber außerhalb, und bezahlt ist sie noch nicht. Bitte Beleg- und Zahlungsdatum laut Beleg prüfen."
                    : $"{grundlagen.Bezeichnung(buchung)}: Sie stand in der Aufstellung für {erwartet.Bezeichnung}, zählt nach ihrem Datum ({PruefText.Datum(buchung.Stichtag)}) aber in {zaehltIn}. Wurde sie schon mit {erwartet.Bezeichnung} gemeldet, zählt sie sonst zweimal; bitte das Datum laut Beleg prüfen.",
                [grundlagen.Verweis(buchung)],
                standZusatz: $"{erwartet.Bezeichnung}|{buchung.Termine}");
        }
    }
}

/// <summary>
/// A Buchung that belongs to a reported period by its dates but is part of no report of it: it counts there and shows as a
/// difference to the report until a Berichtigung contains it. An Ausgabe whose Vorsteuer was caught up in a later period under
/// the earlier rules keeps counting there. Only a hint: the books handle both.
/// </summary>
public sealed class ZahlungNachgetragenRegel() : Pruefregel("ZahlungNachgetragen", "In gemeldetem Zeitraum nachgetragen")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Status == BuchungStatus.Geprueft))
        {
            if (buchung.NachgeholtIn is { } nachgeholtIn)
            {
                yield return Hinweis(
                    PruefSchwere.Hinweis,
                    $"{grundlagen.Bezeichnung(buchung)}: gehört nach ihrem Datum in den schon gemeldeten Zeitraum {buchung.NachgeholtAus}; ihre Vorsteuer ist nach der früheren Regel in {nachgeholtIn} nachgeholt und zählt weiter dort. Nur zur Information.",
                    [grundlagen.Verweis(buchung)],
                    standZusatz: buchung.Termine);
            }
            else if (buchung.GemeldetIn is { } gemeldet)
            {
                yield return Hinweis(
                    PruefSchwere.Hinweis,
                    $"{grundlagen.Bezeichnung(buchung)}: gehört nach ihrem Datum in den schon gemeldeten Zeitraum {gemeldet}, ist dort aber nicht mitgemeldet. Die Seite UVA zeigt sie als Unterschied zur Meldung; eine Berichtigung meldet ihn, sonst gleicht ihn die Jahreserklärung aus.",
                    [grundlagen.Verweis(buchung)],
                    standZusatz: buchung.Termine);
            }
        }
    }
}

/// <summary>
/// A payment within 15 days of the turn of the year for a Leistung of the other year, regelmäßig wiederkehrend: it counts in the
/// year of payment unless a person assigns it to the year it belongs to (§ 19 EStG). Taken from the Einnahmen-Ausgaben-Rechnung.
/// Whoever keeps it in the year of payment says so with „bewusst so“.
/// </summary>
public sealed class JahreswechselRegel() : Pruefregel(RegelCode, "Jahr am Jahreswechsel offen")
{
    public const string RegelCode = "Jahreswechsel";

    /// <summary>
    /// The key of the hint about one Buchung (<see cref="Pruefhinweis.Schluessel"/>): a decision „bewusst so“ stored under it
    /// keeps the Buchung in the year of payment, and the Buchung itself says so (<see cref="Regelwerk.Zaehlauskunft"/>).
    /// </summary>
    public static string SchluesselFuer(Guid buchungId) =>
        new Pruefhinweis(RegelCode, PruefSchwere.Hinweis, "-", [PruefVerweis.Of(PruefVerweisArt.Buchung, buchungId, "-")]).Schluessel;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var buchungen = grundlagen.AlleBuchungen.ToDictionary(buchung => buchung.Id);
        foreach (var fall in grundlagen.Jahreswechsel.Where(fall => !fall.Zugeordnet))
        {
            var verweis = buchungen.TryGetValue(fall.BuchungId, out var buchung)
                ? grundlagen.Verweis(buchung)
                : PruefVerweis.Of(PruefVerweisArt.Buchung, fall.BuchungId, $"Buchung vom {PruefText.Datum(fall.Zahlungsdatum)}", jahr: fall.Zahlungsdatum.Year);
            yield return Hinweis(
                PruefSchwere.Hinweis,
                $"{verweis.Bezeichnung}: bezahlt am {PruefText.Datum(fall.Zahlungsdatum)} für eine Leistung bis {PruefText.Datum(fall.Leistungsdatum)}, regelmäßig wiederkehrend. Sie zählt {fall.Zahlungsdatum.Year}, kann aber {fall.Zieljahr} zugeordnet werden. Bitte auf der Seite Einnahmen-Ausgaben-Rechnung entscheiden; bleibt sie in {fall.Zahlungsdatum.Year}, hier als bewusst so vermerken.",
                [verweis],
                standZusatz: Inv($"{fall.Zahlungsdatum}|{fall.Leistungsdatum}|{fall.Zugeordnet}"));
        }
    }
}
