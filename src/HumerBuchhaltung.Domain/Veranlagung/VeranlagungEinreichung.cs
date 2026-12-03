using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>One line of the Veranlagung as it was submitted.</summary>
/// <param name="Zeile">The stable code of the <see cref="VeranlagungZeile"/>.</param>
/// <param name="Kennzahl">The Kennzahl of the line in the year, null when it has none.</param>
/// <param name="Einzutragen">What was to be entered in the Kennzahl.</param>
/// <param name="Anzusetzen">What the application expected to count.</param>
public sealed record VeranlagungEinreichungZeile(string Zeile, string? Kennzahl, decimal Einzutragen, decimal Anzusetzen);

/// <summary>
/// The Arbeitnehmerveranlagung of a year as a person submitted it in FinanzOnline: when, by whom, and the figures exactly as
/// the application calculated them then. The application submits nothing itself; a person marks the year as submitted.
/// </summary>
/// <remarks>
/// <para>
/// The figures are a snapshot (AGENTS.md, „Gemeldetes bleibt stehen“): they stay readable as they were, also when Buchungen,
/// Lohnzettel or rules change later; the year itself keeps being calculated, and the differences are shown. An Einreichung is
/// never changed or deleted. A corrected declaration is an Einreichung of its own that names the one it corrects
/// (<see cref="BerichtigtEinreichungId"/>).
/// </para>
/// <para>
/// One marked by mistake is taken back with a reason (<see cref="Zuruecknehmen"/>), once; it stays as it is and counts no more.
/// The valid Einreichung of a year is the end of its chain of corrections that are not taken back; there is at most one.
/// </para>
/// </remarks>
public sealed class VeranlagungEinreichung : IBuchhaltungsdaten
{
    /// <summary>More lines than the form has; a guard for the stored snapshot.</summary>
    public const int MaxZeilen = 50;

    private VeranlagungEinreichung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>The day it was submitted in FinanzOnline, as the person says.</summary>
    public DateOnly EingereichtAm { get; private set; }

    /// <summary>The person who marked the year as submitted.</summary>
    public Guid RecordedBy { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The lines as calculated then, in the order of the form.</summary>
    public IReadOnlyList<VeranlagungEinreichungZeile> Zeilen { get; private set; } = [];

    /// <summary>How many Lohnzettel the year had.</summary>
    public int LohnzettelAnzahl { get; private set; }

    /// <summary>Sum of Kennzahl 245 of the Lohnzettel.</summary>
    public decimal SteuerpflichtigeBezuege { get; private set; }

    /// <summary>Sum of Kennzahl 260 of the Lohnzettel.</summary>
    public decimal AnrechenbareLohnsteuer { get; private set; }

    /// <summary>The furniture carried forward into the next year; the next year starts from it.</summary>
    public decimal MobiliarVortragInsFolgejahr { get; private set; }

    /// <summary>Set on a correction: the Einreichung it corrects.</summary>
    public Guid? BerichtigtEinreichungId { get; private set; }

    /// <summary>When it was taken back, if it was; from then on it counts no more.</summary>
    public DateTimeOffset? ZurueckgenommenAm { get; private set; }

    public Guid? ZurueckgenommenVon { get; private set; }

    public string? ZuruecknahmeGrund { get; private set; }

    public bool IsBerichtigung => BerichtigtEinreichungId is not null;

    public bool IsZurueckgenommen => ZurueckgenommenAm is not null;

    public string DisplayLabel => IsBerichtigung
        ? string.Create(CultureInfo.InvariantCulture, $"Berichtigung Arbeitnehmerveranlagung {Jahr}")
        : string.Create(CultureInfo.InvariantCulture, $"Arbeitnehmerveranlagung {Jahr}");

    /// <summary>
    /// The day must lie after the year (a Veranlagung is submitted once the year is over) and not after
    /// <paramref name="heute"/>.
    /// </summary>
    public static IReadOnlyList<FieldError> Validate(int jahr, DateOnly? eingereichtAm, DateOnly heute)
    {
        var check = new Checker().Year("jahr", jahr).Day("datum", eingereichtAm, required: true);
        if (eingereichtAm is { } datum && (datum.Year <= jahr || datum > heute))
        {
            check.Add("datum", FieldErrorCode.OutOfRange);
        }

        return check.Errors;
    }

    /// <summary>Records the submission of <paramref name="jahr"/> with the figures calculated now.</summary>
    /// <param name="berichtigt">The Einreichung this one corrects; it must be of the same year.</param>
    public static VeranlagungEinreichung Create(
        Guid id,
        Guid mandantId,
        int jahr,
        DateOnly eingereichtAm,
        IReadOnlyList<VeranlagungEinreichungZeile> zeilen,
        LohnzettelSummen lohnzettel,
        decimal mobiliarVortragInsFolgejahr,
        VeranlagungEinreichung? berichtigt,
        Confirmation recorded)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        ArgumentNullException.ThrowIfNull(lohnzettel);
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("An Einreichung needs its ID and its Mandant.", nameof(id));
        }

