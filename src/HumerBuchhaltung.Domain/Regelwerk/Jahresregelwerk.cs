using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The rules of one Veranlagungsjahr: Steuerschluessel, the UVA form, the lines of the
/// Einnahmen-Ausgaben-Rechnung, the kinds of cost that are not entered, Kilometergeld, the rules a
/// depreciation plan is calculated with, the limit for Geringwertige Wirtschaftsgüter and the Grundfreibetrag. Immutable;
/// the parts are checked against each other when it is built. Obtained through <see cref="Regelwerke.ForJahr"/>.
/// </summary>
/// <remarks>
/// The rule set refers to the arithmetic of the Anlagen, never the other way round: the plan
/// takes its <see cref="Abschreibungsregeln"/> as a parameter and knows nothing of years.
/// </remarks>
public sealed class Jahresregelwerk
{
    private readonly Dictionary<string, Steuerschluessel> _steuerschluessel;
    private readonly Dictionary<string, NichtAnsetzbareKostenart> _nichtAnsetzbar;

    public Jahresregelwerk(
        int jahr,
        IReadOnlyList<Steuerschluessel> steuerschluessel,
        UvaFormular uva,
        EinnahmenAusgabenGliederung gliederung,
        IReadOnlyList<NichtAnsetzbareKostenart> nichtAnsetzbareKostenarten,
        Kilometergeld kilometergeld,
        Abschreibungsregeln abschreibung,
        GeringwertigeWirtschaftsgueter geringwertigeWirtschaftsgueter,
        GrundfreibetragRegel grundfreibetrag,
        Rechnungsregeln rechnungen)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jahr, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jahr, 2100);
        ArgumentNullException.ThrowIfNull(steuerschluessel);
        ArgumentNullException.ThrowIfNull(uva);
        ArgumentNullException.ThrowIfNull(gliederung);
        ArgumentNullException.ThrowIfNull(nichtAnsetzbareKostenarten);
        ArgumentNullException.ThrowIfNull(kilometergeld);
        ArgumentNullException.ThrowIfNull(abschreibung);
        ArgumentNullException.ThrowIfNull(geringwertigeWirtschaftsgueter);
        ArgumentNullException.ThrowIfNull(grundfreibetrag);
        ArgumentNullException.ThrowIfNull(rechnungen);

        Jahr = jahr;
        Steuerschluessel = [.. steuerschluessel];
        Uva = uva;
        Gliederung = gliederung;
        NichtAnsetzbareKostenarten = [.. nichtAnsetzbareKostenarten];
        Kilometergeld = kilometergeld;
        Abschreibung = abschreibung;
        GeringwertigeWirtschaftsgueter = geringwertigeWirtschaftsgueter;
        Grundfreibetrag = grundfreibetrag;
        Rechnungen = rechnungen;

        _steuerschluessel = UniqueByCode(Steuerschluessel, key => key.Code, "Steuerschluessel", nameof(steuerschluessel));
        _nichtAnsetzbar = UniqueByCode(NichtAnsetzbareKostenarten, kostenart => kostenart.Code, "NichtAnsetzbareKostenart", nameof(nichtAnsetzbareKostenarten));
        foreach (var key in Steuerschluessel)
        {
            CheckZuordnungen(key);
            if (key.NurFuerZeile is { } zeile && (!gliederung.TryGet(zeile, out var line) || line.Kind != key.Kind))
            {
                throw new ArgumentException($"Steuerschluessel {key.Code} is reserved for line {zeile}, which the Gliederung {jahr} does not have for its kind.", nameof(steuerschluessel));
            }
        }
    }

    /// <summary>The Veranlagungsjahr these rules belong to.</summary>
    public int Jahr { get; }

    /// <summary>All keys of the year, Einnahmen first, in the order of the pickers.</summary>
    public IReadOnlyList<Steuerschluessel> Steuerschluessel { get; }

    /// <summary>The Kennzahlen of the U 30 in the order of the form.</summary>
    public UvaFormular Uva { get; }

    public EinnahmenAusgabenGliederung Gliederung { get; }

    /// <summary>The general kinds of cost that are not entered; a Mandant may add its own.</summary>
    public IReadOnlyList<NichtAnsetzbareKostenart> NichtAnsetzbareKostenarten { get; }

    public Kilometergeld Kilometergeld { get; }

    /// <summary>
    /// The rules every depreciation plan of this year is calculated with: the Halbjahresregel and what
    /// the year of an Abgang gets. The asset register of the year uses exactly these.
    /// </summary>
    public Abschreibungsregeln Abschreibung { get; }

    public GeringwertigeWirtschaftsgueter GeringwertigeWirtschaftsgueter { get; }

    /// <summary>The Grundfreibetrag of the Gewinnfreibetrag that the Einnahmen-Ausgaben-Rechnung of the year deducts.</summary>
    public GrundfreibetragRegel Grundfreibetrag { get; }

    /// <summary>
    /// The rules for outgoing invoices and the Kleinunternehmerregelung of the year. Required for every year: a rule set without
    /// them would refuse every invoice of its year as „kein Regelwerk“.
    /// </summary>
    public Rechnungsregeln Rechnungen { get; }

    /// <summary>
    /// The limits of the exemption of small self-employed persons from the GSVG pension and health insurance
    /// (§ 4 Abs. 1 Z 7 GSVG). Not a tax rule, but yearly like one; every year from 2025 carries it (a test checks that), else the
    /// application cannot watch the exemption in that year. 2024 has none: its turnover limit was the net limit of the old
    /// Kleinunternehmerregelung, which the application does not count (<see cref="Rechnungsregeln.Kleinunternehmer"/>).
    /// </summary>
    public Sozialversicherung.GsvgAusnahmegrenzen? GsvgAusnahme { get; init; }

    /// <summary>
    /// The rules of the Arbeitnehmerveranlagung of the year (form L 1): lines and Kennzahlen, Telearbeit, ergonomic furniture,
    /// the Veranlagungsfreibetrag, the Pflichtveranlagung and the deadlines. Every year carries them (a test checks that);
    /// <c>VeranlagungRechner</c> refuses a year without them.
    /// </summary>
    public Veranlagungsregeln? Veranlagung { get; init; }

    /// <summary>
    /// The values of this rule set that are carried forward unverified, because what applies to the year was not yet
    /// published when it was built; empty when every value is enacted and checked. The application says them where they
    /// matter (<see cref="VorlaeufigFuer"/>).
    /// </summary>
    public IReadOnlyList<VorlaeufigerPunkt> Vorlaeufig { get; init; } = [];

    /// <summary>Whether a value of the rule set is provisional.</summary>
    public bool IstVorlaeufig => Vorlaeufig.Count > 0;

    /// <summary>The provisional points of one part of the application, in order.</summary>
    public IReadOnlyList<VorlaeufigerPunkt> VorlaeufigFuer(RegelwerkBereich bereich) => [.. Vorlaeufig.Where(punkt => punkt.Bereich == bereich)];

    public bool TryGetSteuerschluessel(string code, out Steuerschluessel steuerschluessel)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _steuerschluessel.TryGetValue(code, out steuerschluessel!);
    }

    /// <summary>The key with this code; a code unknown in this year is an error, never a fallback.</summary>
    public Steuerschluessel GetSteuerschluessel(string code) =>
        TryGetSteuerschluessel(code, out var key)
            ? key
            : throw new KeyNotFoundException($"The Regelwerk {Jahr} has no Steuerschluessel '{code}'.");

    /// <summary>The keys for Einnahmen or for Ausgaben, in the order of the pickers.</summary>
    public IReadOnlyList<Steuerschluessel> SteuerschluesselFor(KategorieKind kind) =>
        [.. Steuerschluessel.Where(key => key.Kind == kind)];

    /// <summary>
    /// Whether the positions of a Buchung whose own Voranmeldungszeitraum is reported may count in a later period instead
    /// („nachgeholt“), decided by what they feed, not by the Art or the names of the keys: only Vorsteuer (every other
    /// Kennzahl they touch – a Bemessungsgrundlage, an Umsatzsteuer, the Erwerbsteuer of an innergemeinschaftlicher Erwerb –
    /// belongs to the period of its own day and goes there only with a Berichtigung), and in total a Vorsteuer of at least
    /// zero: a credit note that reduces the Vorsteuer is money owed to the tax office and is not postponed. Positions that
    /// feed nothing do not count. False when a position cannot be calculated with this year's keys.
    /// </summary>
    public bool KannVorsteuerNachholen(IEnumerable<UvaPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        UvaAuswertung auswertung;
        try
        {
            auswertung = CalculateUva(positions);
        }
        catch (Exception exception) when (exception is ArgumentException or KeyNotFoundException)
        {
            return false;
        }

        var andere = auswertung.Kennzahlen.Where(wert => wert.Kennzahl.Role is not (UvaKennzahlRole.Vorsteuer or UvaKennzahlRole.Ergebnis));
        if (andere.Any(wert => wert.Posten.Count > 0 || wert.SteuerPosten.Count > 0))
        {
            return false;
        }

        var vorsteuer = auswertung.Kennzahlen.Where(wert => wert.Kennzahl.Role == UvaKennzahlRole.Vorsteuer).ToList();
        return vorsteuer.Any(wert => wert.Posten.Count > 0) && vorsteuer.Sum(wert => wert.Amount) >= 0m;
    }

    /// <summary>
    /// Whether a Storno in this year can mirror a position booked with <paramref name="key"/> of another year: every
    /// Kennzahl the key feeds exists in this year's form.
    /// </summary>
    public bool KannStornoAbbilden(Steuerschluessel key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.UvaZuordnungen.All(zuordnung => Uva.TryGet(zuordnung.Kennzahl, out _));
    }

    public bool TryGetNichtAnsetzbareKostenart(string code, out NichtAnsetzbareKostenart kostenart)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _nichtAnsetzbar.TryGetValue(code, out kostenart!);
    }

    /// <summary>
    /// The figures of the Umsatzsteuervoranmeldung from the positions of one Voranmeldungszeitraum of this year.
    /// Fails for a Steuerschluessel unknown in this year, a Privatanteil on an Einnahme or outside 0 to 100 %,
    /// and an Umsatzsteuer on a key without one.
    /// </summary>
    public UvaAuswertung CalculateUva(IEnumerable<UvaPosition> positions) => UvaCalculator.Calculate(this, positions);

    private void CheckZuordnungen(Steuerschluessel key)
    {
        foreach (var zuordnung in key.UvaZuordnungen)
        {
            if (!Uva.TryGet(zuordnung.Kennzahl, out var kennzahl))
            {
                throw new ArgumentException($"Steuerschluessel {key.Code} refers to Kennzahl {zuordnung.Kennzahl}, which the form {Jahr} does not have.");
            }

            if (!kennzahl.Accepts(zuordnung.Quelle))
            {
                throw new ArgumentException($"Steuerschluessel {key.Code} cannot put {zuordnung.Quelle} into Kennzahl {kennzahl.Nummer} ({kennzahl.Role}).");
            }

            if (zuordnung.Quelle == UvaQuelle.AbziehbareVorsteuer && key.Kind != KategorieKind.Ausgabe)
            {
                throw new ArgumentException($"Steuerschluessel {key.Code} is not for an Ausgabe and cannot carry Vorsteuer.");
            }

            if (zuordnung.Quelle is UvaQuelle.Erwerbsteuer or UvaQuelle.AbziehbareErwerbsteuer && !key.IsInnergemeinschaftlicherErwerb)
            {
                throw new ArgumentException($"Steuerschluessel {key.Code} is no innergemeinschaftlicher Erwerb and has no Erwerbsteuer.");
            }
        }

        if (key.UvaZuordnungen.Distinct().Count() != key.UvaZuordnungen.Count)
        {
            throw new ArgumentException($"Steuerschluessel {key.Code} names the same Kennzahl and amount twice; it would count twice.");
        }
    }

    private static Dictionary<string, T> UniqueByCode<T>(IReadOnlyList<T> items, Func<T, string> code, string what, string parameter)
    {
        var duplicate = items.GroupBy(code, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        return duplicate is null
            ? items.ToDictionary(code, StringComparer.Ordinal)
            : throw new ArgumentException($"{what} {duplicate.Key} appears more than once.", parameter);
    }
}
