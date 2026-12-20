using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Auswertung;

/// <summary>
/// From Buchungen, Kategorien, the asset register and the Beteiligungen to the
/// Einnahmen-Ausgaben-Rechnung of one year. The rules, with the points a tax adviser should confirm
/// marked „Steuerberater“:
/// <list type="bullet">
/// <item><b>Which year</b>: the year of payment (Zufluss-Abfluss-Prinzip, § 19 EStG) through
/// <see cref="Periodenzuordnung.EinnahmenAusgabenJahr"/>, as the family has always counted. The 15-day rule is never
/// applied by itself: a Buchung of regelmäßig wiederkehrende Kategorien paid within 15 days of the turn of the year is
/// listed (<see cref="EinnahmenAusgabenRechnung.Jahreswechsel"/>), and counts in the other year only once a person assigned
/// it there. Unpaid Positionen count nowhere and are listed as not paid; a Storno counts with its negative amounts in the
/// year of its own payment; a Vorschlag never counts.</item>
/// <item><b>What amount</b>: the net amount (net method: the Umsatzsteuer is neither income nor
/// expense), less the private share of an Ausgabe, rounded per Position to the cent
/// (<see cref="Privatanteil.BusinessShare"/>). Every sum is a sum of these rounded amounts. An Ausgabe whose Vorsteuer the
/// Mandant cannot deduct – the Steuerprofil on the day of payment is that of a Kleinunternehmer – counts gross: the
/// Umsatzsteuer is then part of the expense (§ 6 Z 11 EStG, EStR 2000 Rz 737 and 748–749). A Kleinunternehmer has no
/// Umsatzsteuer on its income, so its Einnahmen are the same either way.</item>
/// <item><b>Which line</b>: the line the Kategorie names for the year. A Position without a line that
/// fits counts nowhere and stands under „nicht zugeordnet“; the statement is then incomplete rather
/// than silently wrong.</item>
/// <item><b>Purchases of Wirtschaftsgüter</b>: a Position of a Buchung that a Wirtschaftsgut names as
/// its purchase, whose Kategorie feeds no line, is the purchase itself: no expense, it counts through
/// the depreciation. Booked to an expense line instead, it counts as booked and carries a hint,
/// because the cost would count twice. An expense above the limit for geringwertige Wirtschaftsgüter in
/// the lines of material and maintenance carries a hint too. Steuerberater: confirm that the cost of
/// a Wirtschaftsgut is never an expense of the year of purchase here (no GWG chosen).</item>
/// <item><b>Depreciation</b>: the line <see cref="EinnahmenAusgabenRechnung.AbschreibungZeile"/> takes
/// the depreciation of every Wirtschaftsgut from the register of the year and, in the year one leaves
/// the business, its remaining book value (§ 4 Abs. 3 EStG; Steuerberater: confirm the Kennzahl of the
/// remaining book value in the E 1a/E 6a).</item>
/// <item><b>Result and shares</b>: Einnahmen minus Ausgaben minus Abschreibung, divided by
/// <see cref="Gewinnverteilung"/>. Then the Grundfreibetrag of the year (<see cref="GrundfreibetragRegel"/>) is deducted
/// from a profit, for the business as a whole, and divided by the same shares.</item>
/// </list>
/// </summary>
internal static class EinnahmenAusgabenRechner
{
    public static EinnahmenAusgabenRechnung Berechnen(Jahresregelwerk regelwerk, EinnahmenAusgabenGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(regelwerk);
        ArgumentNullException.ThrowIfNull(grundlagen);
        var jahr = regelwerk.Jahr;
        var gliederung = regelwerk.Gliederung;
        var kategorien = grundlagen.Kategorien.ToDictionary(kategorie => kategorie.Id);
        var anschaffungen = grundlagen.Anschaffungen.ToLookup(anschaffung => anschaffung.BuchungId);
        var zeilen = gliederung.Zeilen.ToDictionary(zeile => zeile.Code, _ => new List<EinnahmenAusgabenPosten>(), StringComparer.Ordinal);

        AddAbschreibungen(gliederung, grundlagen.Abschreibungen, zeilen);

        var nichtZugeordnet = new List<NichtZugeordneterPosten>();
        var nichtAngesetzt = new List<EinnahmenAusgabenPosten>();
        var anlagenzugaenge = new List<(EinnahmenAusgabenPosten Posten, EinnahmenAusgabenPosition Position)>();
        var nichtBezahlt = new List<EinnahmenAusgabenPosten>();
        var vorschlaege = new List<EinnahmenAusgabenPosten>();
        var storniertVorZahlung = StorniertVorZahlung(grundlagen.Positionen);
        var jahresende = new DateOnly(jahr, 12, 31);

        foreach (var position in grundlagen.Positionen)
        {
            ArgumentNullException.ThrowIfNull(position, nameof(grundlagen));
            if (!kategorien.TryGetValue(position.KategorieId, out var kategorie))
            {
                throw new ArgumentException($"Position {position.BuchungId}/{position.Nr} names Kategorie {position.KategorieId}, which is not among the Kategorien given.", nameof(grundlagen));
            }

            var betrag = Betrag(position);
            var zaehltIn = Periodenzuordnung.EinnahmenAusgabenJahr(position.Zahlungsdatum, position.StornoVonId is null ? position.EaJahr : null, position.Leistungsdatum);
            var hinweise = new List<PostenHinweis>();
            if (zaehltIn is { } year && year != position.Zahlungsdatum!.Value.Year)
            {
                hinweise.Add(PostenHinweis.FuenfzehnTageRegel);
            }

            if (position.ZaehltBrutto)
            {
                hinweise.Add(PostenHinweis.OhneVorsteuerabzug);
            }

            EinnahmenAusgabenPosten Posten(Guid? wirtschaftsgutId = null) => new(
                PostenQuelle.Buchung,
                position.Seite,
                position.BuchungId,
                position.Nr,
                wirtschaftsgutId,
                position.KategorieId,
                position.TechnischeAnlageId,
                position.Zahlungsdatum,
                position.Netto,
                position.PrivatanteilProzent,
                betrag,
                position.StornoVonId is not null,
                [.. hinweise]);

            if (position.Status == BuchungStatus.Vorschlag)
            {
                if (zaehltIn == jahr || (zaehltIn is null && position.Belegdatum.Year == jahr))
                {
                    vorschlaege.Add(Posten());
                }

                continue;
            }

            if (zaehltIn != jahr)
            {
                // Dated up to the end of the year, but paid only later or not at all yet. A Buchung
                // cancelled before anything was paid is not open: nobody is going to pay it.
                var offenAmJahresende = zaehltIn is null || zaehltIn > jahr;
                if (offenAmJahresende && position.Belegdatum <= jahresende && !storniertVorZahlung.Contains(position.BuchungId))
                {
                    nichtBezahlt.Add(Posten());
                }

                continue;
            }

            // A Storno cancels the purchase its original was.
            var gekauft = anschaffungen[position.BuchungId].Concat(position.StornoVonId is { } original ? anschaffungen[original] : []).ToList();
            var (zeile, grund) = Zuordnen(kategorie, position.Seite, gliederung, jahr);
            if (zeile is null)
            {
                if (gekauft.Count > 0 && grund == NichtZugeordnetGrund.KeineZeile && position.Seite == KategorieKind.Ausgabe)
                {
                    anlagenzugaenge.Add((Posten(gekauft[0].WirtschaftsgutId), position));
                }
                else if (grund == NichtZugeordnetGrund.NichtAnsetzbar)
                {
                    // Deliberately not entered: settled, not missing; listed for information only.
                    nichtAngesetzt.Add(Posten());
                }
                else
                {
                    nichtZugeordnet.Add(new NichtZugeordneterPosten(Posten(), grund!.Value));
                }

                continue;
            }

            if (gekauft.Count > 0 && zeile.Kind == KategorieKind.Ausgabe)
            {
                hinweise.Add(PostenHinweis.AnschaffungAlsAusgabe);
            }
            else if (regelwerk.GeringwertigeWirtschaftsgueter.WirktWieAnlagenkauf(zeile.Code, betrag))
            {
                hinweise.Add(PostenHinweis.UeberGwgGrenze);
            }

            zeilen[zeile.Code].Add(Posten(gekauft.Count > 0 ? gekauft[0].WirtschaftsgutId : null));
        }

        var ergebnisZeilen = gliederung.Zeilen.Select(zeile => Zeile(zeile, zeilen[zeile.Code])).ToList();
        var summeEinnahmen = ergebnisZeilen.Where(zeile => zeile.Zeile.Kind == KategorieKind.Einnahme).Sum(zeile => zeile.Summe);
        var summeAusgaben = ergebnisZeilen.Where(zeile => zeile.Zeile.Kind == KategorieKind.Ausgabe && !IsAbschreibung(zeile.Zeile)).Sum(zeile => zeile.Summe);
        var summeAbschreibung = ergebnisZeilen.Where(zeile => IsAbschreibung(zeile.Zeile)).Sum(zeile => zeile.Summe);
        var ergebnis = summeEinnahmen - summeAusgaben - summeAbschreibung;
        var grundfreibetrag = regelwerk.Grundfreibetrag;

        return new EinnahmenAusgabenRechnung(
            jahr,
            ergebnisZeilen,
            summeEinnahmen,
            summeAusgaben,
            summeAbschreibung,
            ergebnis,
            NachAnlage(ergebnisZeilen),
            nichtZugeordnet,
            MitAbweichung(anlagenzugaenge, grundlagen.Anschaffungen),
            nichtBezahlt,
            vorschlaege,
            Gewinnverteilung.Berechnen(jahr, ergebnis, grundlagen.Beteiligungen, grundfreibetrag),
            new GrundfreibetragAbzug(grundfreibetrag, grundfreibetrag.Bemessungsgrundlage(ergebnis), grundfreibetrag.Betrag(ergebnis)),
            Jahreswechsel(jahr, grundlagen.Positionen, kategorien),
            nichtAngesetzt);
    }

