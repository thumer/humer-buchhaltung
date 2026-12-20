using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// The one place that says which Voranmeldungszeitraum a Buchung of a Mandant belongs to and
/// whether that period is reported. The Buchungsliste, the comparison with reported periods and the UVA
/// all ask here, so that they never disagree. Built from the Steuerprofile and the UVA reports of
/// the Mandant; the rules themselves are those of the rule set (<see cref="Periodenzuordnung"/>,
/// <see cref="Voranmeldungszeitraum"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Versteuerungsart</b>: the one of the Steuerprofil valid on the Leistungsdatum of the Buchung
/// (the Belegdatum when there is none). A change of the profile therefore applies to what is
/// rendered from that day on, while what was rendered before keeps the old way: after a change from
/// Ist- to Sollbesteuerung an older service paid later still counts with its payment, after a
/// change from Soll to Ist an older service is not taxed a second time with its payment
/// (§ 17 Abs. 4 UStG as far as known – Steuerberater: confirm). A Storno brings its own dates.
/// </para>
/// <para>
/// <b>Monthly or quarterly</b>: the Steuerprofil valid on the first day of the quarter decides for
/// the whole quarter; a profile without UVA gives no periods. A quarter that was reported keeps the
/// kind of period it was reported with, whatever the profile says later.
/// </para>
/// </remarks>
public sealed class BuchungPerioden
{
    private readonly List<Steuerprofil> _profile;
    private readonly List<UvaMeldung> _meldungen;

