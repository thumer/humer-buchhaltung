using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Anlagen;

/// <summary>One calendar year of a depreciation plan.</summary>
/// <param name="Zugang">The cost, in the year it was put into operation.</param>
/// <param name="Abgang">The remaining book value that leaves with an Abgang in this year.</param>
/// <param name="Kumuliert">
/// Depreciation up to the end of this year: always <c>Anschaffungskosten − BuchwertEnde − Abgang</c>.
/// After a takeover it starts from the given book value, not from the reconstructed years.
/// </param>
/// <param name="Rekonstruiert">A year up to the cut-off of a takeover: calculated for display, not kept here.</param>
public sealed record AbschreibungsJahr(
    int Jahr,
    decimal BuchwertBeginn,
    decimal Zugang,
    decimal Abschreibung,
    decimal Abgang,
    decimal BuchwertEnde,
    decimal Kumuliert,
    bool Rekonstruiert);

/// <summary>
/// Finding of a takeover: the book value given for the cut-off is not the one the plan calculates.
/// The plan goes on from the given value; this says by how much it differs.
/// </summary>
public sealed record Buchwertabweichung(int Jahr, decimal Berechnet, decimal Uebernommen)
{
    /// <summary>Given minus calculated: positive when more is left to depreciate than calculated.</summary>
    public decimal Differenz => Uebernommen - Berechnet;
}

/// <summary>What happens in the year a Wirtschaftsgut leaves the business.</summary>
/// <param name="AbschreibungImJahr">Depreciation of the year of the Abgang, after <see cref="AbgangsAbschreibung"/>.</param>
/// <param name="Restbuchwert">The book value that leaves; nothing is depreciated afterwards.</param>
public sealed record AbgangErgebnis(DateOnly Datum, decimal AbschreibungImJahr, decimal Restbuchwert)
{
    public int Jahr => Datum.Year;
}

/// <summary>
/// The linear depreciation of one Wirtschaftsgut over all years (§ 7 EStG), calculated from plain
/// values with <see cref="Berechnen"/>.
/// </summary>
/// <remarks>
/// <para>
/// Rounding: the yearly amount is <c>Anschaffungskosten / Nutzungsdauer</c>, rounded commercially
/// to cents; a half first year (Halbjahresregel) is half of that rounded amount, again rounded to
/// cents. Every year depreciates that amount, and the last year of the plan (year Nutzungsdauer,
/// or one year later with a half first year) takes cost minus everything before it, so all rounding
/// differences land in the last year and the plan adds up to the cost to the cent – exactly what a
/// spreadsheet does that rounds the yearly amount and lets the last year take the rest.
/// </para>
/// <para>
/// A plan never depreciates more than the book value; should the rounded yearly amounts use up a
/// cost of a few cents before the last year, the plan ends early.
/// </para>
/// <para>
/// Takeover (<see cref="Anfangsbestand"/>): the years up to the cut-off are reconstructed with the
/// same arithmetic, for display. A matching book value continues the plan unchanged. A deviating
/// one is reported in <see cref="Abweichung"/>, and the plan continues from the given value with
/// the same yearly amount until it is used up: no catching up and no new distribution, so a lower
/// value ends the plan earlier and a higher one makes it run longer. Up to the original last year
/// each year takes what the original plan scheduled for it. A rest of at most one cent per year of
/// useful life beyond that amount (rounding cents) is taken in the same year instead of opening a
/// year of its own.
/// </para>
/// </remarks>
public sealed class Abschreibungsplan
{
    private Abschreibungsplan(
        AbschreibungInput input,
        Abschreibungsregeln regeln,
        decimal jahresbetrag,
        bool halbeAbschreibungImErstenJahr,
        IReadOnlyList<AbschreibungsJahr> jahre,
        Buchwertabweichung? abweichung,
        AbgangErgebnis? abgang)
    {
        Input = input;
        Regeln = regeln;
        Jahresbetrag = jahresbetrag;
        HalbeAbschreibungImErstenJahr = halbeAbschreibungImErstenJahr;
        Jahre = jahre;
        Abweichung = abweichung;
        Abgang = abgang;
    }

