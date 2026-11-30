using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Fahrten;

/// <summary>
/// The Fahrtenliste of one year taken over into the books: one expense Buchung for the year's
/// Kilometergeld, and with it the figures and rates exactly as they were taken over.
/// </summary>
/// <remarks>
/// <para>
/// At most one per Mandant and year (the database refuses a second), so the year cannot be
/// booked twice. The record is never changed: the figures are a snapshot that stays readable
/// as taken over, even if the rule set of the year is corrected later.
/// </para>
/// <para>
/// While it exists, the trips of the year are not changed, added or deleted. Taking the
/// transfer back (deleting this record together with its Buchung) is possible only while the
/// Buchung can still be taken back, that is before its period is reported; afterwards a
/// correction is a process of its own (a Storno of the Buchung), never a silent change.
/// </para>
/// </remarks>
public sealed class FahrtenJahresuebernahme : IBuchhaltungsdaten
{
    private FahrtenJahresuebernahme()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>The expense Buchung that carries the year's Kilometergeld into the books.</summary>
    public Guid BuchungId { get; private set; }

    /// <summary>The person who took the year over and so confirmed the Buchung.</summary>
    public Guid UebernommenVon { get; private set; }

    public DateTimeOffset UebernommenAm { get; private set; }

    public int AnzahlFahrten { get; private set; }

    public decimal KmGefahren { get; private set; }

    /// <summary>Kilometres with Kilometergeld: <see cref="KmGefahren"/> up to the yearly limit.</summary>
    public decimal KmAngesetzt { get; private set; }

    /// <summary>The Kilometergeld of the year: the amount of the Buchung.</summary>
    public decimal Betrag { get; private set; }

    /// <summary>The part of <see cref="Betrag"/> the passengers added.</summary>
    public decimal MitfahrerZuschlag { get; private set; }

    /// <summary>The rates of the rule set the year was calculated with.</summary>
    public decimal RatePerKm { get; private set; }

    public decimal MitfahrerSurchargePerKm { get; private set; }

    public int MaxKmPerJahr { get; private set; }

    public string DisplayLabel => Belegnummer(Jahr);

    /// <summary>The Belegnummer of the Buchung, which also tells where it came from: „Fahrtenliste 2026“.</summary>
    public static string Belegnummer(int jahr) => string.Create(CultureInfo.InvariantCulture, $"Fahrtenliste {jahr}");

    /// <summary>Records that <paramref name="auswertung"/> went into the books as <paramref name="buchungId"/>.</summary>
    public static FahrtenJahresuebernahme Create(Guid id, Guid mandantId, FahrtenAuswertung auswertung, Guid buchungId, Confirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(auswertung);
        if (id == Guid.Empty || mandantId == Guid.Empty || buchungId == Guid.Empty)
        {
            throw new ArgumentException("A transfer needs its ID, its Mandant and its Buchung.", nameof(id));
        }

        if (confirmation.UserId == Guid.Empty)
        {
            throw new ArgumentException("A transfer names the person who made it.", nameof(confirmation));
        }

        if (auswertung.Summe.Anzahl == 0)
        {
            throw new ArgumentException("A year without trips has nothing to take over.", nameof(auswertung));
        }

        var summe = auswertung.Summe;
        return new FahrtenJahresuebernahme
        {
            Id = id,
            MandantId = mandantId,
            Jahr = auswertung.Jahr,
            BuchungId = buchungId,
            UebernommenVon = confirmation.UserId,
            UebernommenAm = confirmation.At,
            AnzahlFahrten = summe.Anzahl,
            KmGefahren = summe.KmGefahren,
            KmAngesetzt = summe.KmAngesetzt,
            Betrag = summe.Betrag,
            MitfahrerZuschlag = summe.MitfahrerZuschlag,
            RatePerKm = auswertung.Saetze.RatePerKm,
            MitfahrerSurchargePerKm = auswertung.Saetze.MitfahrerSurchargePerKm,
            MaxKmPerJahr = auswertung.Saetze.MaxKmPerJahr,
        };
    }

    /// <summary>The figures as taken over.</summary>
    public FahrtenSumme Summe => new(AnzahlFahrten, KmGefahren, KmAngesetzt, Betrag, MitfahrerZuschlag);
}