    /// <summary>
    /// The confirmed Buchungen paid within 15 days of a turn of the year of <paramref name="jahr"/> whose Leistung belongs to
    /// the other year and whose every Kategorie is regelmäßig wiederkehrend: paid in the year and possibly belonging to a
    /// neighbouring one, or paid in a neighbouring year and possibly belonging to this one. Each may be assigned consciously;
    /// none is moved by itself. A Buchung assigned already stays listed also when its Kategorie is no longer marked, so that
    /// the assignment can be taken back. A Storno counts in the year of its own payment and is no candidate. The rule is
    /// <see cref="Periodenzuordnung.JahreswechselZiel"/>, the same the Buchung itself says (<see cref="Zaehlauskunft"/>).
    /// </summary>
    private static List<JahreswechselPosten> Jahreswechsel(int jahr, IReadOnlyList<EinnahmenAusgabenPosition> positionen, Dictionary<Guid, EinnahmenAusgabenKategorie> kategorien) =>
        [
            .. positionen
                .Where(position => position.Status != BuchungStatus.Vorschlag && position.StornoVonId is null)
                .GroupBy(position => position.BuchungId)
                .Select(buchung => (Positionen: buchung.ToList(), Erste: buchung.First()))
                .Select(entry => (entry.Positionen, entry.Erste, Ziel: Periodenzuordnung.JahreswechselZiel(
                    entry.Erste.Zahlungsdatum,
                    entry.Erste.Leistungsdatum,
                    storno: false,
                    entry.Positionen.All(position => kategorien[position.KategorieId].RegelmaessigWiederkehrend),
                    entry.Erste.EaJahr)))
                .Where(entry => entry.Ziel is { } ziel && (ziel == jahr || entry.Erste.Zahlungsdatum!.Value.Year == jahr))
                .OrderBy(entry => entry.Erste.Zahlungsdatum)
                .Select(entry => new JahreswechselPosten(
                    entry.Erste.BuchungId,
                    entry.Erste.Seite,
                    entry.Erste.Zahlungsdatum!.Value,
                    entry.Erste.Leistungsdatum!.Value,
                    entry.Ziel!.Value,
                    entry.Erste.EaJahr == entry.Ziel,
                    entry.Positionen.Sum(Betrag))),
        ];

