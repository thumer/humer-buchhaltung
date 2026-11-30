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

    /// <summary>The Versteuerungsart valid on <paramref name="day"/>, for what a screen says about the books in general.</summary>
    public Versteuerungsart VersteuerungsartOn(DateOnly day) => Steuerprofil.VersteuerungsartOn(_profile, day);

    public BuchungStichtag Stichtag(BuchungArt art, DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum) =>
        BuchungStichtag.Of(VersteuerungsartFor(belegdatum, leistungsdatum), art, belegdatum, leistungsdatum, zahlungsdatum);

    public BuchungStichtag Stichtag(Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return Stichtag(buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum);
    }

    /// <summary>
    /// The first report of the period the Stichtag falls into, or null while that period is open
    /// or the Buchung belongs to no period yet. A reported period locks what lies in it.
    /// </summary>
    public UvaMeldung? GemeldetIn(BuchungStichtag stichtag)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        return stichtag.Vorlaeufig
            ? null
            : _meldungen.Where(meldung => !meldung.IsBerichtigung).FirstOrDefault(meldung => meldung.Von <= stichtag.Tag && stichtag.Tag <= meldung.Bis);
    }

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
