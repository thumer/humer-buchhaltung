using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Vermittlung;

/// <summary>How far a case got by what a person says: advised, or the end customer ordered at the installer.</summary>
public enum VermittlungsfallStand
{
    Beraten,
    AuftragErteilt,
}

/// <summary>
/// Where a case stands. <see cref="Beraten"/> and <see cref="AuftragErteilt"/> are set by a person; <see cref="Abgerechnet"/>
/// and <see cref="Bezahlt"/> follow the invoice or the credit note of the installer and are never set by hand.
/// </summary>
public enum VermittlungsfallStatus
{
    Beraten,
    AuftragErteilt,

    /// <summary>On an issued invoice that is not cancelled, or settled by an assigned credit note of the installer.</summary>
    Abgerechnet,

    /// <summary>Its invoice is paid, or the Buchung of its credit note is.</summary>
    Bezahlt,
}

/// <summary>
/// A Vermittlungsfall as entered. <see cref="ProvisionBetrag"/> set means: this amount instead of order sum × rate.
/// <see cref="Endkunde"/> and <see cref="EndkundeOrt"/> are personal data of a third party: they never go into logs or
/// addresses.
/// </summary>
public sealed record VermittlungsfallData(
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
    string? Notiz);

/// <summary>
/// One brokered PV installation (requirement H-07): the end customer is advised and accompanied until the order at the
/// installer company (the Auftraggeber, a Geschäftspartner of the Mandant), which then pays a commission on the order sum.
/// The pre-stage of an invoice: it is settled either by an own invoice (<see cref="RechnungId"/>) or by a credit note of the
/// installer that came in as an Einnahme-Buchung (<see cref="GutschriftBuchungId"/>, requirement H-08) – never both, never
/// twice. Once settled, only the note changes.
/// </summary>
public sealed class Vermittlungsfall : IBuchhaltungsdaten
{
    private Vermittlungsfall()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>The project, as the family calls it.</summary>
    public string Bezeichnung { get; private set; } = string.Empty;

    /// <summary>Name of the end customer; free text, personal data of a third party.</summary>
    public string? Endkunde { get; private set; }

    public string? EndkundeOrt { get; private set; }

    /// <summary>The installer company that pays the commission.</summary>
    public Guid? AuftraggeberId { get; private set; }

    /// <summary>The installer's order number, as it should appear on the invoice.</summary>
    public string? Auftragsnummer { get; private set; }

    public DateOnly? Auftragsdatum { get; private set; }

    /// <summary>The order sum without Umsatzsteuer, which the commission is calculated on.</summary>
    public decimal? Auftragssumme { get; private set; }

    /// <summary>The agreed rate in percent, up to two decimals.</summary>
    public decimal? ProvisionssatzProzent { get; private set; }

    /// <summary>Set by hand instead of the calculation; null: order sum × rate.</summary>
    public decimal? ProvisionBetrag { get; private set; }

    public VermittlungsfallStand Stand { get; private set; }

    public string? Notiz { get; private set; }

    /// <summary>The issued, not cancelled invoice that settles the case; a Stornorechnung frees it again.</summary>
    public Guid? RechnungId { get; private set; }

    /// <summary>The installer's credit note (a confirmed Einnahme-Buchung) that settles the case instead of an own invoice.</summary>
    public Guid? GutschriftBuchungId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Grows with every change; settling it with an invoice changes it too, so two invoices never settle one case.</summary>
    public int Version { get; private set; }

    public bool IsAbgerechnet => RechnungId is not null || GutschriftBuchungId is not null;

    public ProvisionErgebnis Provision => Vermittlung.Provision.Ermitteln(Auftragssumme, ProvisionssatzProzent, ProvisionBetrag);

    public string DisplayLabel => Bezeichnung;

    public static IReadOnlyList<FieldError> Validate(VermittlungsfallData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("bezeichnung", data.Bezeichnung, Limits.Text)
            .Optional("endkunde", data.Endkunde, Limits.Text)
            .Optional("endkundeOrt", data.EndkundeOrt, Limits.Name)
            .Optional("auftragsnummer", data.Auftragsnummer, Limits.Number)
            .Day("auftragsdatum", data.Auftragsdatum, required: false)
            .Money("auftragssumme", data.Auftragssumme, required: false)
            .Satz("provisionssatzProzent", data.ProvisionssatzProzent)
            .Money("provisionBetrag", data.ProvisionBetrag, required: false)
            .Defined("stand", data.Stand)
            .Optional("notiz", data.Notiz, Limits.Note);

        if (data.Auftragssumme is < 0m)
        {
            check.Add("auftragssumme", FieldErrorCode.OutOfRange);
        }

        if (data.ProvisionBetrag is < 0m)
        {
            check.Add("provisionBetrag", FieldErrorCode.OutOfRange);
        }

        if (data.Stand == VermittlungsfallStand.AuftragErteilt)
        {
            // An order is settled with the installer: who pays, and on what.
            check.Given("auftraggeberId", data.AuftraggeberId);
            if (data.ProvisionBetrag is null)
            {
                check.Given("auftragssumme", data.Auftragssumme).Given("provisionssatzProzent", data.ProvisionssatzProzent);
            }
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(VermittlungsfallData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.AuftraggeberId is { } id ? [new Reference("auftraggeberId", typeof(Geschaeftspartner), id)] : [];
    }

    public static Vermittlungsfall Create(Guid id, Guid mandantId, VermittlungsfallData data, DateTimeOffset now)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A Vermittlungsfall needs its ID and its Mandant.", nameof(id));
        }

        ThrowIfInvalid(data);
        var fall = new Vermittlungsfall { Id = id, MandantId = mandantId, CreatedAt = now };
        fall.Apply(data);
        return fall;
    }

