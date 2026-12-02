using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// A confirmed Buchung without a Beleg, by the rule of the Buchungsliste (<c>BelegPflicht</c>): it has none and is no Storno.
/// Rows of the takeover of earlier workbooks are left out: their documents stay in the folders the workbooks were kept with. So
/// are bank fees booked from the bank statement (Herkunft Bank, no Umsatzsteuer): the statement is their Beleg.
/// Only a hint; whoever keeps the Beleg on paper says so with „bewusst so“.
/// </summary>
public sealed class BelegFehltRegel() : Pruefregel("BelegFehlt", "Beleg fehlt")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var buchung in grundlagen.Buchungen.Where(buchung => !buchung.IstVorschlag
            && BelegPflichtRegel.FehltBeleg(buchung.Belege, buchung.IstStorno)
            && buchung.Herkunft != Herkunft.Uebernahme
            && !Bankspesen(buchung)))
        {
            yield return Hinweis(
                PruefSchwere.Hinweis,
                $"Zu {grundlagen.Bezeichnung(buchung)} ist kein Beleg abgelegt. Bitte den Beleg hochladen oder in der Belegprüfung zuordnen; liegt er nur auf Papier vor, als bewusst so vermerken.",
                [grundlagen.Verweis(buchung)]);
        }
    }

    /// <summary>
    /// Bank fees, interest and Kapitalertragsteuer from the bank statement: booked from a line of the account (Herkunft Bank) and
    /// without any Umsatzsteuer. The statement is their Beleg; a Vorsteuer, which needs an invoice, is not claimed with them.
    /// </summary>
    private static bool Bankspesen(PruefBuchung buchung) =>
        buchung.Herkunft == Herkunft.Bank && buchung.Positionen.All(position => position.Umsatzsteuer == 0m);
}

/// <summary>
/// A Beleg that waits in the Belegprüfung for more than <see cref="MaxTage"/> days: it may belong to the period and be missing
/// from its figures. Only Belege received up to a month after the end of the scope, so that a later year does not list them.
/// </summary>
public sealed class BelegWartetRegel() : Pruefregel("BelegWartet", "Beleg wartet lange")
{
    public const int MaxTage = 14;

    public const int NachUmfangTage = 31;

    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var beleg in grundlagen.Belege.Where(beleg => beleg.WartetAufPruefung))
        {
            var eingegangen = DateOnly.FromDateTime(beleg.EingegangenAm.DateTime);
            var tage = grundlagen.Heute.DayNumber - eingegangen.DayNumber;
            if (tage <= MaxTage || eingegangen > grundlagen.Umfang.Bis.AddDays(NachUmfangTage))
            {
                continue;
            }

            yield return Hinweis(
                PruefSchwere.BitteAnsehen,
                $"Der Beleg „{beleg.Bezeichnung}“ wartet seit {PruefText.Datum(eingegangen)} ({PruefText.Anzahl(tage, "Tag", "Tagen")}) in der Belegprüfung. Bitte buchen, einer Buchung zuordnen oder verwerfen; sonst fehlt er womöglich in {grundlagen.Umfang.Bezeichnung}.",
                [grundlagen.Verweis(beleg)]);
        }
    }
}

/// <summary>
/// A regular Buchung that a Vorlage expects for a month or quarter that is over, and that is not there
/// (<c>VorlagenAbgleich.Fehlende</c>, with its grace period for late bills). The start page lists the same.
/// </summary>
public sealed class VorlageFehltRegel() : Pruefregel("VorlageFehlt", "Regelmäßige Buchung fehlt")
{
    protected override IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen)
    {
        foreach (var fehlt in grundlagen.FehlendeVorlagen)
        {
            yield return Hinweis(
                PruefSchwere.BitteAnsehen,
                $"Laut Vorlage „{fehlt.Bezeichnung}“ fehlt die Buchung für {fehlt.Zeitraum} (üblich {PruefText.Euro(fehlt.ErwartetBrutto)} brutto). Bitte buchen; entfällt sie diesmal, als bewusst so vermerken.",
                [PruefVerweis.Of(PruefVerweisArt.Vorlage, fehlt.VorlageId, fehlt.Bezeichnung)],
                Inv($"{fehlt.Von:yyyy-MM-dd}"));
        }
    }
}
