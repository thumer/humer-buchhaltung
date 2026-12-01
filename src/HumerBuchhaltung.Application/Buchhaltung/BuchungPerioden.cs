using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// The one place that says which Voranmeldungszeitraum a Buchung of a Mandant belongs to and
/// whether that period is reported. The Buchungsliste, the lock on reported periods and the UVA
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
    /// Whether the Mandant may not deduct the Vorsteuer of this Buchung: the Steuerprofil on the day of payment (before
    /// payment the Leistungsdatum, else the Belegdatum) is that of a Kleinunternehmer or of no Unternehmer. The same day and
    /// rule as the Einnahmen-Ausgaben-Rechnung (<see cref="Domain.Auswertung.EinnahmenAusgabenPosition.From(Buchung, IReadOnlyList{Steuerprofil})"/>),
    /// so that a Vorsteuer is either deducted in the UVA or part of the expense, never both and never neither.
    /// </summary>
    public bool OhneVorsteuerabzug(Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return Steuerprofil.ValidOn(_profile, buchung.Zahlungsdatum ?? buchung.Leistungsdatum ?? buchung.Belegdatum)?.Umsatzsteuer
            is UmsatzsteuerStatus.Kleinunternehmer or UmsatzsteuerStatus.KeinUnternehmer;
    }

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
    /// figure. „Gemeldetes bleibt stehen“ then has nothing to protect: a report does not contain it, so it neither locks it
    /// nor marks it as reported, and it may be entered, changed or taken back in a period that is reported – the figures of
    /// that report stay exactly as they were. The annual declaration (Festgeschrieben) still locks it like every Buchung.
    /// A key unknown in the year counts as touching the UVA.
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
    /// The Stichtag of a Buchung as it counts or will count: for a stored Buchung its own (<see cref="Stichtag(Buchung)"/>);
    /// for a Vorschlag the one confirming it now would give, with the open period an Ausgabe of a reported period catches
    /// its Vorsteuer up in (<see cref="Einordnen"/>). So the Eingang, the form and the UVA say what confirming will do.
    /// </summary>
    public BuchungStichtag StichtagWieBestaetigt(Buchung buchung)
    {
        var stichtag = Stichtag(buchung);
        return buchung.Status == BuchungStatus.Vorschlag && Einordnen(stichtag, [.. buchung.Positionen.Select(position => position.ToData())]).NachholenIn is { } zeitraum
            ? stichtag with { NachgeholtAb = zeitraum.Von }
            : stichtag;
    }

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
    /// A reported period locks what lies in it.
    /// </summary>
    public UvaMeldung? GemeldetIn(BuchungStichtag stichtag)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        return stichtag.Vorlaeufig || stichtag.OhneUva ? null : ErstmeldungAm(stichtag.PeriodenTag);
    }

    /// <summary>The Voranmeldungszeitraum of the Mandant a day falls into; null for a day without UVA.</summary>
    public Voranmeldungszeitraum? ZeitraumOf(DateOnly day) => ZeitraeumeOf(day.Year).FirstOrDefault(zeitraum => zeitraum.Contains(day));

    /// <summary>
    /// Where a Buchung with this Stichtag (its own dates, nothing caught up yet) goes in the UVA.
    /// <list type="bullet">
    /// <item>Its period is open, or it belongs to none yet: there, nothing to say.</item>
    /// <item>It feeds no Kennzahl at all (<see cref="BuchungStichtag.OhneUva"/>): no report contains it, nothing to say.</item>
    /// <item>Its period is reported and its positions feed only Vorsteuer, in total at least zero
    /// (<see cref="Jahresregelwerk.KannVorsteuerNachholen"/> – decided by what the positions feed, not by the Art): its
    /// Vorsteuer is caught up („nachgeholt“) in the first unreported period of the same calendar year after its own
    /// (<see cref="Einordnung.NachholenIn"/>). A period already chosen (<paramref name="bisherNachgeholtAb"/>) stays while it
    /// is still open, so a change of the Buchung does not move it. The choice does not depend on today.</item>
    /// <item>Otherwise – an Einnahme, a credit note that reduces the Vorsteuer, an innergemeinschaftlicher Erwerb (it creates
    /// tax), or a year without an unreported period after it: it goes into the reported period only as a Nachtrag with a
    /// Berichtigung (<see cref="Einordnung.NurNachtrag"/>).</item>
    /// </list>
    /// Assumption for the Steuerberater: a Vorsteuer whose invoice and payment lie in a reported period may be claimed in a
    /// later period of the same year instead of correcting the report (as far as known accepted practice, § 12 UStG
    /// together with the annual declaration settling the year); an Umsatzsteuer may not be shifted that way.
    /// </summary>
    public Einordnung Einordnen(BuchungStichtag stichtag, IReadOnlyList<BuchungPositionData?> positionen, DateOnly? bisherNachgeholtAb = null)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        ArgumentNullException.ThrowIfNull(positionen);
        if (stichtag.Vorlaeufig || stichtag.OhneUva || ErstmeldungAm(stichtag.Tag) is not { } gemeldet)
        {
            return new Einordnung(null, null);
        }

        // While no position has a key yet (the form while typing), what the positions feed is not known: nothing decided.
        var uvaPositionen = UvaPositionen(positionen);
        if (uvaPositionen.Count == 0)
        {
            return new Einordnung(gemeldet, null, Offen: true);
        }

        if (!Regelwerke.Exists(stichtag.Tag.Year) || !Regelwerke.ForJahr(stichtag.Tag.Year).KannVorsteuerNachholen(uvaPositionen))
        {
            return new Einordnung(gemeldet, null);
        }

        var offen = ZeitraeumeOf(stichtag.Tag.Year).Where(zeitraum => zeitraum.Von > stichtag.Tag && KetteOf(zeitraum).Count == 0).ToList();
        var nachholen = offen.FirstOrDefault(zeitraum => zeitraum.Von == bisherNachgeholtAb) ?? offen.FirstOrDefault();
        return new Einordnung(gemeldet, nachholen);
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
/// reported; <see cref="NachholenIn"/> the open period its Vorsteuer is caught up in instead. <see cref="Offen"/>: no position
/// has a Steuerschlüssel yet, so whether it can be caught up is not decided.
/// </summary>
public sealed record Einordnung(UvaMeldung? Gemeldet, Voranmeldungszeitraum? NachholenIn, bool Offen = false)
{
    /// <summary>Its period is reported and nothing can be caught up: it goes there only as a Nachtrag.</summary>
    public bool NurNachtrag => Gemeldet is not null && NachholenIn is null && !Offen;
}
