using System.Globalization;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>Why a Buchung counts nowhere yet in the UVA or in the Einnahmen-Ausgaben-Rechnung.</summary>
public enum ZaehltNicht
{
    /// <summary>Unpaid, and only the payment decides (Istbesteuerung; the Einnahmen-Ausgaben-Rechnung always).</summary>
    Unbezahlt,

    /// <summary>Every position has a Steuerschlüssel that feeds no Kennzahl: no UVA contains it.</summary>
    KeineKennzahl,

    /// <summary>The Mandant files no UVA for that day (Kleinunternehmer, no Unternehmer, no Steuerprofil).</summary>
    KeineUva,

    /// <summary>The Mandant determines no profit in the year (an Arbeitnehmerveranlagung): there is no Einnahmen-Ausgaben-Rechnung.</summary>
    KeineGewinnermittlung,
}

/// <summary>Whether a person has decided about a payment around the turn of the year (§ 19 EStG).</summary>
public enum JahreswechselEntscheidung
{
    /// <summary>Nobody has decided: it counts in the year of payment, and may be assigned to the other year.</summary>
    Offen,

    /// <summary>A person assigned it to the year it belongs to (<c>Buchung.EaJahr</c>).</summary>
    Zugeordnet,

    /// <summary>A person keeps it in the year of payment: the Prüfhinweis „Jahreswechsel“ is decided „bewusst so“.</summary>
    ImZahlungsjahr,
}

/// <summary>
/// A payment within 15 days of a turn of the year for a Leistung of the other year, regelmäßig wiederkehrend: it counts in
/// <see cref="Zahlungsjahr"/> of the Einnahmen-Ausgaben-Rechnung unless a person assigns it to <see cref="Zieljahr"/>. The UVA
/// is not concerned. <see cref="Satz"/> says it in plain words.
/// </summary>
public sealed record ZaehltJahreswechsel(int Zahlungsjahr, int Zieljahr, JahreswechselEntscheidung Entscheidung, string Satz);

/// <summary>What <see cref="Zaehlauskunft.Bestimmen"/> needs to know about a Buchung and its Mandant.</summary>
/// <param name="Versteuerungsart">The Versteuerungsart that decides the Buchung's period (the one of its Leistungsdatum).</param>
/// <param name="Daten">The dates of the Buchung.</param>
/// <param name="ZeitraumOf">The Voranmeldungszeitraum of the Mandant a day falls into; null for a day without UVA.</param>
/// <param name="GewinnermittlungImJahr">Whether the Mandant determines a profit in a year.</param>
public sealed record ZaehlGrundlagen(
    Versteuerungsart Versteuerungsart,
    Vorgangsdaten Daten,
    Func<DateOnly, Voranmeldungszeitraum?> ZeitraumOf,
    Func<int, bool> GewinnermittlungImJahr)
{
    /// <summary>Every position feeds no Kennzahl (the Eigenverbrauch without Umsatzsteuer, an Ausgabe without Vorsteuer).</summary>
    public bool OhneKennzahl { get; init; }

    /// <summary>An Ausgabe whose Vorsteuer was caught up under the earlier rules: the first day of the period it counts in.</summary>
    public DateOnly? NachgeholtAb { get; init; }

    /// <summary>The neighbouring year a person assigned the Buchung to in the Einnahmen-Ausgaben-Rechnung.</summary>
    public int? ZugeordnetesJahr { get; init; }

    /// <summary>A Storno: it counts with its own dates in the year of its own payment.</summary>
    public bool Storno { get; init; }

    /// <summary>Every Kategorie of the Buchung is regelmäßig wiederkehrend.</summary>
    public bool AlleWiederkehrend { get; init; }

    /// <summary>A person keeps it in the year of payment (the Prüfhinweis „Jahreswechsel“ decided „bewusst so“).</summary>
    public bool BewusstImZahlungsjahr { get; init; }

    /// <summary>
    /// Whether a person may still decide about a year: not closed, with a rule set. A possible assignment that nobody can make
    /// any more is not offered.
    /// </summary>
    public Func<int, bool> JahrEntscheidbar { get; init; } = _ => true;
}

