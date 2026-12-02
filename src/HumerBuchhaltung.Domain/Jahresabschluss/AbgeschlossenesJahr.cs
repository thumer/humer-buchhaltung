using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Jahresabschluss;

/// <summary>
/// A Veranlagungsjahr of a Mandant that a person closed explicitly (S1-14, J-04): from then on nothing of that year
/// changes any more – no Buchung counts newly in it, none of it changes or goes, its Anlagen, Eigenverbrauch and trips
/// stay. It is the one answer to „is this year closed?“ for every part of the books.
/// </summary>
/// <remarks>
/// <para>
/// At most one per Mandant and year (the database refuses a second). The record is never changed or deleted (the change log
/// and a rule on saving keep it that way): there is no reopening. A mistake found later is corrected by the usual steps of
/// their own – a Storno or a new Buchung dated in the open year.
/// </para>
/// <para>
/// A year is closed from 1 January of the next year on; the day is handed in, never read from the system clock.
/// </para>
/// </remarks>
public sealed class AbgeschlossenesJahr : IBuchhaltungsdaten
{
    /// <summary>The Bundesabgabenordnung keeps books and Belege for seven years from the end of the year (§ 132 BAO).</summary>
    public const int AufbewahrungJahre = 7;

    private AbgeschlossenesJahr()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>The person who closed the year.</summary>
    public Guid AbgeschlossenVon { get; private set; }

    public DateTimeOffset AbgeschlossenAm { get; private set; }

    /// <summary>Optional, for example „Erklärungen am 12.03. abgegeben“.</summary>
    public string? Notiz { get; private set; }

    /// <summary>How many Buchungen were festgeschrieben with the closing.</summary>
    public int Festgeschrieben { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Jahresabschluss {Jahr}");

    /// <summary>The first day a year can be closed: 1 January of the next year.</summary>
    public static DateOnly FruehestensAm(int jahr) => new(jahr + 1, 1, 1);

    /// <summary>Whether the year is over on <paramref name="heute"/>, so that it can be closed.</summary>
    public static bool IstVorbei(int jahr, DateOnly heute) => heute >= FruehestensAm(jahr);

    /// <summary>The last day books and Belege of the year are kept at least: 31 December, seven years later (§ 132 BAO).</summary>
    public static DateOnly AufbewahrenBis(int jahr) => new(jahr + AufbewahrungJahre, 12, 31);

    /// <summary>
    /// The years a Buchung counts in: the year of the Einnahmen-Ausgaben-Rechnung (<paramref name="eaJahr"/>, null while
    /// unpaid) and the year of the Voranmeldungszeitraum (<paramref name="uvaJahr"/>, null when it is in none). A closed year
    /// among them locks the Buchung.
    /// </summary>
    public static IReadOnlyList<int> Jahre(int? eaJahr, int? uvaJahr) =>
        [.. new[] { eaJahr, uvaJahr }.OfType<int>().Distinct().Order()];

    /// <summary>
    /// The year in the Einnahmen-Ausgaben-Rechnung: the year assigned consciously (<see cref="Buchung.EaJahr"/>), else the
    /// year of payment; null while unpaid.
    /// </summary>
    public static int? EaJahrVon(int? zugeordnet, DateOnly? zahlungsdatum) => zugeordnet ?? zahlungsdatum?.Year;

    /// <summary>
    /// The year whose closing festschreibt a Buchung: the later of the years it counts in. A January payment assigned to the
    /// old year whose Umsatzsteuer counts in a period of the new year stays open until the new year is closed (its UVA is
    /// still to come); a December invoice reported in the old year but paid in the new one likewise. Null while unpaid: it
    /// counts in no Einnahmen-Ausgaben-Rechnung yet and stays open.
    /// </summary>
    public static int? FestgeschriebenMit(int? eaJahr, int? uvaJahr) =>
        eaJahr is { } ea ? Math.Max(ea, uvaJahr ?? ea) : null;

    /// <summary>
    /// The first closed year that a dated entry of the master data covers (a Steuerprofil, a distribution key): valid from
    /// <paramref name="ab"/> until the next entry starts (<paramref name="naechstesAb"/>, exclusive; null: open-ended). Adding,
    /// changing or deleting such an entry changes every year it covers; null when none of them is closed.
    /// </summary>
    public static int? ErstesBetroffenes(DateOnly ab, DateOnly? naechstesAb, IEnumerable<int> abgeschlossen)
    {
        ArgumentNullException.ThrowIfNull(abgeschlossen);
        return abgeschlossen
            .Where(jahr => ab <= new DateOnly(jahr, 12, 31) && (naechstesAb is not { } bis || bis > new DateOnly(jahr, 1, 1)))
            .Order()
            .Cast<int?>()
            .FirstOrDefault();
    }

    public static IReadOnlyList<FieldError> Validate(int jahr, string? notiz) =>
        new Checker().Year("jahr", jahr).Optional("notiz", notiz, Limits.Note).Errors;

    /// <summary>
    /// Records that the year is closed by the person of <paramref name="confirmation"/>, with <paramref name="festgeschrieben"/>
    /// Buchungen festgeschrieben in the same step.
    /// </summary>
    /// <exception cref="ArgumentException">An input is invalid, or the year is not over on <paramref name="heute"/>.</exception>
    public static AbgeschlossenesJahr Create(Guid id, Guid mandantId, int jahr, string? notiz, int festgeschrieben, Confirmation confirmation, DateOnly heute)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A closed year needs its ID and its Mandant.", nameof(id));
        }

        if (confirmation.UserId == Guid.Empty)
        {
            throw new ArgumentException("A year is closed by a person, who is named.", nameof(confirmation));
        }

        var errors = Validate(jahr, notiz);
        if (errors.Count > 0)
        {
            throw new ArgumentException($"The input is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check it with Validate first.", nameof(notiz));
        }

        if (!IstVorbei(jahr, heute))
        {
            throw new ArgumentException($"The year {jahr} is not over yet; it can be closed from {FruehestensAm(jahr):yyyy-MM-dd} on.", nameof(heute));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(festgeschrieben);
        return new AbgeschlossenesJahr
        {
            Id = id,
            MandantId = mandantId,
            Jahr = jahr,
            AbgeschlossenVon = confirmation.UserId,
            AbgeschlossenAm = confirmation.At,
            Notiz = Checker.Clean(notiz),
            Festgeschrieben = festgeschrieben,
        };
    }
}