    public AbschreibungInput Input { get; }

    public Abschreibungsregeln Regeln { get; }

    /// <summary>The rounded yearly amount: cost divided by the useful life, to the cent.</summary>
    public decimal Jahresbetrag { get; }

    /// <summary>Whether the first year gets only half the yearly amount (Halbjahresregel).</summary>
    public bool HalbeAbschreibungImErstenJahr { get; }

    /// <summary>The years of the plan, without gaps, from the year it was put into operation to <see cref="LetztesJahr"/>.</summary>
    public IReadOnlyList<AbschreibungsJahr> Jahre { get; }

    /// <summary>The finding of a takeover whose book value differs from the calculated one; null when it matches or there is none.</summary>
    public Buchwertabweichung? Abweichung { get; }

    /// <summary>The Abgang, if the input has one; also when it was fully depreciated before.</summary>
    public AbgangErgebnis? Abgang { get; }

    public int ErstesJahr => Input.Inbetriebnahme.Year;

    /// <summary>
    /// The last year of the plan: the year after which the book value is zero
    /// ("abgeschrieben mit Ende 2033"), or the year of the Abgang when <see cref="EndetDurchAbgang"/>.
    /// </summary>
    public int LetztesJahr => Jahre[^1].Jahr;

    /// <summary>Whether the plan ends because the Wirtschaftsgut left before it was fully depreciated ("ausgeschieden am …").</summary>
    public bool EndetDurchAbgang => Abgang is { } abgang && abgang.Jahr == LetztesJahr;

    /// <summary>Sum of the depreciation of all years; the cost, less a takeover's <see cref="Buchwertabweichung.Differenz"/> and the remaining book value of an Abgang.</summary>
    public decimal SummeAbschreibung => Jahre.Sum(jahr => jahr.Abschreibung);

    /// <summary>Calculates the plan. Refuses an input that does not pass <see cref="AbschreibungInput.Validate"/>.</summary>
    /// <exception cref="AbschreibungInputException">The input is invalid.</exception>
    public static Abschreibungsplan Berechnen(AbschreibungInput input, Abschreibungsregeln? regeln = null)
    {
        var errors = AbschreibungInput.Validate(input);
        if (errors.Count > 0)
        {
            throw new AbschreibungInputException(errors);
        }

        regeln ??= Abschreibungsregeln.Standard;
        var kosten = input.Anschaffungskosten;
        var start = input.Inbetriebnahme.Year;
        var jahresbetrag = MoneyRounding.ToCents(kosten / input.NutzungsdauerJahre);
        var halb = regeln.Halbjahresregel.NurHalbeJahresabschreibung(input.Inbetriebnahme, new DateOnly(start, 12, 31));
        var ursprung = Ursprungsplan(kosten, jahresbetrag, start, input.NutzungsdauerJahre, halb);

        var rechnung = new Rechnung(input, regeln, jahresbetrag);
        var stichtag = input.Anfangsbestand?.Jahr;
        foreach (var (jahr, betrag) in ursprung)
        {
            if (jahr > stichtag || rechnung.Fertig)
            {
                break;
            }

            rechnung.Jahr(jahr, betrag, rekonstruiert: stichtag is not null);
        }

        Buchwertabweichung? abweichung = null;
        if (input.Anfangsbestand is { } bestand)
        {
            if (rechnung.Buchwert != bestand.Buchwert)
            {
                abweichung = new Buchwertabweichung(bestand.Jahr, rechnung.Buchwert, bestand.Buchwert);
            }

            rechnung.Uebernehmen(bestand);
            var geplant = ursprung.ToDictionary(eintrag => eintrag.Jahr, eintrag => eintrag.Betrag);
            var letztesJahr = ursprung[^1].Jahr;
            var toleranz = input.NutzungsdauerJahre * 0.01m;
            for (var jahr = bestand.Jahr + 1; rechnung.Buchwert > 0m && !rechnung.Fertig; jahr++)
            {
                var betrag = abweichung is null
                    ? geplant[jahr]
                    : Fortsetzung(rechnung.Buchwert, jahr <= letztesJahr ? geplant[jahr] : jahresbetrag, toleranz);
                rechnung.Jahr(jahr, betrag, rekonstruiert: false);
            }
        }

        return new Abschreibungsplan(input, regeln, jahresbetrag, halb, rechnung.Jahre, abweichung, rechnung.AbgangErgebnis());
    }

