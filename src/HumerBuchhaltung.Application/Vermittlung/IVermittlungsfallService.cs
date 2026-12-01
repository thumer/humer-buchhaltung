using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Application.Vermittlung;

/// <summary>
/// The installer's credit note that settles a case: its Buchung, as the Buchungsliste names it, and whether it is paid.
/// <see cref="Storniert"/>: the Buchung was cancelled since; it settles nothing any more and the case is open again (the screen
/// says so; the next change or settlement of the case lets go of it).
/// </summary>
public sealed record GutschriftVerweis(Guid BuchungId, string Belegnummer, DateOnly Belegdatum, DateOnly? Zahlungsdatum, bool Storniert = false);

/// <summary>
/// A Vermittlungsfall as the screens read it. <see cref="Provision"/> is what an invoice takes (set by hand or calculated),
/// <see cref="ProvisionBerechnet"/> the calculation beside it. <see cref="Rechnung"/> is the issued invoice that settles the
/// case, <see cref="Entwuerfe"/> the drafts that name it, <see cref="Gutschrift"/> the installer's credit note instead.
/// <see cref="Abrechenbar"/>: the case can go on an invoice now (order with commission and Auftraggeber, nothing settles it; a
/// cancelled credit note settles nothing) – the one notion for the screens; it waits for „Abrechnen“ when, besides, no draft
/// names it (<see cref="Entwuerfe"/> empty), as the start page counts.
/// </summary>
public sealed record VermittlungsfallView(
    Guid Id,
    string Bezeichnung,
    string? Endkunde,
    string? EndkundeOrt,
    Guid? AuftraggeberId,
    string? AuftraggeberName,
    string? Auftragsnummer,
    DateOnly? Auftragsdatum,
    decimal? Auftragssumme,
    decimal? ProvisionssatzProzent,
    decimal? ProvisionBerechnet,
    decimal? Provision,
    bool ProvisionUeberschrieben,
    VermittlungsfallStand Stand,
    VermittlungsfallStatus Status,
    string? Notiz,
    RechnungVerweis? Rechnung,
    IReadOnlyList<RechnungVerweis> Entwuerfe,
    GutschriftVerweis? Gutschrift,
    int Version,
    bool Abrechenbar = false);

/// <summary>A case as a person enters or changes it; <see cref="Version"/> is required for a change.</summary>
public sealed record VermittlungsfallEingabe(
    string? Bezeichnung,
    string? Endkunde,
    string? EndkundeOrt,
    Guid? AuftraggeberId,
    string? Auftragsnummer,
    DateOnly? Auftragsdatum,
    decimal? Auftragssumme,
    decimal? ProvisionssatzProzent,
    decimal? ProvisionBetrag,
    VermittlungsfallStand? Stand,
    string? Notiz,
    int? Version = null)
{
    public VermittlungsfallData ToData() =>
        new(Bezeichnung, Endkunde, EndkundeOrt, AuftraggeberId, Auftragsnummer, Auftragsdatum, Auftragssumme, ProvisionssatzProzent, ProvisionBetrag, Stand, Notiz);
}

/// <summary>The commission calculator: order sum and rate, optionally an amount set by hand.</summary>
public sealed record ProvisionFrage(decimal? Auftragssumme, decimal? ProvisionssatzProzent, decimal? ProvisionBetrag);

/// <summary>
/// A Buchung that can settle cases as the installer's credit note: a confirmed Einnahme of the Auftraggeber, neither a Storno
/// nor cancelled nor the Buchung of an own invoice. <see cref="Brutto"/> is the sum of its positions; <see cref="Faelle"/>
/// counts the cases it settles already.
/// </summary>
public sealed record GutschriftKandidat(Guid BuchungId, string Belegnummer, DateOnly Belegdatum, DateOnly? Zahlungsdatum, decimal Brutto, string? Text, int Faelle);

/// <summary>
/// The credit notes offered for a choice, newest first (Belegdatum, then when entered), at most
/// <c>VermittlungsfallService.MaxGutschriften</c>; <see cref="Weitere"/>: there are older ones beyond (the screen says so and
/// points to the Buchungsliste).
/// </summary>
public sealed record GutschriftKandidaten(IReadOnlyList<GutschriftKandidat> Kandidaten, bool Weitere);

/// <summary>Whether the Mandant has any Vermittlungsfall, for the menu; nothing of a case travels with it.</summary>
public sealed record VermittlungsfaelleVorhanden(bool Vorhanden);