/// <summary>
/// Where a Buchung counts – in which Voranmeldungszeitraum of the UVA and in which year of the Einnahmen-Ausgaben-Rechnung –,
/// which day decided it, and one German sentence that says so (<see cref="Satz"/>). Built from the rules that decide it
/// (<see cref="Periodenzuordnung.UmsatzsteuerTag"/>, <see cref="Periodenzuordnung.EinnahmenAusgabenJahr"/>,
/// <see cref="Periodenzuordnung.JahreswechselZiel"/>) and never deciding anything of its own: an information, so that nobody
/// expects the Belegdatum to move a period that the payment decides.
/// </summary>
/// <param name="UvaZeitraum">The period it counts in („2027-Q1“), null when it counts in none (see <paramref name="UvaNicht"/>).</param>
/// <param name="UvaBezeichnung">That period as people say it („1. Quartal 2027“).</param>
/// <param name="UvaNicht">Why it counts in no UVA period; null when it does.</param>
/// <param name="UvaNach">Which day decided the UVA period; null when it counts in none.</param>
/// <param name="UvaTag">That day.</param>
/// <param name="EaJahr">The year of the Einnahmen-Ausgaben-Rechnung it counts in; null when none (see <paramref name="EaNicht"/>).</param>
/// <param name="EaNicht">Why it counts in no Einnahmen-Ausgaben-Rechnung; null when it does.</param>
/// <param name="EaNach">Which day decided the year: <see cref="Massgeblich.Zahlungsdatum"/>, or <see cref="Massgeblich.Zuordnung"/>.</param>
/// <param name="EaJahrZugeordnet">The year comes from a person's assignment around the turn of the year.</param>
/// <param name="BelegdatumWoanders">
/// The Belegdatum lies in another period (another year, without UVA) than the one the Buchung counts in: the sentence names
/// both days.
/// </param>
/// <param name="Jahreswechsel">The 15-day rule applies; null when it does not.</param>
/// <param name="Satz">The one sentence for the screens; null when the Buchung counts in neither (a Privatperson).</param>
public sealed record Zaehlauskunft(
    string? UvaZeitraum,
    string? UvaBezeichnung,
    ZaehltNicht? UvaNicht,
    Massgeblich? UvaNach,
    DateOnly? UvaTag,
    int? EaJahr,
    ZaehltNicht? EaNicht,
    Massgeblich? EaNach,
    bool EaJahrZugeordnet,
    bool BelegdatumWoanders,
    ZaehltJahreswechsel? Jahreswechsel,
    string? Satz)
{
    /// <summary>Where the Buchung with these facts counts, and the sentence that says it.</summary>
    public static Zaehlauskunft Bestimmen(ZaehlGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        var daten = grundlagen.Daten;

        // The UVA: the day of the rule, the period that day falls into (the period the Vorsteuer was caught up in, if so).
        var stichtag = Periodenzuordnung.UmsatzsteuerTag(grundlagen.Versteuerungsart, daten);
        var periodenTag = stichtag is null ? daten.Belegdatum : grundlagen.NachgeholtAb ?? stichtag.Tag;
        var zeitraumDesTages = grundlagen.ZeitraumOf(periodenTag);
        ZaehltNicht? uvaNicht = zeitraumDesTages is null ? ZaehltNicht.KeineUva
            : grundlagen.OhneKennzahl ? ZaehltNicht.KeineKennzahl
            : stichtag is null ? ZaehltNicht.Unbezahlt
            : null;
        var zeitraum = uvaNicht is null ? zeitraumDesTages : null;

        // The Einnahmen-Ausgaben-Rechnung: the year of payment, or the year a person assigned it to.
        var eaJahr = Periodenzuordnung.EinnahmenAusgabenJahr(daten.Zahlungsdatum, grundlagen.Storno ? null : grundlagen.ZugeordnetesJahr, daten.Leistungsdatum);
        ZaehltNicht? eaNicht = !grundlagen.GewinnermittlungImJahr(eaJahr ?? daten.Belegdatum.Year) ? ZaehltNicht.KeineGewinnermittlung
            : eaJahr is null ? ZaehltNicht.Unbezahlt
            : null;
        if (eaNicht is not null)
        {
            eaJahr = null;
        }

        var zugeordnet = eaJahr is { } jahr && jahr != daten.Zahlungsdatum!.Value.Year;
        Massgeblich? eaNach = eaJahr is null ? null : zugeordnet ? Massgeblich.Zuordnung : Massgeblich.Zahlungsdatum;

        var belegdatumWoanders = zeitraum is not null
            ? !Equals(grundlagen.ZeitraumOf(daten.Belegdatum), zeitraum)
            : eaJahr is { } year && daten.Belegdatum.Year != year;

        var auskunft = new Zaehlauskunft(
            zeitraum?.Kennung,
            zeitraum?.Label,
            uvaNicht,
            zeitraum is null ? null : stichtag!.Nach,
            zeitraum is null ? null : stichtag!.Tag,
            eaJahr,
            eaNicht,
            eaNach,
            zugeordnet,
            belegdatumWoanders,
            null,
            null);
        return auskunft with
        {
            Jahreswechsel = eaNicht == ZaehltNicht.KeineGewinnermittlung ? null : JahreswechselVon(grundlagen, zugeordnet, auskunft),
            Satz = ZaehlTexte.Satz(auskunft, daten, grundlagen.NachgeholtAb is not null),
        };
    }

    private static ZaehltJahreswechsel? JahreswechselVon(ZaehlGrundlagen grundlagen, bool zugeordnet, Zaehlauskunft auskunft)
    {
        var daten = grundlagen.Daten;
        if (Periodenzuordnung.JahreswechselZiel(daten.Zahlungsdatum, daten.Leistungsdatum, grundlagen.Storno, grundlagen.AlleWiederkehrend, grundlagen.ZugeordnetesJahr) is not { } ziel)
        {
            return null;
        }

        var zahlungsjahr = daten.Zahlungsdatum!.Value.Year;
        var entscheidung = zugeordnet ? JahreswechselEntscheidung.Zugeordnet
            : grundlagen.BewusstImZahlungsjahr ? JahreswechselEntscheidung.ImZahlungsjahr
            : JahreswechselEntscheidung.Offen;

        // Nobody can assign it any more (a closed year, no rule set, the other year without Gewinnermittlung): nothing to offer.
        if (entscheidung == JahreswechselEntscheidung.Offen
            && !(grundlagen.JahrEntscheidbar(zahlungsjahr) && grundlagen.JahrEntscheidbar(ziel) && grundlagen.GewinnermittlungImJahr(ziel)))
        {
            return null;
        }

        return new ZaehltJahreswechsel(zahlungsjahr, ziel, entscheidung, ZaehlTexte.Jahreswechsel(zahlungsjahr, ziel, entscheidung, auskunft));
    }
}