    /// <summary>Where the Wirtschaftsgut stands in <paramref name="jahr"/>.</summary>
    public AnlageVerlauf VerlaufIm(int jahr)
    {
        if (jahr < ErstesJahr)
        {
            return AnlageVerlauf.NochNichtInBetrieb;
        }

        if (Abgang is { } abgang && jahr >= abgang.Jahr)
        {
            return jahr == abgang.Jahr ? AnlageVerlauf.ScheidetAus : AnlageVerlauf.Ausgeschieden;
        }

        return jahr < LetztesJahr ? AnlageVerlauf.Laufend : jahr == LetztesJahr ? AnlageVerlauf.EndetImJahr : AnlageVerlauf.Abgeschrieben;
    }

    /// <summary>
    /// Whether the depreciation ends in <paramref name="jahr"/> or the year after, for a Wirtschaftsgut
    /// on the sheet of <paramref name="jahr"/>: what changes soon. One that leaves with an Abgang does not end, it leaves.
    /// </summary>
    public bool EndetBald(int jahr) =>
        !EndetDurchAbgang && (VerlaufIm(jahr) is AnlageVerlauf.Laufend or AnlageVerlauf.EndetImJahr) && LetztesJahr <= jahr + 1;

    /// <summary>The line of the asset register for <paramref name="jahr"/>; all zero when it is not on that year's sheet.</summary>
    public AnlagenverzeichnisZeile ZeileIm(int jahr)
    {
        var verlauf = VerlaufIm(jahr);
        var rekonstruiert = Input.Anfangsbestand is { } bestand && jahr <= bestand.Jahr;
        if (verlauf is AnlageVerlauf.NochNichtInBetrieb or AnlageVerlauf.Ausgeschieden)
        {
            return new AnlagenverzeichnisZeile(jahr, verlauf, 0m, 0m, 0m, 0m, 0m, 0m, rekonstruiert);
        }

        var eintrag = Jahre.FirstOrDefault(entry => entry.Jahr == jahr);
        return eintrag is null
            ? new AnlagenverzeichnisZeile(jahr, verlauf, Input.Anschaffungskosten, 0m, 0m, 0m, 0m, 0m, rekonstruiert)
            : new AnlagenverzeichnisZeile(
                jahr,
                verlauf,
                Input.Anschaffungskosten,
                eintrag.BuchwertBeginn,
                eintrag.Zugang,
                eintrag.Abschreibung,
                eintrag.Abgang,
                eintrag.BuchwertEnde,
                eintrag.Rekonstruiert);
    }

    /// <summary>
    /// The plan as a spreadsheet keeps it: the yearly amount every year (half of it in a half first
    /// year), never more than is left, and the last year takes the rest.
    /// </summary>
    private static List<(int Jahr, decimal Betrag)> Ursprungsplan(decimal kosten, decimal jahresbetrag, int start, int nutzungsdauer, bool halb)
    {
        var anzahl = nutzungsdauer + (halb ? 1 : 0);
        var plan = new List<(int Jahr, decimal Betrag)>(anzahl);
        var buchwert = kosten;
        for (var index = 0; index < anzahl && buchwert > 0m; index++)
        {
            var regulaer = index == 0 && halb ? MoneyRounding.ToCents(jahresbetrag / 2) : jahresbetrag;
            var betrag = index == anzahl - 1 ? buchwert : Math.Min(regulaer, buchwert);
            buchwert -= betrag;
            plan.Add((start + index, betrag));
        }

        return plan;
    }