/// <summary>How many cases stand in one status and their commission added up.</summary>
public sealed record VermittlungsfallSumme(int Anzahl, decimal Provision);

/// <summary>
/// The figures above the list of cases, by status as the list computes it: a case freed by a cancelled credit note counts
/// under <see cref="AuftragErteilt"/> again.
/// </summary>
public sealed record VermittlungsfaelleSummen(
    VermittlungsfallSumme Beraten,
    VermittlungsfallSumme AuftragErteilt,
    VermittlungsfallSumme Abgerechnet,
    VermittlungsfallSumme Bezahlt);

/// <summary>Assigning the installer's credit note (a confirmed Einnahme-Buchung) to one or several cases instead of an own invoice.</summary>
public sealed record GutschriftZuordnung(Guid? BuchungId, IReadOnlyList<Guid>? FallIds);

public enum VermittlungsfallFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="VermittlungsfallResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>Someone else changed the case since it was read.</summary>
    Stale,

    /// <summary>The case is settled by an invoice or a credit note; only its note changes, and it is not deleted.</summary>
    Abgerechnet,

    /// <summary>A draft names the case, so it is not deleted.</summary>
    InUse,

    /// <summary>No credit note is assigned; there is nothing to take off.</summary>
    KeineGutschrift,
}

public sealed record VermittlungsfallResult<T>(T? Value, VermittlungsfallFailure? Failure, IReadOnlyList<FieldError> Errors)
    where T : class
{
    public static VermittlungsfallResult<T> Ok(T value) => new(value, null, []);

    public static VermittlungsfallResult<T> Failed(VermittlungsfallFailure failure) => new(null, failure, []);

    public static VermittlungsfallResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, VermittlungsfallFailure.Invalid, errors);
}

/// <summary>
/// The Vermittlungsfälle of the Mandant open in the current request (requirements H-07, H-08, H-10, H-11): entered and
/// changed by a person up to the order, settled by an invoice (<see cref="IRechnungService"/>) or by the installer's credit
/// note. End customers are personal data of third parties: they never go into logs or addresses.
/// </summary>
public interface IVermittlungsfallService
{
    /// <summary>
    /// The cases, newest first; optionally only those of one status or one Auftraggeber, and with <paramref name="ohneEntwurf"/>
    /// only those no draft names (for the picker of a draft: a case stands in one draft at a time).
    /// </summary>
    Task<IReadOnlyList<VermittlungsfallView>> ListAsync(VermittlungsfallStatus? status, Guid? auftraggeberId, bool ohneEntwurf, CancellationToken cancellationToken);

    /// <summary>The cases counted per status, with their commission added up (a case without commission adds nothing).</summary>
    Task<VermittlungsfaelleSummen> SummenAsync(CancellationToken cancellationToken);

    Task<VermittlungsfallView?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<VermittlungsfallResult<VermittlungsfallView>> CreateAsync(VermittlungsfallEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Once settled only the note changes.</summary>
    Task<VermittlungsfallResult<VermittlungsfallView>> UpdateAsync(Guid id, VermittlungsfallEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Only a case that nothing settles and no draft names.</summary>
    Task<VermittlungsfallResult<VermittlungsfallView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>The commission for an order sum and a rate, or the amount set by hand beside it; nothing is stored.</summary>
    VermittlungsfallResult<ProvisionErgebnis> Provision(ProvisionFrage frage);

    /// <summary>The Buchungen that can settle cases of <paramref name="auftraggeberId"/> as its credit note, the newest first.</summary>
    Task<GutschriftKandidaten> GutschriftenAsync(Guid auftraggeberId, CancellationToken cancellationToken);

    /// <summary>Whether the Mandant has any case at all.</summary>
    Task<bool> VorhandenAsync(CancellationToken cancellationToken);

    /// <summary>Settles the cases with the installer's credit note; all of them or none.</summary>
    Task<VermittlungsfallResult<IReadOnlyList<VermittlungsfallView>>> GutschriftZuordnenAsync(GutschriftZuordnung zuordnung, CancellationToken cancellationToken);

    /// <summary>Takes the credit note off the case again; it is open for an invoice.</summary>
    Task<VermittlungsfallResult<VermittlungsfallView>> GutschriftLoesenAsync(Guid id, int? version, CancellationToken cancellationToken);
}