/// <summary>The sentences of <see cref="Zaehlauskunft"/>: short, in the words of the application („unbezahlt“, never „offen“).</summary>
internal static class ZaehlTexte
{
    public static string? Satz(Zaehlauskunft auskunft, Vorgangsdaten daten, bool nachgeholt)
    {
        var uvaBetroffen = auskunft.UvaNicht is null or ZaehltNicht.Unbezahlt;
        var eaBetroffen = auskunft.EaNicht is null or ZaehltNicht.Unbezahlt;
        if (!uvaBetroffen && !eaBetroffen)
        {
            // Neither the UVA nor an Einnahmen-Ausgaben-Rechnung reads it (a Privatperson): nothing to say.
            return null;
        }

        var uvaZaehlt = auskunft.UvaBezeichnung is not null;
        var eaZaehlt = auskunft.EaJahr is not null;
        if (!uvaZaehlt && !eaZaehlt)
        {
            return (uvaBetroffen, eaBetroffen) switch
            {
                (true, true) => "Noch unbezahlt: zählt erst mit der Zahlung, in dem Zeitraum, in dem sie bezahlt wird.",
                (false, true) => "Noch unbezahlt: zählt in der Einnahmen-Ausgaben-Rechnung erst im Jahr, in dem sie bezahlt wird.",
                _ => "Noch unbezahlt: zählt in der UVA erst in dem Zeitraum, in dem sie bezahlt wird.",
            };
        }

        var uvaTeil = uvaZaehlt ? $"UVA {auskunft.UvaBezeichnung}{(nachgeholt ? " (Vorsteuer nach der früheren Regel nachgeholt)" : string.Empty)}" : null;
        var eaTeil = eaZaehlt ? F($"Einnahmen-Ausgaben-Rechnung {auskunft.EaJahr}") : null;
        var zusaetze = new List<string>();
        if (auskunft.EaNicht == ZaehltNicht.Unbezahlt)
        {
            zusaetze.Add("in der Einnahmen-Ausgaben-Rechnung zählt sie erst mit der Zahlung");
        }

        if (auskunft.UvaNicht == ZaehltNicht.KeineKennzahl)
        {
            zusaetze.Add("in der UVA zählt sie nicht, weil sie keine Kennzahl berührt");
        }

        var zusatz = zusaetze.Count == 0 ? string.Empty : "; " + string.Join("; ", zusaetze);
        var zahlung = daten.Zahlungsdatum;
        var zuordnung = auskunft.EaNach == Massgeblich.Zuordnung;

        if (uvaZaehlt && eaZaehlt && (auskunft.UvaNach != Massgeblich.Zahlungsdatum || zuordnung))
        {
            // Two different days decide: the service (or the document) for the UVA, the payment or the assignment for the year.
            var eaGrund = zuordnung ? "durch die Zuordnung zum Jahreswechsel" : $"nach dem Zahlungstag {Datum(zahlung!.Value)}";
            return $"{uvaTeil} nach dem {Name(auskunft.UvaNach!.Value)} {Datum(auskunft.UvaTag!.Value)}, {eaTeil} {eaGrund}{zusatz}.";
        }

        var teile = string.Join(", ", new[] { uvaTeil, eaTeil }.OfType<string>());
        if (!uvaZaehlt && zuordnung)
        {
            return $"{teile} durch die Zuordnung zum Jahreswechsel (bezahlt am {Datum(zahlung!.Value)}){zusatz}.";
        }

        var nach = uvaZaehlt ? auskunft.UvaNach!.Value : Massgeblich.Zahlungsdatum;
        var tag = uvaZaehlt ? auskunft.UvaTag!.Value : zahlung!.Value;
        if (nach == Massgeblich.Zahlungsdatum && auskunft.BelegdatumWoanders)
        {
            return $"Belegdatum {Datum(daten.Belegdatum)}, bezahlt {Datum(tag)}: Maßgeblich ist der Zahlungstag – {teile}{zusatz}.";
        }

        return $"Zählt nach dem {Name(nach)} {Datum(tag)}: {teile}{zusatz}.";
    }