    /// <summary>Changes the case. Once settled only the note may differ: what was invoiced stays what it was.</summary>
    public void Change(VermittlungsfallData data)
    {
        ThrowIfInvalid(data);
        if (IsAbgerechnet && OhneNotiz(ToData()) != OhneNotiz(data))
        {
            throw new RuleViolationException(RuleViolation.FallAbgerechnet, "The case is settled; only its note changes.");
        }

        Apply(data);
        Version++;
    }

    /// <summary>A case is deleted only while nothing settles it; an invoice draft that names it keeps it in the database.</summary>
    public void EnsureDeletable()
    {
        if (IsAbgerechnet)
        {
            throw new RuleViolationException(RuleViolation.FallAbgerechnet, "A settled case stays.");
        }
    }

    /// <summary>The invoice <paramref name="rechnungId"/> is issued with this case on it.</summary>
    public void AbrechnenMitRechnung(Guid rechnungId)
    {
        EnsureAbrechenbar();
        RechnungId = rechnungId;
        Version++;
    }

    /// <summary>The invoice of the case was cancelled by a Stornorechnung: the case is open for a new invoice.</summary>
    public void RechnungFreigeben(Guid rechnungId)
    {
        if (RechnungId != rechnungId)
        {
            throw new InvalidOperationException("Only the invoice that settles the case can free it.");
        }

        RechnungId = null;
        Version++;
    }

    /// <summary>The installer's credit note <paramref name="buchungId"/> settles the case instead of an own invoice.</summary>
    public void GutschriftZuordnen(Guid buchungId)
    {
        EnsureAbrechenbar();
        GutschriftBuchungId = buchungId;
        Version++;
    }

    public void GutschriftLoesen()
    {
        if (GutschriftBuchungId is null)
        {
            throw new RuleViolationException(RuleViolation.RechnungFalscherStatus, "No credit note is assigned to the case.");
        }

        GutschriftBuchungId = null;
        Version++;
    }

    public VermittlungsfallData ToData() =>
        new(Bezeichnung, Endkunde, EndkundeOrt, AuftraggeberId, Auftragsnummer, Auftragsdatum, Auftragssumme, ProvisionssatzProzent, ProvisionBetrag, Stand, Notiz);

    /// <summary>
    /// The status as the screens show it: what a person set, unless an invoice or credit note settles the case; then
    /// <see cref="VermittlungsfallStatus.Bezahlt"/> when that is paid (<paramref name="bezahlt"/>), else Abgerechnet. A credit
    /// note that was cancelled since (<paramref name="gutschriftStorniert"/>) settles nothing: the case is open again; the
    /// services let go of such a credit note before the case is settled anew.
    /// </summary>
    public VermittlungsfallStatus Status(bool bezahlt, bool gutschriftStorniert = false) =>
        RechnungId is not null || (GutschriftBuchungId is not null && !gutschriftStorniert)
            ? (bezahlt ? VermittlungsfallStatus.Bezahlt : VermittlungsfallStatus.Abgerechnet)
            : (Stand == VermittlungsfallStand.AuftragErteilt ? VermittlungsfallStatus.AuftragErteilt : VermittlungsfallStatus.Beraten);

    /// <summary>
    /// Whether the case can go on an invoice now: its order came through with a commission and an Auftraggeber, and neither an
    /// invoice nor a credit note settles it (a cancelled credit note, <paramref name="gutschriftStorniert"/>, settles nothing).
    /// A draft that names it does not count against it; whether it waits for „Abrechnen“ is this and no draft naming it.
    /// </summary>
    public bool IstAbrechenbar(bool gutschriftStorniert = false) =>
        RechnungId is null
        && (GutschriftBuchungId is null || gutschriftStorniert)
        && Stand == VermittlungsfallStand.AuftragErteilt
        && Provision.Betrag is not null
        && AuftraggeberId is not null;

    private void EnsureAbrechenbar()
    {
        if (IsAbgerechnet)
        {
            throw new RuleViolationException(RuleViolation.FallAbgerechnet, "The case is settled already; it is settled only once.");
        }

        if (Stand != VermittlungsfallStand.AuftragErteilt || Provision.Betrag is null)
        {
            throw new RuleViolationException(RuleViolation.FallOhneAuftrag, "Only a case with an order and a commission is settled.");
        }
    }

    /// <summary>The input as it would be stored, without the note: what must not change once the case is settled.</summary>
    private static VermittlungsfallData OhneNotiz(VermittlungsfallData data) =>
        data with
        {
            Bezeichnung = Checker.Clean(data.Bezeichnung),
            Endkunde = Checker.Clean(data.Endkunde),
            EndkundeOrt = Checker.Clean(data.EndkundeOrt),
            Auftragsnummer = Checker.Clean(data.Auftragsnummer),
            Notiz = null,
        };

    private static void ThrowIfInvalid(VermittlungsfallData data)
    {
        if (Validate(data) is { Count: > 0 } errors)
        {
            throw new ArgumentException($"The Vermittlungsfall is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }

    private void Apply(VermittlungsfallData data)
    {
        Bezeichnung = Checker.Clean(data.Bezeichnung)!;
        Endkunde = Checker.Clean(data.Endkunde);
        EndkundeOrt = Checker.Clean(data.EndkundeOrt);
        AuftraggeberId = data.AuftraggeberId;
        Auftragsnummer = Checker.Clean(data.Auftragsnummer);
        Auftragsdatum = data.Auftragsdatum;
        Auftragssumme = data.Auftragssumme;
        ProvisionssatzProzent = data.ProvisionssatzProzent;
        ProvisionBetrag = data.ProvisionBetrag;
        Stand = data.Stand!.Value;
        Notiz = Checker.Clean(data.Notiz);
    }
}