    /// <summary>
    /// The net amount less the private share, to the cent. A private share exists only on an Ausgabe. An Ausgabe whose
    /// Vorsteuer cannot be deducted (<see cref="EinnahmenAusgabenPosition.ZaehltBrutto"/>, a Kleinunternehmer) counts gross:
    /// its Umsatzsteuer is part of the expense (§ 6 Z 11 EStG).
    /// </summary>
    private static decimal Betrag(EinnahmenAusgabenPosition position)
    {
        var privatanteil = position.PrivatanteilProzent ?? 0m;
        Privatanteil.Validate(privatanteil);
        if (position.Art == BuchungArt.Einnahme && privatanteil != 0m)
        {
            throw new ArgumentException($"Position {position.BuchungId}/{position.Nr}: a Privatanteil applies to an Ausgabe only.", nameof(position));
        }

        var grundbetrag = position.ZaehltBrutto ? position.Netto + position.Umsatzsteuer : position.Netto;
        return Privatanteil.BusinessShare(grundbetrag, privatanteil);
    }

    private static (Auswertungszeile? Zeile, NichtZugeordnetGrund? Grund) Zuordnen(EinnahmenAusgabenKategorie kategorie, KategorieKind seite, EinnahmenAusgabenGliederung gliederung, int jahr)
    {
        if (kategorie.NichtAnsetzbar)
        {
            return (null, NichtZugeordnetGrund.NichtAnsetzbar);
        }

        if (kategorie.ZeileFor(jahr) is not { } code)
        {
            return (null, NichtZugeordnetGrund.KeineZeile);
        }

        if (!gliederung.TryGet(code, out var zeile))
        {
            return (null, NichtZugeordnetGrund.ZeileNichtImRegelwerk);
        }

        return zeile.Kind == seite ? (zeile, null) : (null, NichtZugeordnetGrund.ZeilePasstNichtZurArt);
    }

