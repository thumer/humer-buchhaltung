using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// The same document booked twice: two Buchungen of the same partner with the same Belegnummer (compared without case and
/// blanks around it), neither a Storno nor cancelled. Booking a document anew after a Storno is right and not reported. Both
/// confirmed: it counts twice (Fehler); one of them a Vorschlag of the Eingang: it is most likely to be rejected. „Bank“ and
/// the day (<see cref="Belegnummern.BankPlaceholder"/>) says „no number“ and is never the same document.
/// </summary>
public sealed class DubletteBelegnummerRegel() : Pruefregel("DubletteBelegnummer", "Belegnummer doppelt")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var alle = grundlagen.AlleBuchungen.Where(buchung => buchung.Zaehlt).ToList();
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt && !Belegnummern.IsBankPlaceholder(buchung.Belegnummer)))
        {
            var nummer = buchung.Belegnummer.Trim();
            foreach (var andere in alle.Where(andere => andere.Id != buchung.Id
                && andere.GeschaeftspartnerId == buchung.GeschaeftspartnerId
                && string.Equals(andere.Belegnummer.Trim(), nummer, StringComparison.OrdinalIgnoreCase)))
            {
                var vorschlag = buchung.IstVorschlag || andere.IstVorschlag;
                var (erste, zweite) = andere.Stichtag < buchung.Stichtag ? (andere, buchung) : (buchung, andere);
                yield return Hinweis(
                    vorschlag ? PruefSchwere.BitteAnsehen : PruefSchwere.Fehler,
                    vorschlag
                        ? $"Belegnummer {nummer} von {grundlagen.PartnerName(buchung.GeschaeftspartnerId)} zweimal: {grundlagen.Bezeichnung(erste)} und {grundlagen.Bezeichnung(zweite)}. Wahrscheinlich derselbe Beleg; den Vorschlag bitte im Eingang ablehnen."
                        : $"Belegnummer {nummer} von {grundlagen.PartnerName(buchung.GeschaeftspartnerId)} ist zweimal gebucht: {grundlagen.Bezeichnung(erste)} und {grundlagen.Bezeichnung(zweite)}. So zählt derselbe Beleg doppelt; bitte eine der beiden stornieren oder die Nummer berichtigen.",
                    [grundlagen.Verweis(erste), grundlagen.Verweis(zweite)],
                    standZusatz: vorschlag ? "Vorschlag" : "gebucht");
            }
        }
    }
}

/// <summary>
/// Maybe the same document twice under different numbers (an invoice and its reminder, a typo in the number): same partner and
/// Art, the same gross amount, Belegdaten at most <see cref="MaxTage"/> days apart. Regular bills of the same amount are a month
/// or a quarter apart and stay out, and so do two Buchungen of different technische Anlagen (one fee per meter).
/// </summary>
public sealed class DubletteBetragRegel() : Pruefregel("DubletteBetrag", "Gleicher Betrag, nahes Datum")
{
    public const int MaxTage = 7;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var alle = grundlagen.AlleBuchungen.Where(buchung => buchung.Zaehlt).ToList();
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt && buchung.Brutto != 0m))
        {
            foreach (var andere in alle.Where(andere => andere.Id != buchung.Id
                && andere.GeschaeftspartnerId == buchung.GeschaeftspartnerId
                && andere.Art == buchung.Art
                && andere.Brutto == buchung.Brutto
                && Math.Abs(andere.Belegdatum.DayNumber - buchung.Belegdatum.DayNumber) <= MaxTage
                && !string.Equals(andere.Belegnummer.Trim(), buchung.Belegnummer.Trim(), StringComparison.OrdinalIgnoreCase)

                // Two meters, two plants: the same fixed fee on the same day, once for each, is no duplicate.
                && (andere.TechnischeAnlageId is null || buchung.TechnischeAnlageId is null || andere.TechnischeAnlageId == buchung.TechnischeAnlageId)))
            {
                var (erste, zweite) = andere.Belegdatum < buchung.Belegdatum || (andere.Belegdatum == buchung.Belegdatum && andere.Id.CompareTo(buchung.Id) < 0) ? (andere, buchung) : (buchung, andere);
                var tage = Math.Abs(zweite.Belegdatum.DayNumber - erste.Belegdatum.DayNumber);
                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"{grundlagen.Bezeichnung(erste)} und {grundlagen.Bezeichnung(zweite)}: gleicher Partner, gleicher Betrag {PruefText.Euro(buchung.Brutto)}, {(tage == 0 ? "am selben Tag" : PruefText.Anzahl(tage, "Tag", "Tage") + " auseinander")}, verschiedene Belegnummern. Derselbe Beleg zweimal, etwa Rechnung und Mahnung? Sonst als bewusst so vermerken.",
                    [grundlagen.Verweis(erste), grundlagen.Verweis(zweite)],
                    standZusatz: Inv($"{erste.TechnischeAnlageId}|{zweite.TechnischeAnlageId}"));
            }
        }
    }
}

/// <summary>
/// The same document stored twice: a Beleg waits in the Belegprüfung, and the Belegerkennung read on it the partner and number
/// of a Buchung of the scope that is booked already (for example once as a photo and once as the PDF). The same file twice is
/// refused by the database already (one Beleg per content in a Mandant), so only another file of the same document remains.
/// </summary>
public sealed class BelegDoppeltRegel() : Pruefregel("BelegDoppelt", "Beleg schon gebucht?")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        var erkennungen = grundlagen.Erkennungen.ToDictionary(erkennung => erkennung.BelegId);
        foreach (var beleg in grundlagen.Belege.Where(beleg => beleg.WartetAufPruefung))
        {
            if (!erkennungen.TryGetValue(beleg.Id, out var erkennung) || erkennung.ErkannterPartnerId is not { } partner || string.IsNullOrWhiteSpace(erkennung.Belegnummer))
            {
                continue;
            }

            var nummer = erkennung.Belegnummer.Trim();
            foreach (var buchung in grundlagen.Buchungen.Where(buchung => buchung.Zaehlt
                && buchung.GeschaeftspartnerId == partner
                && string.Equals(buchung.Belegnummer.Trim(), nummer, StringComparison.OrdinalIgnoreCase)))
            {
                yield return Hinweis(
                    PruefSchwere.BitteAnsehen,
                    $"Der Beleg „{beleg.Bezeichnung}“ wartet in der Belegprüfung; die Erkennung hat darauf die Nummer {nummer} von {grundlagen.PartnerName(partner)} gelesen, und so ist schon {grundlagen.Bezeichnung(buchung)} gebucht. Wahrscheinlich derselbe Beleg ein zweites Mal: bitte der Buchung zuordnen oder verwerfen.",
                    [grundlagen.Verweis(beleg), grundlagen.Verweis(buchung)]);
            }
        }
    }
}