    /// <summary>After a deviating takeover: the scheduled amount, or the whole rest when only rounding cents would be left.</summary>
    private static decimal Fortsetzung(decimal buchwert, decimal regulaer, decimal toleranz) =>
        buchwert - regulaer <= toleranz ? buchwert : regulaer;

    /// <summary>Walks through the years and keeps book value, accumulated depreciation and the Abgang.</summary>
    private sealed class Rechnung(AbschreibungInput input, Abschreibungsregeln regeln, decimal jahresbetrag)
    {
        private readonly List<AbschreibungsJahr> _jahre = [];
        private decimal _kumuliert;
        private AbgangErgebnis? _abgang;

        public IReadOnlyList<AbschreibungsJahr> Jahre => _jahre;

        /// <summary>Book value at the end of the last year walked through.</summary>
        public decimal Buchwert { get; private set; }

        /// <summary>The Wirtschaftsgut has left; no further years.</summary>
        public bool Fertig => _abgang is not null;

        public void Jahr(int jahr, decimal geplant, bool rekonstruiert)
        {
            var zugang = jahr == input.Inbetriebnahme.Year ? input.Anschaffungskosten : 0m;
            var beginn = Buchwert;
            var abschreibung = geplant;
            var abgang = 0m;
            if (input.Abgangsdatum is { } datum && datum.Year == jahr)
            {
                abschreibung = AbschreibungImAbgangsjahr(geplant, datum);
                abgang = beginn + zugang - abschreibung;
                _abgang = new AbgangErgebnis(datum, abschreibung, abgang);
            }

            Buchwert = beginn + zugang - abschreibung - abgang;
            _kumuliert += abschreibung;
            _jahre.Add(new AbschreibungsJahr(jahr, beginn, zugang, abschreibung, abgang, Buchwert, _kumuliert, rekonstruiert));
        }

        /// <summary>
        /// Continues from the book value given for the cut-off. Should the reconstruction have ended
        /// earlier while something is still left, the years up to the cut-off are filled with zero.
        /// </summary>
        public void Uebernehmen(Anfangsbestand bestand)
        {
            if (bestand.Buchwert > 0m)
            {
                for (var jahr = _jahre[^1].Jahr + 1; jahr <= bestand.Jahr; jahr++)
                {
                    _jahre.Add(new AbschreibungsJahr(jahr, 0m, 0m, 0m, 0m, 0m, _kumuliert, true));
                }
            }

            Buchwert = bestand.Buchwert;
            _kumuliert = input.Anschaffungskosten - bestand.Buchwert;
        }

        /// <summary>The Abgang; when it comes after the last year of the plan, nothing is depreciated or left in its year.</summary>
        public AbgangErgebnis? AbgangErgebnis() =>
            _abgang ?? (input.Abgangsdatum is { } datum ? new AbgangErgebnis(datum, 0m, 0m) : null);

        private decimal AbschreibungImAbgangsjahr(decimal geplant, DateOnly datum)
        {
            var jahresbeginn = new DateOnly(datum.Year, 1, 1);
            var nutzungVon = input.Inbetriebnahme > jahresbeginn ? input.Inbetriebnahme : jahresbeginn;
            return regeln.Abgang switch
            {
                AbgangsAbschreibung.Halbjahresregel => regeln.Halbjahresregel.NurHalbeJahresabschreibung(nutzungVon, datum)
                    ? Math.Min(MoneyRounding.ToCents(jahresbetrag / 2), geplant)
                    : geplant,
                AbgangsAbschreibung.VolleJahresabschreibung => geplant,
                AbgangsAbschreibung.Monatsgenau => Math.Min(MoneyRounding.ToCents(jahresbetrag * (datum.Month - nutzungVon.Month + 1) / 12), geplant),
                _ => throw new InvalidOperationException($"Unknown rule for the year of an Abgang: {regeln.Abgang}."),
            };
        }
    }
}