    /// <summary>The depreciation of the register goes first into its line, a Wirtschaftsgut after another.</summary>
    private static void AddAbschreibungen(EinnahmenAusgabenGliederung gliederung, IReadOnlyList<AbschreibungImJahr> abschreibungen, Dictionary<string, List<EinnahmenAusgabenPosten>> zeilen)
    {
        var posten = new List<EinnahmenAusgabenPosten>();
        foreach (var abschreibung in abschreibungen)
        {
            ArgumentNullException.ThrowIfNull(abschreibung, nameof(abschreibungen));
            if (abschreibung.Abschreibung != 0m)
            {
                posten.Add(Wirtschaftsgut(abschreibung, PostenQuelle.Abschreibung, abschreibung.Abschreibung, []));
            }

            if (abschreibung.ScheidetAus)
            {
                var ohneErloesBuchung = abschreibung.AbgangErloes is > 0m && abschreibung.AbgangBuchungId is null;
                posten.Add(Wirtschaftsgut(abschreibung, PostenQuelle.Restbuchwert, abschreibung.Restbuchwert, ohneErloesBuchung ? [PostenHinweis.ErloesNichtGebucht] : []));
            }
        }

        if (posten.Count == 0)
        {
            return;
        }

        if (!gliederung.TryGet(EinnahmenAusgabenRechnung.AbschreibungZeile, out _))
        {
            throw new InvalidOperationException($"The rule set has no line {EinnahmenAusgabenRechnung.AbschreibungZeile} for the depreciation of the asset register.");
        }

        zeilen[EinnahmenAusgabenRechnung.AbschreibungZeile].AddRange(posten);
    }

    private static EinnahmenAusgabenPosten Wirtschaftsgut(AbschreibungImJahr abschreibung, PostenQuelle quelle, decimal betrag, IReadOnlyList<PostenHinweis> hinweise) =>
        new(quelle, KategorieKind.Ausgabe, null, null, abschreibung.WirtschaftsgutId, null, abschreibung.TechnischeAnlageId, null, betrag, null, betrag, false, hinweise);

