using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>
/// Calculates the Arbeitnehmerveranlagung of one year (<see cref="VeranlagungBerechnung"/>): pure and deterministic, from plain
/// values and the rules of the year, never a fallback to another year.
/// </summary>
/// <remarks>
/// <para>
/// <b>Rounding</b>: every position and every share of a piece of equipment is rounded to cents commercially
/// (<see cref="MoneyRounding.ToCents"/>), each step says by how much; sums are made of rounded steps, so every amount adds up to
/// the cent.
/// </para>
/// <para>
/// <b>Order of a line</b>: positions and shares of equipment, their sum, then the rules of the line – the reduction of digital
/// work equipment by the Telearbeitspauschale (2025, 2026), the yearly maximum, the carry-forward of furniture – and never
/// below zero.
/// </para>
/// </remarks>
public static class VeranlagungRechner
{
    /// <summary>The Veranlagung with the rules of <see cref="VeranlagungGrundlagen.Jahr"/>.</summary>
    /// <exception cref="RegelwerkNotFoundException">The year has no rule set or no rules for the Veranlagung.</exception>
    /// <exception cref="ArgumentException">The input is invalid (dates outside the year, amounts with more than two decimals …).</exception>
    public static VeranlagungBerechnung Berechnen(VeranlagungGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        return Berechnen(Regelwerke.ForJahr(grundlagen.Jahr), grundlagen);
    }

    /// <summary>The Veranlagung with the rules of <paramref name="regelwerk"/>, which must be those of the year of the input.</summary>
    /// <exception cref="RegelwerkNotFoundException">The rule set has no rules for the Veranlagung.</exception>
    /// <exception cref="ArgumentException">The input is invalid or of another year.</exception>
    public static VeranlagungBerechnung Berechnen(Jahresregelwerk regelwerk, VeranlagungGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(regelwerk);
        ArgumentNullException.ThrowIfNull(grundlagen);
        if (regelwerk.Jahr != grundlagen.Jahr)
        {
            throw new ArgumentException($"The input is for {grundlagen.Jahr}, the rule set for {regelwerk.Jahr}.", nameof(grundlagen));
        }

        var regeln = regelwerk.Veranlagung
            ?? throw new RegelwerkNotFoundException($"The Regelwerk {regelwerk.Jahr} has no rules for the Arbeitnehmerveranlagung.");
        Pruefen(grundlagen);
        return new Rechnung(regelwerk, regeln, grundlagen).Ergebnis();
    }

    private static readonly VeranlagungZeile[] ZeilenMitArbeitsmitteln =
        [VeranlagungZeile.DigitaleArbeitsmittel, VeranlagungZeile.Arbeitsmittel, VeranlagungZeile.ErgonomischesMobiliar];

    private static void Pruefen(VeranlagungGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen.Lohnzettel);
        ArgumentNullException.ThrowIfNull(grundlagen.Positionen);
        ArgumentNullException.ThrowIfNull(grundlagen.Arbeitsmittel);
        var jahr = grundlagen.Jahr;
        Betrag(grundlagen.MobiliarVortrag, nameof(grundlagen.MobiliarVortrag), nichtNegativ: true);

        foreach (var lohnzettel in grundlagen.Lohnzettel)
        {
            ArgumentNullException.ThrowIfNull(lohnzettel);
            ArgumentException.ThrowIfNullOrWhiteSpace(lohnzettel.Stelle, nameof(grundlagen.Lohnzettel));
            if (lohnzettel.Von > lohnzettel.Bis || lohnzettel.Von.Year != jahr || lohnzettel.Bis.Year != jahr)
            {
                throw new ArgumentException($"A Lohnzettel of {jahr} must lie within the year, from before to after.", nameof(grundlagen));
            }

            ArgumentOutOfRangeException.ThrowIfNegative(lohnzettel.Telearbeitstage, nameof(grundlagen));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(lohnzettel.Telearbeitstage, 366, nameof(grundlagen));
            Betrag(lohnzettel.SteuerpflichtigeBezuege, "Kennzahl 245", nichtNegativ: true);
            Betrag(lohnzettel.AnrechenbareLohnsteuer, "Kennzahl 260", nichtNegativ: true);
            Betrag(lohnzettel.TelearbeitspauschaleSteuerfrei, nameof(lohnzettel.TelearbeitspauschaleSteuerfrei), nichtNegativ: true);
            Betrag(lohnzettel.Pendlerpauschale, nameof(lohnzettel.Pendlerpauschale), nichtNegativ: true);
            Betrag(lohnzettel.Pendlereuro, nameof(lohnzettel.Pendlereuro), nichtNegativ: true);
        }

