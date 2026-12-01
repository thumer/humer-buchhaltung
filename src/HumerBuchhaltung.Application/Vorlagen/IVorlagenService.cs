using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Vorlagen;

/// <summary>
/// A period for which a Vorlage expects a Buchung that is not there, in the shape the Start page and
/// the link „Buchung erfassen“ need.
/// </summary>
/// <param name="VorlageId">The Vorlage; with <paramref name="Leistungsdatum"/> it opens the Buchung form pre-filled.</param>
/// <param name="Bezeichnung">Name of the Vorlage, for example „Gutschrift Einspeisung Musterwiese“.</param>
/// <param name="Art">Einnahme or Ausgabe.</param>
/// <param name="GeschaeftspartnerId">The partner the Buchung is expected from or for.</param>
/// <param name="Rhythmus">Monthly, quarterly or yearly.</param>
/// <param name="Zeitraum">„Oktober 2026“, „3. Quartal 2026“ or „2026“.</param>
/// <param name="Von">First day of the period.</param>
/// <param name="Bis">Last day of the period.</param>
/// <param name="ErwartetBrutto">The gross amount the Vorlage expects.</param>
/// <param name="Leistungsdatum">The day to pre-fill as Leistungsdatum: the last day of the period, which puts the Buchung into it.</param>
public sealed record FehlendeVorlageBuchung(
    Guid VorlageId,
    string Bezeichnung,
    BuchungArt Art,
    Guid GeschaeftspartnerId,
    Rhythmus Rhythmus,
    string Zeitraum,
    DateOnly Von,
    DateOnly Bis,
    decimal ErwartetBrutto,
    DateOnly Leistungsdatum);

/// <summary>A Buchung prepared from a Vorlage for the form; nothing is stored.</summary>
/// <param name="Bezeichnung">Name of the Vorlage, for the hint above the form.</param>
/// <param name="Buchung">The input to start the form with; the Belegnummer is left to the person.</param>
/// <param name="Jahr">The year whose rule set split the gross amount.</param>
/// <param name="SteuerschluesselBekannt">False when that rule set lacks the Vorlage's key; then only the gross amount is filled in.</param>
public sealed record BuchungAusVorlageData(string Bezeichnung, BuchungData Buchung, int Jahr, bool SteuerschluesselBekannt);

/// <summary>
/// The Vorlagen of the Mandant open in the current request at work: which expected Buchungen are
/// missing, and a Buchung prepared from a Vorlage. The Vorlagen themselves are master data and are
/// listed and changed through <see cref="IStammdatenService"/>.
/// </summary>
public interface IVorlagenService
{
    /// <summary>
    /// The missing Buchungen of <paramref name="jahr"/> up to today, after the grace period
    /// (<see cref="VorlagenAbgleich"/>), ordered by period.
    /// </summary>
    Task<IReadOnlyList<FehlendeVorlageBuchung>> ListFehlendeAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>
    /// How many Buchungen the Vorlagen expect between <paramref name="von"/> and <paramref name="bis"/>, also
    /// in periods still running, and how many are there (<see cref="VorlagenAbgleich.Stand"/>), counted like
    /// <see cref="ListFehlendeAsync"/>: a Vorschlag waiting in the Eingang counts, a Storno and what it cancels do not.
    /// </summary>
    Task<VorlagenStand> StandAsync(DateOnly von, DateOnly bis, CancellationToken cancellationToken);

    /// <summary>
    /// The Buchung the Vorlage stands for, dated today, with <paramref name="leistungsdatum"/> (for a missing
    /// period its last day) and the expected gross amount unless <paramref name="brutto"/> is given.
    /// Not found for a Vorlage of another Mandant; invalid for an impossible date or amount.
    /// </summary>
    Task<StammdatenResult<BuchungAusVorlageData>> BuchungAusVorlageAsync(Guid vorlageId, DateOnly? leistungsdatum, decimal? brutto, CancellationToken cancellationToken);
}