    /// <summary>Buchungen cancelled by an unpaid Storno while unpaid themselves, and those Stornos: nothing about them is open.</summary>
    private static HashSet<Guid> StorniertVorZahlung(IReadOnlyList<EinnahmenAusgabenPosition> positionen)
    {
        var bestaetigt = positionen.Where(position => position.Status != BuchungStatus.Vorschlag).ToList();
        var unbezahlt = bestaetigt.Where(position => position.Zahlungsdatum is null).Select(position => position.BuchungId).ToHashSet();
        var paare = bestaetigt
            .Where(position => position.Zahlungsdatum is null && position.StornoVonId is { } original && unbezahlt.Contains(original))
            .SelectMany(position => new[] { position.BuchungId, position.StornoVonId!.Value });
        return [.. paare];
    }

    private static bool IsAbschreibung(Auswertungszeile zeile) => zeile.Code == EinnahmenAusgabenRechnung.AbschreibungZeile;

    private static EinnahmenAusgabenZeile Zeile(Auswertungszeile zeile, List<EinnahmenAusgabenPosten> posten) =>
        new(zeile, posten.Sum(entry => entry.Betrag), posten, NachAnlage(posten));

    /// <summary>The sum per technische Anlage in the order they first appear, those without one last; empty when none names one.</summary>
    private static List<AnlageBetrag> NachAnlage(IReadOnlyList<EinnahmenAusgabenPosten> posten) =>
        posten.All(entry => entry.TechnischeAnlageId is null)
            ? []
            : [.. posten
                .GroupBy(entry => entry.TechnischeAnlageId)
                .OrderBy(group => group.Key is null)
                .Select(group => new AnlageBetrag(group.Key, group.Sum(entry => entry.Betrag)))];

    private static List<AnlagenErgebnis> NachAnlage(IReadOnlyList<EinnahmenAusgabenZeile> zeilen)
    {
        var alle = zeilen.SelectMany(zeile => zeile.Posten.Select(posten => (zeile.Zeile, Posten: posten))).ToList();
        if (alle.All(entry => entry.Posten.TechnischeAnlageId is null))
        {
            return [];
        }

        return
        [
            .. alle
                .GroupBy(entry => entry.Posten.TechnischeAnlageId)
                .OrderBy(group => group.Key is null)
                .Select(group => new AnlagenErgebnis(
                    group.Key,
                    group.Where(entry => entry.Zeile.Kind == KategorieKind.Einnahme).Sum(entry => entry.Posten.Betrag),
                    group.Where(entry => entry.Zeile.Kind == KategorieKind.Ausgabe && !IsAbschreibung(entry.Zeile)).Sum(entry => entry.Posten.Betrag),
                    group.Where(entry => IsAbschreibung(entry.Zeile)).Sum(entry => entry.Posten.Betrag))),
        ];
    }

    /// <summary>
    /// Marks the purchases of a Buchung whose net amounts add up to another amount than the cost of the
    /// Wirtschaftsgüter that name it. A Storno is not compared: it cancels what was compared before.
    /// </summary>
    private static List<EinnahmenAusgabenPosten> MitAbweichung(
        List<(EinnahmenAusgabenPosten Posten, EinnahmenAusgabenPosition Position)> zugaenge,
        IReadOnlyList<Anschaffung> anschaffungen)
    {
        var kosten = anschaffungen
            .GroupBy(anschaffung => anschaffung.BuchungId)
            .ToDictionary(group => group.Key, group => group.DistinctBy(anschaffung => anschaffung.WirtschaftsgutId).Sum(anschaffung => anschaffung.Anschaffungskosten));
        var abweichend = zugaenge
            .Where(entry => entry.Position.StornoVonId is null)
            .GroupBy(entry => entry.Position.BuchungId)
            // Without Vorsteuerabzug (a Kleinunternehmer) the Umsatzsteuer belongs to the Anschaffungskosten (§ 6 Z 11 EStG).
            .Where(group => kosten.TryGetValue(group.Key, out var summe) && group.Sum(entry => entry.Position.ZaehltBrutto ? entry.Position.Netto + entry.Position.Umsatzsteuer : entry.Position.Netto) != summe)
            .Select(group => group.Key)
            .ToHashSet();

        return
        [
            .. zugaenge.Select(entry => abweichend.Contains(entry.Position.BuchungId)
                ? entry.Posten with { Hinweise = [.. entry.Posten.Hinweise, PostenHinweis.AnschaffungskostenWeichenAb] }
                : entry.Posten),
        ];
    }
}