    public BuchungPerioden(IEnumerable<Steuerprofil> profile, IEnumerable<UvaMeldung> meldungen)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(meldungen);
        _profile = [.. profile];
        _meldungen = [.. meldungen];
    }

    /// <summary>Every report of the Mandant known here, first reports and Berichtigungen.</summary>
    public IReadOnlyList<UvaMeldung> Meldungen => _meldungen;

    /// <summary>The Versteuerungsart that decides the period of a Buchung with these dates.</summary>
    public Versteuerungsart VersteuerungsartFor(DateOnly belegdatum, DateOnly? leistungsdatum) =>
        Steuerprofil.VersteuerungsartOn(_profile, leistungsdatum ?? belegdatum);

    /// <summary>
    /// Whether the Mandant may not deduct the Vorsteuer of this Buchung, by the one rule of the Fachkern
    /// (<see cref="Domain.Auswertung.VorsteuerabzugRegel.OhneAbzug"/>) that the Einnahmen-Ausgaben-Rechnung follows too.
    /// </summary>
    public bool OhneVorsteuerabzug(Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return OhneVorsteuerabzug(buchung.Belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum);
    }

    /// <summary>The same for a Buchung being typed, from its dates.</summary>
    public bool OhneVorsteuerabzug(DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum) =>
        Domain.Auswertung.VorsteuerabzugRegel.OhneAbzug(_profile, belegdatum, leistungsdatum, zahlungsdatum);

    /// <summary>The Umsatzsteuer status valid on <paramref name="day"/>; null without a Steuerprofil then.</summary>
    public UmsatzsteuerStatus? UmsatzsteuerStatusOn(DateOnly day) => Steuerprofil.ValidOn(_profile, day)?.Umsatzsteuer;

    /// <summary>The Versteuerungsart valid on <paramref name="day"/>, for what a screen says about the books in general.</summary>
    public Versteuerungsart VersteuerungsartOn(DateOnly day) => Steuerprofil.VersteuerungsartOn(_profile, day);

    /// <param name="steuerschluessel">The keys of the positions, when known: an innergemeinschaftlicher Erwerb among them has its own tax point.</param>
    public BuchungStichtag Stichtag(BuchungArt art, DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum, IEnumerable<string?>? steuerschluessel = null) =>
        BuchungStichtag.Of(VersteuerungsartFor(belegdatum, leistungsdatum), art, belegdatum, leistungsdatum, zahlungsdatum, IstErwerb(steuerschluessel, belegdatum));

    /// <summary>
    /// Whether a position is an innergemeinschaftlicher Erwerb (<see cref="Steuerschluessel.IsInnergemeinschaftlicherErwerb"/>),
    /// read in the rule set of the Belegdatum's year (the year the tax point lies in or before), else of any year that knows the key.
    /// </summary>
    public static bool IstErwerb(IEnumerable<string?>? steuerschluessel, DateOnly belegdatum)
    {
        if (steuerschluessel is null)
        {
            return false;
        }

        var jahre = new[] { belegdatum.Year }.Concat(Regelwerke.Jahre.Where(jahr => jahr != belegdatum.Year)).Where(Regelwerke.Exists).ToList();
        return steuerschluessel.OfType<string>().Any(code =>
            jahre.Select(Regelwerke.ForJahr).FirstOrDefault(regelwerk => regelwerk.TryGetSteuerschluessel(code, out _)) is { } regelwerk
            && regelwerk.GetSteuerschluessel(code).IsInnergemeinschaftlicherErwerb);
    }

    /// <summary>
    /// The Stichtag of a stored Buchung, with the period its Vorsteuer was caught up in, if any, and whether it touches the
    /// UVA at all. Both depend on the keys of its Positionen (an innergemeinschaftlicher Erwerb has its own tax point), so
    /// the Positionen must be loaded: every Buchung has at least one, and a Buchung read without them
    /// (<c>IgnoreAutoIncludes</c>) is refused instead of silently answering with the ordinary rule.
    /// </summary>
    /// <exception cref="InvalidOperationException">The Positionen of the Buchung are not loaded.</exception>
    public BuchungStichtag Stichtag(Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        if (buchung.Positionen.Count == 0)
        {
            throw new InvalidOperationException("The Stichtag of a Buchung depends on the keys of its Positionen; read it with them (without IgnoreAutoIncludes).");
        }

        var stichtag = BuchungStichtag.Of(VersteuerungsartFor(buchung.Belegdatum, buchung.Leistungsdatum), buchung, IstErwerb(buchung.Positionen.Select(position => position.Steuerschluessel), buchung.Belegdatum));
        return stichtag with { OhneUva = BeruehrtKeineKennzahl(buchung.Positionen.Select(position => position.Steuerschluessel), stichtag.Tag.Year) };
    }

    /// <summary>
    /// The general rule for Buchungen outside the UVA: when every position has a Steuerschlüssel of the year that feeds no
    /// Kennzahl (the Eigenverbrauch without Umsatzsteuer, an Ausgabe without Vorsteuer), the Buchung is part of no reported
    /// figure: a report does not contain it and does not mark it as reported, and a change of it never shows as a difference
    /// to a report. A key unknown in the year counts as touching the UVA.
    /// </summary>
    public static bool BeruehrtKeineKennzahl(IEnumerable<string> steuerschluessel, int jahr)
    {
        ArgumentNullException.ThrowIfNull(steuerschluessel);
        if (!Regelwerke.Exists(jahr))
        {
            return false;
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var codes = steuerschluessel.ToList();
        return codes.Count > 0 && codes.All(code => regelwerk.TryGetSteuerschluessel(code, out var key) && key.UvaZuordnungen.Count == 0);
    }

    /// <summary>
    /// The Stichtag of a Buchung as it counts or will count once confirmed. Since nothing is caught up any more
    /// (docs/AENDERN-STATT-STORNO.md), a Vorschlag counts where its own dates say, like every Buchung: this is
    /// <see cref="Stichtag(Buchung)"/>. Kept as the one question the Eingang, the form and the UVA ask.
    /// </summary>
    public BuchungStichtag StichtagWieBestaetigt(Buchung buchung) => Stichtag(buchung);

    /// <summary>
    /// The first day the books of the Mandant cover in the UVA: the start of the first reported period, or the day the
    /// first confirmed Buchung counts in (<see cref="BuchungStichtag.PeriodenTag"/>), whichever is earlier; null when
    /// there is neither. Periods of past years that end before it were filed outside the application.
    /// </summary>
    /// <param name="stichtage">The Stichtage of confirmed Buchungen that may be the earliest; unpaid ones count nowhere.</param>
    public DateOnly? GefuehrtAb(IEnumerable<BuchungStichtag> stichtage)
    {
        ArgumentNullException.ThrowIfNull(stichtage);
        var tage = Erstmeldungen().Select(meldung => meldung.Von)
            .Concat(stichtage.Where(stichtag => !stichtag.Vorlaeufig).Select(stichtag => stichtag.PeriodenTag))
            .ToList();
        return tage.Count == 0 ? null : tage.Min();
    }

    /// <summary>
    /// A period of a past year that lies before the books of the application (<paramref name="gefuehrtAb"/>): its UVA was
    /// filed outside, so it is never open or due here. Every period of the current year counts as kept in the application,
    /// so that a new year's first periods are due even before anything is booked in them.
    /// </summary>
    public static bool VorDerAnwendung(Voranmeldungszeitraum zeitraum, DateOnly heute, DateOnly? gefuehrtAb)
    {
        ArgumentNullException.ThrowIfNull(zeitraum);
        return zeitraum.Jahr < heute.Year && (gefuehrtAb is not { } ab || zeitraum.Bis < ab);
    }

    /// <summary>
    /// The first report of the period the Buchung counts in (<see cref="BuchungStichtag.PeriodenTag"/>), or null while that
    /// period is open, the Buchung belongs to no period yet, or it touches no Kennzahl (<see cref="BeruehrtKeineKennzahl"/>).
    /// Information only: a reported period locks nothing; a change in it shows as a difference to the report.
    /// </summary>
    public UvaMeldung? GemeldetIn(BuchungStichtag stichtag)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        return stichtag.Vorlaeufig || stichtag.OhneUva ? null : ErstmeldungAm(stichtag.PeriodenTag);
    }

    /// <summary>
    /// What of a Buchung a UVA reads, as a short fingerprint: the period it counts in, its Art, and per position the
    /// Steuerschlüssel, the amounts and the private share. Stored when a report contains the Buchung
    /// (<see cref="Buchung.GemeldetStand"/>); a different fingerprint now means the Buchung differs from what was reported.
    /// A change of text, partner, Beleg or – under Sollbesteuerung – the day of payment leaves it as it is.
    /// </summary>
    public string Stand(Buchung buchung)
    {
        var stichtag = Stichtag(buchung);
        var zeitraum = stichtag.Vorlaeufig ? "-" : ZeitraumOf(stichtag.PeriodenTag)?.Kennung ?? "-";
        var text = new System.Text.StringBuilder();
        text.Append(zeitraum).Append('|').Append(buchung.Art);
        foreach (var position in buchung.Positionen)
        {
            text.Append('|').Append(position.Steuerschluessel)
                .Append(';').Append(position.Netto.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
                .Append(';').Append(position.Umsatzsteuer.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
                .Append(';').Append((position.PrivatanteilProzent ?? 0m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Whether the Mandant has any Steuerprofil; without one the kind of Mandant decides about the Gewinnermittlung.</summary>
    public bool HatSteuerprofil => _profile.Count > 0;

    /// <summary>
    /// Whether the Mandant determines a profit in <paramref name="jahr"/> (<see cref="Steuerprofil.GewinnermittlungImJahr"/>);
    /// <paramref name="betriebOhneSteuerprofil"/> answers for a Mandant without any profile (everything but a Privatperson).
    /// </summary>
    public bool GewinnermittlungImJahr(int jahr, bool betriebOhneSteuerprofil) =>
        Steuerprofil.GewinnermittlungImJahr(_profile, jahr) ?? betriebOhneSteuerprofil;

    /// <summary>
    /// Where a Buchung with these dates counts in the UVA and in the Einnahmen-Ausgaben-Rechnung, which day decided it and the
    /// sentence that says so (<see cref="Zaehlauskunft"/>), by the same rules as <see cref="Stichtag(BuchungArt, DateOnly, DateOnly?, DateOnly?, IEnumerable{string?}?)"/>.
    /// </summary>
    /// <param name="stichtag">The Stichtag of the Buchung: whether it touches no Kennzahl and where its Vorsteuer was caught up.</param>
    /// <param name="steuerschluessel">The keys of its positions: an innergemeinschaftlicher Erwerb has its own tax point.</param>
    public Zaehlauskunft Zaehlt(
        BuchungArt art,
        DateOnly belegdatum,
        DateOnly? leistungsdatum,
        DateOnly? zahlungsdatum,
        BuchungStichtag stichtag,
        IEnumerable<string?>? steuerschluessel,
        ZaehlUmstaende umstaende)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        ArgumentNullException.ThrowIfNull(umstaende);
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        var daten = new Vorgangsdaten(kind, belegdatum, leistungsdatum, zahlungsdatum, IstErwerb(steuerschluessel, belegdatum));
        return Zaehlauskunft.Bestimmen(new ZaehlGrundlagen(
            VersteuerungsartFor(belegdatum, leistungsdatum),
            daten,
            ZeitraumOf,
            jahr => GewinnermittlungImJahr(jahr, umstaende.BetriebOhneSteuerprofil))
        {
            OhneKennzahl = stichtag.OhneUva,
            NachgeholtAb = stichtag.NachgeholtAb,
            ZugeordnetesJahr = umstaende.ZugeordnetesJahr,
            Storno = umstaende.Storno,
            AlleWiederkehrend = umstaende.AlleWiederkehrend,
            BewusstImZahlungsjahr = umstaende.BewusstImZahlungsjahr,
            JahrEntscheidbar = umstaende.JahrEntscheidbar ?? (_ => true),
        });
    }

    /// <summary>The Voranmeldungszeitraum of the Mandant a day falls into; null for a day without UVA.</summary>
    public Voranmeldungszeitraum? ZeitraumOf(DateOnly day) => ZeitraeumeOf(day.Year).FirstOrDefault(zeitraum => zeitraum.Contains(day));

    /// <summary>
    /// Where a Buchung with this Stichtag (its own dates) goes in the UVA: always into the period its dates say
    /// (docs/AENDERN-STATT-STORNO.md). <see cref="Einordnung.Gemeldet"/> says, for information, that this period is reported
    /// already – the Buchung then shows as a difference to that report until a Berichtigung contains it.
    /// <para>
    /// Nothing new is caught up („nachgeholt“) in a later period any more. Only an Ausgabe that was caught up under the earlier
    /// rules (<paramref name="bisherNachgeholtAb"/>, passed by the caller only while the change leaves its own period as it
    /// is) keeps counting there, as long as its positions still feed only Vorsteuer, in total at least zero
    /// (<see cref="Jahresregelwerk.KannVorsteuerNachholen"/>), and that period still lies after its own in the same year –
    /// so its figures and those of the reports that contain it stay as they are.
    /// </para>
    /// </summary>
    public Einordnung Einordnen(BuchungStichtag stichtag, IReadOnlyList<BuchungPositionData?> positionen, DateOnly? bisherNachgeholtAb = null)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        ArgumentNullException.ThrowIfNull(positionen);
        if (stichtag.Vorlaeufig || stichtag.OhneUva || ErstmeldungAm(stichtag.Tag) is not { } gemeldet)
        {
            return new Einordnung(null, null);
        }

        if (bisherNachgeholtAb is not { } bisher || bisher <= stichtag.Tag || bisher.Year != stichtag.Tag.Year)
        {
            return new Einordnung(gemeldet, null);
        }

        var uvaPositionen = UvaPositionen(positionen);
        if (uvaPositionen.Count == 0 || !Regelwerke.Exists(stichtag.Tag.Year) || !Regelwerke.ForJahr(stichtag.Tag.Year).KannVorsteuerNachholen(uvaPositionen))
        {
            return new Einordnung(gemeldet, null);
        }

        return new Einordnung(gemeldet, ZeitraeumeOf(stichtag.Tag.Year).FirstOrDefault(zeitraum => zeitraum.Von == bisher));
    }

    /// <summary>The positions as the UVA reads them; incomplete ones (while typing) count with zero.</summary>
    private static List<UvaPosition> UvaPositionen(IEnumerable<BuchungPositionData?> positionen) =>
    [
        .. positionen.OfType<BuchungPositionData>().Where(position => !string.IsNullOrWhiteSpace(position.Steuerschluessel)).Select(position => new UvaPosition(
            Guid.NewGuid(),
            position.Steuerschluessel!.Trim(),
            position.Netto ?? 0m,
            position.Umsatzsteuer ?? 0m,
            position.PrivatanteilProzent ?? 0m)),
    ];

    private UvaMeldung? ErstmeldungAm(DateOnly day) => Erstmeldungen().FirstOrDefault(meldung => meldung.Von <= day && day <= meldung.Bis);

    /// <summary>The Voranmeldungszeiträume of a year in order; empty for a year without UVA.</summary>
    public IReadOnlyList<Voranmeldungszeitraum> ZeitraeumeOf(int jahr)
    {
        var zeitraeume = new List<Voranmeldungszeitraum>();
        for (var quartal = 1; quartal <= 4; quartal++)
        {
            var beginn = new DateOnly(jahr, ((quartal - 1) * 3) + 1, 1);
            var gemeldet = Erstmeldungen().Where(meldung => meldung.Von >= beginn && meldung.Bis < beginn.AddMonths(3)).ToList();
            var art = gemeldet.Count > 0
                ? (gemeldet[0].ZeitraumArt == MeldezeitraumArt.Quartal ? UvaZeitraum.Quartal : UvaZeitraum.Monat)
                : Steuerprofil.ValidOn(_profile, beginn)?.UvaZeitraum ?? UvaZeitraum.Keiner;
            switch (art)
            {
                case UvaZeitraum.Quartal:
                    zeitraeume.Add(Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Quartal, quartal));
                    break;
                case UvaZeitraum.Monat:
                    zeitraeume.AddRange(Enumerable.Range(beginn.Month, 3).Select(monat => Voranmeldungszeitraum.Create(jahr, UvaZeitraum.Monat, monat)));
                    break;
                default:
                    break;
            }
        }

        return zeitraeume;
    }

    /// <summary>The reports of one period, the first report followed by its Berichtigungen in order; empty while open.</summary>
    public IReadOnlyList<UvaMeldung> KetteOf(Voranmeldungszeitraum zeitraum)
    {
        ArgumentNullException.ThrowIfNull(zeitraum);
        var kette = new List<UvaMeldung>();
        var art = UvaVergleich.ArtOf(zeitraum);
        var current = Erstmeldungen().FirstOrDefault(meldung => meldung.Jahr == zeitraum.Jahr && meldung.ZeitraumArt == art && meldung.Periode == zeitraum.Nummer);
        while (current is not null && kette.Count <= _meldungen.Count)
        {
            kette.Add(current);
            var id = current.Id;
            current = _meldungen.FirstOrDefault(meldung => meldung.BerichtigtMeldungId == id);
        }

        return kette;
    }

    private IEnumerable<UvaMeldung> Erstmeldungen() => _meldungen.Where(meldung => !meldung.IsBerichtigung);
}

/// <summary>
/// Where a Buchung goes in the UVA by its own dates: <see cref="Gemeldet"/> is the report of its own period when that is
/// reported (information); <see cref="NachholenIn"/> the period an Ausgabe caught up under the earlier rules keeps counting in.
/// </summary>
public sealed record Einordnung(UvaMeldung? Gemeldet, Voranmeldungszeitraum? NachholenIn);

/// <summary>
/// What <see cref="BuchungPerioden.Zaehlt"/> needs beyond the dates: whether a Mandant without Steuerprofil runs a business,
/// the year a person assigned the Buchung to, whether it is a Storno, whether every Kategorie is regelmäßig wiederkehrend,
/// whether a person keeps it in the year of payment („bewusst so“ on the Prüfhinweis), and which years a person may still
/// decide about (not closed, with a rule set; null: every year).
/// </summary>
public sealed record ZaehlUmstaende(
    bool BetriebOhneSteuerprofil,
    int? ZugeordnetesJahr = null,
    bool Storno = false,
    bool AlleWiederkehrend = false,
    bool BewusstImZahlungsjahr = false,
    Func<int, bool>? JahrEntscheidbar = null);