    public static string Jahreswechsel(int zahlungsjahr, int zieljahr, JahreswechselEntscheidung entscheidung, Zaehlauskunft auskunft)
    {
        var wann = zieljahr < zahlungsjahr ? "kurz nach" : "kurz vor";
        var uva = auskunft.UvaBezeichnung is null ? string.Empty
            : auskunft.UvaNach == Massgeblich.Zahlungsdatum ? " Für die UVA bleibt der Zahlungstag maßgeblich."
            : " Für die UVA ändert das nichts.";
        return entscheidung switch
        {
            JahreswechselEntscheidung.Zugeordnet =>
                F($"Bewusst der Einnahmen-Ausgaben-Rechnung {zieljahr} zugeordnet: regelmäßig wiederkehrend und {wann} dem Jahreswechsel bezahlt. Ohne die Zuordnung zählt sie {zahlungsjahr}.{uva}"),
            JahreswechselEntscheidung.ImZahlungsjahr =>
                F($"Regelmäßig wiederkehrende Zahlung {wann} dem Jahreswechsel: Sie könnte in der Einnahmen-Ausgaben-Rechnung {zieljahr} zählen, bleibt laut Prüfung aber bewusst in {zahlungsjahr}.{uva}"),
            _ =>
                F($"Regelmäßig wiederkehrende Zahlung {wann} dem Jahreswechsel: Sie kann in der Einnahmen-Ausgaben-Rechnung {zieljahr} zählen; ohne Entscheidung zählt sie {zahlungsjahr}.{uva}"),
        };
    }

    private static string Name(Massgeblich nach) => nach switch
    {
        Massgeblich.Zahlungsdatum => "Zahlungstag",
        Massgeblich.Belegdatum => "Belegdatum",
        Massgeblich.Leistungsdatum => "Leistungsdatum",
        Massgeblich.Frist => "gesetzlichen Stichtag",
        _ => "zugeordneten Jahr",
    };

    private static string Datum(DateOnly tag) => tag.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