        foreach (var position in grundlagen.Positionen)
        {
            ArgumentNullException.ThrowIfNull(position);
            ArgumentNullException.ThrowIfNull(position.Referenz, nameof(grundlagen));
            if (position.Datum.Year != jahr)
            {
                throw new ArgumentException($"A position of {jahr} is dated {position.Datum:yyyy-MM-dd}; an amount counts in the year it was paid.", nameof(grundlagen));
            }

            Betrag(position.Betrag, nameof(position.Betrag), nichtNegativ: false);
            if (position.PrivatanteilProzent is { } prozent)
            {
                if (position.Zeile == VeranlagungZeile.Nebeneinkuenfte)
                {
                    throw new ArgumentException("Nebeneinkünfte are income and have no Privatanteil.", nameof(grundlagen));
                }

                Privatanteil.Validate(prozent);
            }
        }

        foreach (var arbeitsmittel in grundlagen.Arbeitsmittel)
        {
            ArgumentNullException.ThrowIfNull(arbeitsmittel);
            ArgumentNullException.ThrowIfNull(arbeitsmittel.Referenz, nameof(grundlagen));
            if (!ZeilenMitArbeitsmitteln.Contains(arbeitsmittel.Zeile))
            {
                throw new ArgumentException($"Work equipment belongs into a line of work equipment, not {arbeitsmittel.Zeile}.", nameof(grundlagen));
            }

            if (arbeitsmittel.Anschaffungskosten <= 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(grundlagen), "The cost of work equipment must be more than zero.");
            }