        if (recorded.UserId == Guid.Empty)
        {
            throw new ArgumentException("A year is marked as submitted by a person, who is named.", nameof(recorded));
        }

        if (zeilen.Count > MaxZeilen || zeilen.Any(zeile => !VeranlagungZeilen.TryParse(zeile.Zeile, out _)))
        {
            throw new ArgumentException("The lines of an Einreichung are lines of the Veranlagung.", nameof(zeilen));
        }

        if (berichtigt is not null && (berichtigt.Jahr != jahr || berichtigt.MandantId != mandantId || berichtigt.IsZurueckgenommen))
        {
            throw new ArgumentException("A correction names an Einreichung of the same year that is not taken back.", nameof(berichtigt));
        }

        return new VeranlagungEinreichung
        {
            Id = id,
            MandantId = mandantId,
            Jahr = jahr,
            EingereichtAm = eingereichtAm,
            RecordedBy = recorded.UserId,
            RecordedAt = recorded.At,
            Zeilen = [.. zeilen],
            LohnzettelAnzahl = lohnzettel.Anzahl,
            SteuerpflichtigeBezuege = lohnzettel.SteuerpflichtigeBezuege,
            AnrechenbareLohnsteuer = lohnzettel.AnrechenbareLohnsteuer,
            MobiliarVortragInsFolgejahr = mobiliarVortragInsFolgejahr,
            BerichtigtEinreichungId = berichtigt?.Id,
        };
    }

    public static IReadOnlyList<FieldError> ValidateZuruecknahme(string? grund) =>
        new Checker().Required("grund", grund, Limits.Note).Errors;

    /// <summary>Takes the Einreichung back, for example one marked by mistake; the figures stay as they were.</summary>
    /// <exception cref="RuleViolationException">It was taken back already.</exception>
    public void Zuruecknehmen(string grund, Confirmation durch)
    {
        if (IsZurueckgenommen)
        {
            throw new RuleViolationException(RuleViolation.EinreichungZurueckgenommen, "The Einreichung was taken back already.");
        }

        var errors = ValidateZuruecknahme(grund);
        if (errors.Count > 0 || durch.UserId == Guid.Empty)
        {
            throw new ArgumentException("Taking an Einreichung back needs a reason and a person.", nameof(grund));
        }

        ZurueckgenommenAm = durch.At;
        ZurueckgenommenVon = durch.UserId;
        ZuruecknahmeGrund = Checker.Clean(grund);
    }

    /// <summary>
    /// The valid Einreichung among those of one year: the first not taken back, followed along its corrections that are not
    /// taken back; null when there is none.
    /// </summary>
    public static VeranlagungEinreichung? Gueltige(IEnumerable<VeranlagungEinreichung> einreichungen)
    {
        ArgumentNullException.ThrowIfNull(einreichungen);
        var offen = einreichungen.Where(einreichung => !einreichung.IsZurueckgenommen).ToList();
        var aktuell = offen.Where(einreichung => !einreichung.IsBerichtigung).OrderBy(einreichung => einreichung.RecordedAt).FirstOrDefault();
        var gesehen = new HashSet<Guid>();
        while (aktuell is not null && gesehen.Add(aktuell.Id))
        {
            var id = aktuell.Id;
            var weiter = offen.Where(einreichung => einreichung.BerichtigtEinreichungId == id).OrderBy(einreichung => einreichung.RecordedAt).FirstOrDefault();
            if (weiter is null)
            {
                return aktuell;
            }

            aktuell = weiter;
        }

        return aktuell;
    }
}
