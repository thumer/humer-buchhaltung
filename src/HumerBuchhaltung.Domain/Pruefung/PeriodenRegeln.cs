using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// A typo in the year of a date (T4a): two dates of a Buchung lie a year or more apart, yet day and month nearly match – most
/// likely one of them has the wrong year („2023“ for „2026“). Also a date far from the day the Buchung was entered.
/// </summary>
/// <remarks>
/// Thresholds: dates more than <see cref="MindestAbstandTage"/> days apart whose day and month, put into the same year, lie
/// within <see cref="TagUndMonatTage"/> days of each other. A date more than <see cref="VorErfassungTage"/> days before the day
/// the Buchung was confirmed, or more than <see cref="NachErfassungTage"/> days after it, is far from where a person books
/// (a late invoice of the previous year is still in); not for the takeover of earlier workbooks, which are booked late by nature.
/// </remarks>
public sealed class DatumJahrRegel() : Pruefregel("DatumJahr", "Datum mit falschem Jahr?")
{
    public const int MindestAbstandTage = 300;

    public const int TagUndMonatTage = 62;

    public const int VorErfassungTage = 400;

    public const int NachErfassungTage = 62;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => !buchung.IstStorno))
        {
            if (Befund(buchung) is { } satz)
            {
                yield return Hinweis(PruefSchwere.BitteAnsehen, $"{grundlagen.Bezeichnung(buchung)}: {satz}", [grundlagen.Verweis(buchung)]);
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
                if (Math.Abs(tag.DayNumber - andererTag.DayNumber) <= MindestAbstandTage || Math.Abs(ImJahr(tag, andererTag.Year).DayNumber - andererTag.DayNumber) > TagUndMonatTage)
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

        if (buchung.BestaetigtAm is { } bestaetigt && buchung.Herkunft != Herkunft.Uebernahme)
        {
            var erfasst = DateOnly.FromDateTime(bestaetigt.DateTime);
            var fruehestes = daten.MinBy(entry => entry.Tag);

            // A service may lie ahead (an annual bill in advance); a document or a payment does not.
            var spaetestes = daten.Where(entry => entry.Name != "Leistungsdatum").MaxBy(entry => entry.Tag);
            if (erfasst.DayNumber - fruehestes.Tag.DayNumber > VorErfassungTage)
            {
                return $"Das {fruehestes.Name} {PruefText.Datum(fruehestes.Tag)} liegt mehr als ein Jahr vor dem Tag, an dem die Buchung erfasst wurde ({PruefText.Datum(erfasst)}). Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen.";
            }

            if (spaetestes.Tag.DayNumber - erfasst.DayNumber > NachErfassungTage)
            {
                return $"Das {spaetestes.Name} {PruefText.Datum(spaetestes.Tag)} liegt weit nach dem Tag, an dem die Buchung erfasst wurde ({PruefText.Datum(erfasst)}). Ein Tippfehler im Jahr? Bitte das Datum laut Beleg prüfen.";
            }
        }

        return null;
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
                [grundlagen.Verweis(buchung)]);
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
                    [grundlagen.Verweis(buchung)]);
            }
            else if (nachBeleg > MaxNachBelegTage)
            {
                yield return Hinweis(
                    PruefSchwere.Hinweis,
                    $"{grundlagen.Bezeichnung(buchung)}: Das Leistungsdatum {PruefText.Datum(leistung)} liegt {PruefText.Anzahl(nachBeleg, "Tag", "Tage")} nach dem Belegdatum. Bei einer Vorausrechnung ist das richtig; sonst bitte das Leistungsdatum prüfen.",
                    [grundlagen.Verweis(buchung)]);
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
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.ErwarteterZeitraum is not null && !buchung.StichtagVorlaeufig))
        {
            var erwartet = buchung.ErwarteterZeitraum!;
            if (erwartet.Enthaelt(buchung.Stichtag))
            {
                continue;
            }

            var zaehltIn = buchung.Zeitraum is { } kennung && Voranmeldungszeitraum.TryParse(kennung, out var zeitraum)
                ? zeitraum.Label
                : $"dem Zeitraum des {PruefText.Datum(buchung.Stichtag)}";
            yield return Hinweis(
                PruefSchwere.BitteAnsehen,
                $"{grundlagen.Bezeichnung(buchung)}: Sie stand in der Aufstellung für {erwartet.Bezeichnung}, zählt nach ihrem Datum ({PruefText.Datum(buchung.Stichtag)}) aber in {zaehltIn}. Wurde sie schon mit {erwartet.Bezeichnung} gemeldet, zählt sie sonst zweimal; bitte das Datum laut Beleg prüfen.",
                [grundlagen.Verweis(buchung)],
                standZusatz: erwartet.Bezeichnung);
        }
    }
}

/// <summary>
/// A Buchung that belongs to a reported period by its dates but came later: an Einnahme or a credit is a Nachtrag that the report
/// lacks until a Berichtigung, the Vorsteuer of an Ausgabe is caught up in the open period. Only a hint: the books handle both.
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
                    $"{grundlagen.Bezeichnung(buchung)}: gehört nach ihrem Datum in den schon gemeldeten Zeitraum {buchung.NachgeholtAus}; ihre Vorsteuer wird in {nachgeholtIn} nachgeholt. Nur zur Information.",
                    [grundlagen.Verweis(buchung)]);
            }
            else if (buchung.GemeldetIn is { } gemeldet)
            {
                yield return Hinweis(
                    PruefSchwere.Hinweis,
                    $"{grundlagen.Bezeichnung(buchung)}: gehört nach ihrem Datum in den schon gemeldeten Zeitraum {gemeldet}, ist dort aber nicht mitgemeldet. Bis eine Berichtigung gemeldet ist, fehlt sie in der Meldung (Seite UVA).",
                    [grundlagen.Verweis(buchung)]);
            }
        }
    }
}

/// <summary>
/// A payment within 15 days of the turn of the year for a Leistung of the other year, regelmäßig wiederkehrend: it counts in the
/// year of payment unless a person assigns it to the year it belongs to (§ 19 EStG). Taken from the Einnahmen-Ausgaben-Rechnung.
/// Whoever keeps it in the year of payment says so with „bewusst so“.
/// </summary>
public sealed class JahreswechselRegel() : Pruefregel("Jahreswechsel", "Jahr am Jahreswechsel offen")
{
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
                [verweis]);
        }
    }
}