            Betrag(arbeitsmittel.Anschaffungskosten, nameof(arbeitsmittel.Anschaffungskosten), nichtNegativ: true);
            ArgumentOutOfRangeException.ThrowIfLessThan(arbeitsmittel.NutzungsdauerJahre, 1, nameof(grundlagen));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(arbeitsmittel.NutzungsdauerJahre, AbschreibungInput.MaxNutzungsdauerJahre, nameof(grundlagen));
            Privatanteil.Validate(arbeitsmittel.PrivatanteilProzent);
            if (arbeitsmittel.Anfangsbestand is { } bestand)
            {
                if (arbeitsmittel.Zeile == VeranlagungZeile.ErgonomischesMobiliar)
                {
                    throw new ArgumentException("Furniture is not depreciated; earlier years reach the Veranlagung through the MobiliarVortrag.", nameof(grundlagen));
                }

                if (bestand.Jahr >= jahr)
                {
                    throw new ArgumentException($"A takeover for the Veranlagung {jahr} needs the book value at the end of an earlier year.", nameof(grundlagen));
                }
            }
        }
    }

    private static void Betrag(decimal betrag, string name, bool nichtNegativ)
    {
        if (betrag != MoneyRounding.ToCents(betrag))
        {
            throw new ArgumentException($"{name} has more than two decimals.", name);
        }

        if (nichtNegativ && betrag < 0m)
        {
            throw new ArgumentOutOfRangeException(name, betrag, $"{name} cannot be negative.");
        }
    }

    /// <summary>One calculation: walks through the input once and collects the hints in order.</summary>
    private sealed class Rechnung(Jahresregelwerk regelwerk, Veranlagungsregeln regeln, VeranlagungGrundlagen grundlagen)
    {
        private readonly List<VeranlagungHinweis> _hinweise = [];
        private readonly Dictionary<VeranlagungZeile, List<VeranlagungSchritt>> _schritte = [];

        private int Jahr => grundlagen.Jahr;

        public VeranlagungBerechnung Ergebnis()
        {
            if (regelwerk.VorlaeufigFuer(RegelwerkBereich.Veranlagung).Count > 0)
            {
                Hinweis(VeranlagungHinweisCode.RegelwerkVorlaeufig, PruefSchwere.BitteAnsehen);
            }

            var lohnzettel = Lohnzettel();
            Positionen();
            Arbeitsmittel();

            var telearbeit = Telearbeit();
            var zeilen = new List<VeranlagungZeileErgebnis>();
            MobiliarErgebnis? mobiliar = null;
            foreach (var regel in regeln.Zeilen)
            {
                if (regel.Zeile == VeranlagungZeile.ErgonomischesMobiliar)
                {
                    var (ergebnis, zeile) = Mobiliar(regel);
                    mobiliar = ergebnis;
                    if (zeile is not null)
                    {
                        zeilen.Add(zeile);
                    }
                }
                else if (_schritte.TryGetValue(regel.Zeile, out var schritte))
                {
                    zeilen.Add(Zeile(regel, schritte, telearbeit));
                }
            }

            var werbungskosten = Werbungskosten(zeilen, telearbeit);
            var nebeneinkuenfte = Nebeneinkuenfte(zeilen);
            var pflicht = Pflichtveranlagung(nebeneinkuenfte, telearbeit);
            var gruppen = Enum.GetValues<VeranlagungGruppe>()
                .Select(gruppe => new VeranlagungGruppenSumme(
                    gruppe,
                    zeilen.Where(zeile => zeile.Gruppe == gruppe).Sum(zeile => zeile.Anzusetzen),
                    zeilen.Where(zeile => zeile.Gruppe == gruppe).Sum(zeile => zeile.Einzutragen)))
                .ToList();

            return new VeranlagungBerechnung(
                Jahr,
                zeilen,
                gruppen,
                werbungskosten,
                telearbeit,
                mobiliar!,
                nebeneinkuenfte,
                pflicht,
                lohnzettel,
                [.. _hinweise]);
        }

        private LohnzettelSummen Lohnzettel()
        {
            var alle = grundlagen.Lohnzettel;
            if (alle.Count == 0)
            {
                Hinweis(VeranlagungHinweisCode.KeinLohnzettel, PruefSchwere.BitteAnsehen);
            }

            var gleicheStelle = Paare(alle).Any(paar => string.Equals(paar.A.Stelle, paar.B.Stelle, StringComparison.Ordinal) && Ueberschneiden(paar.A, paar.B));
            if (gleicheStelle)
            {
                Hinweis(VeranlagungHinweisCode.LohnzettelUeberschneiden, PruefSchwere.BitteAnsehen);
            }

            if (alle.Any(zettel => zettel.Art == BezugsArt.Arbeitslosengeld))
            {
                Hinweis(VeranlagungHinweisCode.HochrechnungMoeglich, PruefSchwere.Hinweis);
            }

            return new LohnzettelSummen(
                alle.Count,
                alle.Sum(zettel => zettel.SteuerpflichtigeBezuege),
                alle.Sum(zettel => zettel.AnrechenbareLohnsteuer),
                alle.Sum(zettel => zettel.Pendlerpauschale),
                alle.Sum(zettel => zettel.Pendlereuro));
        }

        private void Positionen()
        {
            foreach (var position in grundlagen.Positionen.OrderBy(position => position.Datum))
            {
                var prozent = position.PrivatanteilProzent ?? 0m;
                var exakt = position.Betrag * (100m - prozent) / 100m;
                var betrag = Privatanteil.BusinessShare(position.Betrag, prozent);
                Schritt(position.Zeile, new VeranlagungSchritt(
                    VeranlagungSchrittArt.Position,
                    betrag,
                    position.Referenz,
                    Ausgangsbetrag: position.Betrag,
                    PrivatanteilProzent: position.PrivatanteilProzent,
                    Rundung: betrag - exakt));

                if (!position.MitBeleg)
                {
                    Hinweis(VeranlagungHinweisCode.OhneBeleg, PruefSchwere.Hinweis, position.Zeile, position.Referenz);
                }

                if (position.Zeile is VeranlagungZeile.DigitaleArbeitsmittel or VeranlagungZeile.Arbeitsmittel
                    && !regelwerk.GeringwertigeWirtschaftsgueter.IsGeringwertig(position.Betrag))
                {
                    Hinweis(VeranlagungHinweisCode.PositionUeberGwgGrenze, PruefSchwere.BitteAnsehen, position.Zeile, position.Referenz, position.Betrag);
                }
            }
        }

        private void Arbeitsmittel()
        {
            foreach (var arbeitsmittel in grundlagen.Arbeitsmittel.OrderBy(arbeitsmittel => arbeitsmittel.Inbetriebnahme))
            {
                if (arbeitsmittel.Inbetriebnahme.Year > Jahr)
                {
                    continue;
                }

                var schritt = ArbeitsmittelBehandlungen.Fuer(regelwerk, arbeitsmittel.Zeile, arbeitsmittel.Anschaffungskosten, arbeitsmittel.NutzungsdauerJahre) switch
                {
                    ArbeitsmittelBehandlung.Mobiliar => Sofort(arbeitsmittel, VeranlagungSchrittArt.Mobiliar),
                    ArbeitsmittelBehandlung.Sofortabzug => Sofort(arbeitsmittel, VeranlagungSchrittArt.Sofortabzug),
                    _ => Abschreibung(arbeitsmittel),
                };
                if (schritt is null)
                {
                    continue;
                }

                Schritt(arbeitsmittel.Zeile, schritt);
                if (!arbeitsmittel.MitBeleg)
                {
                    Hinweis(VeranlagungHinweisCode.OhneBeleg, PruefSchwere.Hinweis, arbeitsmittel.Zeile, arbeitsmittel.Referenz);
                }
            }
        }

        /// <summary>Deducted in full in the year it was put into use, its business share; nothing in later years.</summary>
        private VeranlagungSchritt? Sofort(VeranlagungArbeitsmittel arbeitsmittel, VeranlagungSchrittArt art)
        {
            if (arbeitsmittel.Inbetriebnahme.Year != Jahr)
            {
                return null;
            }

            var kosten = arbeitsmittel.Anschaffungskosten;
            var betrag = Privatanteil.BusinessShare(kosten, arbeitsmittel.PrivatanteilProzent);
            return new VeranlagungSchritt(
                art,
                betrag,
                arbeitsmittel.Referenz,
                Ausgangsbetrag: kosten,
                PrivatanteilProzent: arbeitsmittel.PrivatanteilProzent,
                Rundung: betrag - (kosten * (100m - arbeitsmittel.PrivatanteilProzent) / 100m));
        }

        /// <summary>The depreciation of the year by the plan of the Anlagen (§ 16 Abs. 1 Z 8 EStG with § 7 EStG), its business share.</summary>
        private VeranlagungSchritt? Abschreibung(VeranlagungArbeitsmittel arbeitsmittel)
        {
            var plan = Abschreibungsplan.Berechnen(
                new AbschreibungInput(
                    arbeitsmittel.Anschaffungskosten,
                    arbeitsmittel.Inbetriebnahme,
                    arbeitsmittel.NutzungsdauerJahre,
                    arbeitsmittel.Anfangsbestand,
                    arbeitsmittel.Abgangsdatum),
                regelwerk.Abschreibung);
            var anteil = (100m - arbeitsmittel.PrivatanteilProzent) / 100m;

            if (plan.Abgang is { } abgang && abgang.Jahr == Jahr && abgang.Restbuchwert > 0m)
            {
                Hinweis(
                    VeranlagungHinweisCode.RestbuchwertBeiAbgang,
                    PruefSchwere.BitteAnsehen,
                    arbeitsmittel.Zeile,
                    arbeitsmittel.Referenz,
                    Privatanteil.BusinessShare(abgang.Restbuchwert, arbeitsmittel.PrivatanteilProzent));
            }

            var eintrag = plan.Jahre.FirstOrDefault(jahr => jahr.Jahr == Jahr);
            if (eintrag is null || eintrag.Abschreibung == 0m)
            {
                return null;
            }

            if (plan.Abweichung is { } abweichung)
            {
                Hinweis(VeranlagungHinweisCode.UebernahmeBuchwertWeichtAb, PruefSchwere.BitteAnsehen, arbeitsmittel.Zeile, arbeitsmittel.Referenz, abweichung.Differenz);
            }

            var betrag = Privatanteil.BusinessShare(eintrag.Abschreibung, arbeitsmittel.PrivatanteilProzent);
            return new VeranlagungSchritt(
                VeranlagungSchrittArt.Abschreibung,
                betrag,
                arbeitsmittel.Referenz,
                Ausgangsbetrag: eintrag.Abschreibung,
                PrivatanteilProzent: arbeitsmittel.PrivatanteilProzent,
                Rundung: betrag - (eintrag.Abschreibung * anteil),
                Abschreibung: new ArbeitsmittelAbschreibung(
                    arbeitsmittel.Anschaffungskosten,
                    arbeitsmittel.NutzungsdauerJahre,
                    plan.Jahresbetrag,
                    HalbesJahr(plan, arbeitsmittel),
                    eintrag.Abschreibung,
                    eintrag.BuchwertEnde));
        }

        private bool HalbesJahr(Abschreibungsplan plan, VeranlagungArbeitsmittel arbeitsmittel)
        {
            if (Jahr == plan.ErstesJahr && plan.HalbeAbschreibungImErstenJahr)
            {
                return true;
            }

            if (plan.Abgang is not { } abgang || abgang.Jahr != Jahr || plan.Regeln.Abgang != AbgangsAbschreibung.Halbjahresregel)
            {
                return false;
            }

            var jahresbeginn = new DateOnly(Jahr, 1, 1);
            var von = arbeitsmittel.Inbetriebnahme > jahresbeginn ? arbeitsmittel.Inbetriebnahme : jahresbeginn;
            return plan.Regeln.Halbjahresregel.NurHalbeJahresabschreibung(von, abgang.Datum);
        }

        /// <summary>
        /// The Telearbeitspauschale of the year (§ 26 Z 9 lit. a EStG): due is the amount per day for at most the days of the
        /// rule; what the employers paid less is deducted automatically (§ 16 Abs. 1 Z 7a lit. b EStG), unless an Arbeitszimmer is
        /// deducted; what they paid more is taxed in a Pflichtveranlagung. Digital work equipment is reduced by the part paid
        /// tax-free as due plus the difference (§ 16 Abs. 1 Z 7 EStG). Null in a year without Telearbeitspauschale.
        /// </summary>
        private TelearbeitErgebnis? Telearbeit()
        {
            var steuerfrei = grundlagen.Lohnzettel.Sum(zettel => zettel.TelearbeitspauschaleSteuerfrei);
            if (regeln.Telearbeit is not { } regel)
            {
                if (steuerfrei > 0m)
                {
                    Hinweis(VeranlagungHinweisCode.TelearbeitspauschaleEntfallen, PruefSchwere.BitteAnsehen, betrag: steuerfrei);
                }

                return null;
            }

            var tage = Telearbeitstage;
            var pauschale = regel.Pauschale(tage);
            var arbeitszimmer = _schritte.TryGetValue(VeranlagungZeile.Arbeitszimmer, out var zimmer) && zimmer.Sum(schritt => schritt.Betrag) > 0m;
            var differenz = arbeitszimmer ? 0m : Math.Max(0m, pauschale - steuerfrei);
            var zuViel = Math.Max(0m, steuerfrei - pauschale);
            if (differenz > 0m)
            {
                Hinweis(VeranlagungHinweisCode.TelearbeitDifferenzAutomatisch, PruefSchwere.Hinweis, betrag: differenz);
            }

            if (arbeitszimmer && tage > 0)
            {
                Hinweis(VeranlagungHinweisCode.ArbeitszimmerUndTelearbeit, PruefSchwere.BitteAnsehen, VeranlagungZeile.Arbeitszimmer);
            }

            return new TelearbeitErgebnis(tage, regel.AnrechenbareTage(tage), pauschale, steuerfrei, differenz, zuViel, Math.Min(steuerfrei, pauschale) + differenz);
        }

        private int Telearbeitstage => grundlagen.Lohnzettel.Sum(zettel => zettel.Telearbeitstage);

        /// <summary>The rules of one line after its positions: reduction for Telearbeit, maximum, never below zero.</summary>
        private VeranlagungZeileErgebnis Zeile(VeranlagungZeileRegel regel, List<VeranlagungSchritt> eingang, TelearbeitErgebnis? telearbeit)
        {
            var schritte = new List<VeranlagungSchritt>(eingang);
            var summe = eingang.Sum(schritt => schritt.Betrag);
            schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.Summe, summe));
            var wert = summe;

            if (regel.Zeile == VeranlagungZeile.DigitaleArbeitsmittel && telearbeit is { KuerzungDigitaleArbeitsmittel: > 0m } && wert > 0m)
            {
                var kuerzung = Math.Min(telearbeit.KuerzungDigitaleArbeitsmittel, wert);
                schritte.Add(new VeranlagungSchritt(
                    VeranlagungSchrittArt.KuerzungTelearbeit,
                    -kuerzung,
                    Ausgangsbetrag: telearbeit.KuerzungDigitaleArbeitsmittel,
                    Tage: telearbeit.AnrechenbareTage));
                wert -= kuerzung;
                Hinweis(VeranlagungHinweisCode.DigitaleArbeitsmittelGekuerzt, PruefSchwere.Hinweis, regel.Zeile, betrag: kuerzung);
            }

            if (regel.Hoechstbetrag is { } hoechstbetrag && wert > hoechstbetrag)
            {
                schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.Hoechstbetrag, hoechstbetrag - wert, Ausgangsbetrag: hoechstbetrag));
                Hinweis(VeranlagungHinweisCode.HoechstbetragUeberschritten, PruefSchwere.Hinweis, regel.Zeile, betrag: wert - hoechstbetrag);
                wert = hoechstbetrag;
            }

            wert = NichtUnterNull(regel, schritte, wert);
            schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.Anzusetzen, wert));

            var einzutragen = regel.Erfassung switch
            {
                VeranlagungErfassung.Eintragen or VeranlagungErfassung.EintragenWennNichtImLohnzettel =>
                    regel.Zeile == VeranlagungZeile.DigitaleArbeitsmittel ? Math.Max(0m, summe) : wert,
                _ => 0m,
            };
            ZeilenHinweise(regel, wert);
            return new VeranlagungZeileErgebnis(regel, summe, wert, einzutragen, schritte);
        }

        private decimal NichtUnterNull(VeranlagungZeileRegel regel, List<VeranlagungSchritt> schritte, decimal wert)
        {
            if (regel.Gruppe == VeranlagungGruppe.Einkuenfte || wert >= 0m)
            {
                return wert;
            }

            schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.NichtUnterNull, -wert));
            Hinweis(VeranlagungHinweisCode.ZeileNegativ, PruefSchwere.BitteAnsehen, regel.Zeile);
            return 0m;
        }

        private void ZeilenHinweise(VeranlagungZeileRegel regel, decimal wert)
        {
            if (regel.Erfassung == VeranlagungErfassung.AutomatischUebermittelt)
            {
                Hinweis(VeranlagungHinweisCode.AutomatischUebermittelt, PruefSchwere.Hinweis, regel.Zeile, betrag: wert);
            }

            if (regel.Erfassung == VeranlagungErfassung.EintragenWennNichtImLohnzettel)
            {
                Hinweis(VeranlagungHinweisCode.NurWennNichtImLohnzettel, PruefSchwere.Hinweis, regel.Zeile);
            }

            if (regel.Zeile == VeranlagungZeile.Spenden && wert > 0m)
            {
                Hinweis(VeranlagungHinweisCode.SpendenHoechstbetragNichtGeprueft, PruefSchwere.Hinweis, regel.Zeile);
            }

            if (regel.MitSelbstbehalt && wert > 0m)
            {
                Hinweis(VeranlagungHinweisCode.Selbstbehalt, PruefSchwere.Hinweis, regel.Zeile);
            }
        }

        /// <summary>
        /// Ergonomic furniture (§ 16 Abs. 1 Z 7a lit. a EStG): with the condition of the year met, the carry-forward first (the
        /// oldest amounts first), then the expenses of the year, together at most the maximum; the rest is carried forward. Without
        /// the condition nothing is deducted and everything is carried forward. The line shows the expenses of the year to enter.
        /// </summary>
        private (MobiliarErgebnis Ergebnis, VeranlagungZeileErgebnis? Zeile) Mobiliar(VeranlagungZeileRegel regel)
        {
            var regelMobiliar = regeln.Mobiliar;
            var eingang = _schritte.GetValueOrDefault(VeranlagungZeile.ErgonomischesMobiliar) ?? [];
            var vortrag = grundlagen.MobiliarVortrag;
            var schritte = new List<VeranlagungSchritt>(eingang);
            var summe = eingang.Sum(schritt => schritt.Betrag);
            schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.Summe, summe));
            var aufwand = NichtUnterNull(regel, schritte, summe);

            var tage = Telearbeitstage;
            var voraussetzung = (regelMobiliar.MindestTelearbeitstage is not { } mindestens || tage >= mindestens)
                && (!regelMobiliar.VereinbarungErforderlich || grundlagen.TelearbeitVereinbart);
            decimal vortragVerwendet = 0m, aufwandVerwendet = 0m;
            if (voraussetzung)
            {
                vortragVerwendet = Math.Min(vortrag, regelMobiliar.Hoechstbetrag);
                aufwandVerwendet = Math.Min(aufwand, regelMobiliar.Hoechstbetrag - vortragVerwendet);
                if (vortragVerwendet > 0m)
                {
                    schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.MobiliarVortrag, vortragVerwendet, Ausgangsbetrag: vortrag));
                    Hinweis(VeranlagungHinweisCode.MobiliarVortragNichtEintragen, PruefSchwere.Hinweis, regel.Zeile, betrag: vortragVerwendet);
                }

                if (aufwand > aufwandVerwendet)
                {
                    schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.Hoechstbetrag, aufwandVerwendet - aufwand, Ausgangsbetrag: regelMobiliar.Hoechstbetrag));
                }
            }
            else if (aufwand > 0m)
            {
                schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.MobiliarOhneVoraussetzung, -aufwand, Tage: tage));
            }

            var anzusetzen = vortragVerwendet + aufwandVerwendet;
            var vortragNeu = vortrag - vortragVerwendet + aufwand - aufwandVerwendet;
            schritte.Add(new VeranlagungSchritt(VeranlagungSchrittArt.Anzusetzen, anzusetzen));

            if (!voraussetzung && (aufwand > 0m || vortrag > 0m))
            {
                var code = regelMobiliar.VereinbarungErforderlich ? VeranlagungHinweisCode.MobiliarOhneVereinbarung : VeranlagungHinweisCode.MobiliarZuWenigTelearbeitstage;
                Hinweis(code, PruefSchwere.BitteAnsehen, regel.Zeile, betrag: vortragNeu);
            }
            else if (vortragNeu > 0m)
            {
                Hinweis(VeranlagungHinweisCode.MobiliarVortragBleibt, PruefSchwere.Hinweis, regel.Zeile, betrag: vortragNeu);
            }

            var ergebnis = new MobiliarErgebnis(aufwand, vortrag, voraussetzung, vortragVerwendet, aufwandVerwendet, anzusetzen, vortragNeu);
            var zeile = eingang.Count > 0 || vortrag > 0m
                ? new VeranlagungZeileErgebnis(regel, summe, anzusetzen, aufwand, schritte)
                : null;
            return (ergebnis, zeile);
        }

        /// <summary>The Werbungskosten against the Pauschale of § 16 Abs. 3 EStG, which only an active employment gets.</summary>
        private WerbungskostenErgebnis Werbungskosten(List<VeranlagungZeileErgebnis> zeilen, TelearbeitErgebnis? telearbeit)
        {
            var werbungskosten = zeilen.Where(zeile => zeile.Gruppe == VeranlagungGruppe.Werbungskosten).ToList();
            var mitAnrechnung = werbungskosten.Where(zeile => zeile.Regel.AufPauschaleAngerechnet).Sum(zeile => zeile.Anzusetzen);
            var ohneAnrechnung = werbungskosten.Where(zeile => !zeile.Regel.AufPauschaleAngerechnet).Sum(zeile => zeile.Anzusetzen);
            var differenz = telearbeit?.Differenz ?? 0m;
            var anwendbar = grundlagen.Lohnzettel.Any(zettel => zettel.Art == BezugsArt.Arbeitgeber);
            var pauschale = anwendbar ? regeln.Werbungskostenpauschale : 0m;
            if (anwendbar && mitAnrechnung > 0m && mitAnrechnung <= pauschale)
            {
                Hinweis(VeranlagungHinweisCode.WerbungskostenUnterPauschale, PruefSchwere.Hinweis, betrag: mitAnrechnung);
            }

            return new WerbungskostenErgebnis(
                mitAnrechnung,
                ohneAnrechnung,
                differenz,
                anwendbar,
                pauschale,
                Math.Max(0m, mitAnrechnung - pauschale),
                Math.Max(mitAnrechnung, pauschale) + ohneAnrechnung + differenz);
        }

        /// <summary>The Nebeneinkünfte against the Veranlagungsfreibetrag (§ 39 Abs. 5 EStG).</summary>
        private NebeneinkuenfteErgebnis Nebeneinkuenfte(List<VeranlagungZeileErgebnis> zeilen)
        {
            var summe = zeilen.Where(zeile => zeile.Zeile == VeranlagungZeile.Nebeneinkuenfte).Sum(zeile => zeile.Anzusetzen);
            var freibetrag = regeln.Freibetrag.Abzug(summe);
            var erklaerung = summe > regeln.Freibetrag.Betrag;
            if (erklaerung)
            {
                Hinweis(VeranlagungHinweisCode.NebeneinkuenfteMitE1, PruefSchwere.BitteAnsehen, VeranlagungZeile.Nebeneinkuenfte, betrag: summe - freibetrag);
            }
            else if (summe > 0m)
            {
                Hinweis(VeranlagungHinweisCode.NebeneinkuenfteSteuerfrei, PruefSchwere.Hinweis, VeranlagungZeile.Nebeneinkuenfte, betrag: summe);
            }

            return new NebeneinkuenfteErgebnis(summe, freibetrag, summe - freibetrag, erklaerung);
        }

        /// <summary>The cases of § 41 Abs. 1 EStG the data shows, and the deadlines of the year.</summary>
        private PflichtveranlagungErgebnis Pflichtveranlagung(NebeneinkuenfteErgebnis nebeneinkuenfte, TelearbeitErgebnis? telearbeit)
        {
            var gruende = new List<PflichtveranlagungTatbestand>();
            void Falls(bool zutreffend, PflichtveranlagungGrund grund)
            {
                if (zutreffend && regeln.Tatbestand(grund) is { } tatbestand)
                {
                    gruende.Add(tatbestand);
                }
            }

            var bezuege = grundlagen.Lohnzettel.Where(zettel => zettel.Art is BezugsArt.Arbeitgeber or BezugsArt.Pension).ToList();
            Falls(nebeneinkuenfte.ErklaerungE1, PflichtveranlagungGrund.Nebeneinkuenfte);
            Falls(
                Paare(bezuege).Any(paar => !string.Equals(paar.A.Stelle, paar.B.Stelle, StringComparison.Ordinal) && Ueberschneiden(paar.A, paar.B)),
                PflichtveranlagungGrund.MehrereBezuegeGleichzeitig);
            Falls(
                grundlagen.Lohnzettel.Any(zettel => zettel.Art is BezugsArt.Krankengeld or BezugsArt.SonstigeBezuegeNach69),
                PflichtveranlagungGrund.BezuegeNach69);
            Falls(telearbeit is { ZuVielSteuerfrei: > 0m }, PflichtveranlagungGrund.TelearbeitspauschaleZuHoch);

            if (gruende.Any(grund => grund.Grund == PflichtveranlagungGrund.BezuegeNach69))
            {
                Hinweis(VeranlagungHinweisCode.VeranlagungVonAmtsWegen, PruefSchwere.Hinweis);
            }

            if (gruende.Any(grund => grund.ErklaerungspflichtUeberGrenze))
            {
                Hinweis(VeranlagungHinweisCode.ErklaerungspflichtUeberGrenze, PruefSchwere.Hinweis, betrag: regeln.Erklaerungsgrenze);
            }

            return new PflichtveranlagungErgebnis(
                gruende.Count > 0,
                gruende,
                regeln.Erklaerungsgrenze,
                regeln.Fristen.AbgabePapier(Jahr),
                regeln.Fristen.AbgabeElektronisch(Jahr),
                regeln.Fristen.AntragBis(Jahr));
        }

        private void Schritt(VeranlagungZeile zeile, VeranlagungSchritt schritt)
        {
            if (!_schritte.TryGetValue(zeile, out var schritte))
            {
                schritte = [];
                _schritte[zeile] = schritte;
            }

            schritte.Add(schritt);
        }

        private void Hinweis(
            VeranlagungHinweisCode code,
            PruefSchwere schwere,
            VeranlagungZeile? zeile = null,
            VeranlagungReferenz? referenz = null,
            decimal? betrag = null) =>
            _hinweise.Add(new VeranlagungHinweis(code, schwere, zeile, referenz, betrag));

        private static IEnumerable<(VeranlagungLohnzettel A, VeranlagungLohnzettel B)> Paare(IReadOnlyList<VeranlagungLohnzettel> zettel)
        {
            for (var i = 0; i < zettel.Count; i++)
            {
                for (var j = i + 1; j < zettel.Count; j++)
                {
                    yield return (zettel[i], zettel[j]);
                }
            }
        }

        private static bool Ueberschneiden(VeranlagungLohnzettel a, VeranlagungLohnzettel b) => a.Von <= b.Bis && b.Von <= a.Bis;
    }
}
