using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// A Buchung as entered or proposed. Status, origin, Storno reference and report are not part of
/// it: they are set by the steps of the Buchung itself.
/// </summary>
public sealed record BuchungData(
    BuchungArt? Art,
    Guid? GeschaeftspartnerId,
    string? Belegnummer,
    DateOnly? Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg? Zahlungsweg,
    Guid? TechnischeAnlageId,
    string? Begruendung,
    IReadOnlyList<BuchungPositionData>? Positionen);

/// <summary>
/// An Einnahme or Ausgabe of a Mandant with one or more Positionen.
/// </summary>
/// <remarks>
/// <para>
/// Rules the Buchung enforces itself: every Position adds up (Netto + Umsatzsteuer = Brutto, to the
/// cent) and there is at least one; the status moves only along <see cref="BuchungStatus"/>; a
/// confirmed Buchung names the person who confirmed it and when; once Festgeschrieben (its year is
/// closed) it refuses every change and cannot be deleted. Gemeldet is information, not a lock: the
/// Buchung was part of the UVA report <see cref="MeldungId"/>, stays Gemeldet when it is changed later
/// (the report keeps its own snapshot of the figures) and can be deleted while its year is open. Whether
/// a year is closed is for the books to ask (docs/AENDERN-STATT-STORNO.md).
/// </para>
/// <para>
/// <see cref="Version"/> grows with every change and guards against lost updates when two people
/// work on the same Buchung: a save based on an older version fails.
/// </para>
/// </remarks>
public sealed class Buchung : IBuchhaltungsdaten
{
    public const int MaxPositionen = 100;
    public const int UrheberMaxLength = 100;

    private readonly List<BuchungPosition> _positionen = [];

    private Buchung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public BuchungArt Art { get; private set; }

    public BuchungStatus Status { get; private set; }

    public Guid GeschaeftspartnerId { get; private set; }

    /// <summary>As printed on the Beleg. Together with the partner it recognises the same document booked twice.</summary>
    public string Belegnummer { get; private set; } = string.Empty;

    public DateOnly Belegdatum { get; private set; }

    /// <summary>Day, or last day of the period, the service was rendered in.</summary>
    public DateOnly? Leistungsdatum { get; private set; }

    /// <summary>The day the money flowed; decides the year in the Einnahmen-Ausgaben-Rechnung.</summary>
    public DateOnly? Zahlungsdatum { get; private set; }

    public Zahlungsweg Zahlungsweg { get; private set; }

    /// <summary>The technical installation the Buchung belongs to, for the evaluation per Anlage.</summary>
    public Guid? TechnischeAnlageId { get; private set; }

    /// <summary>Optional note why, for example for an unusual expense or a Storno.</summary>
    public string? Begruendung { get; private set; }

    public Herkunft Herkunft { get; private set; }

    /// <summary>Who or what prepared a Vorschlag beyond its <see cref="Herkunft"/>, for example an assistant; null for people.</summary>
    public string? Urheber { get; private set; }

    /// <summary>Set on a Storno: the Buchung it cancels. Its amounts are the negated amounts of that one.</summary>
    public Guid? StornoVonId { get; private set; }

    /// <summary>
    /// The last UVA report this Buchung was part of; set when it became Gemeldet and moved on when a later report (a
    /// Berichtigung, or the report of the period it moved to) contains it again. A change after that report leaves it as it
    /// is: the confirmation later than the report says so.
    /// </summary>
    public Guid? MeldungId { get; private set; }

    /// <summary>
    /// What a UVA read of this Buchung when <see cref="MeldungId"/> contained it, as a fingerprint the books form
    /// (<c>BuchungPerioden.Stand</c>); a different fingerprint now means the Buchung differs from what was reported. Null for a
    /// Buchung reported before the fingerprint was kept: then the confirmation later than the report stands in for it.
    /// </summary>
    public string? GemeldetStand { get; private set; }

    public const int GemeldetStandLength = 64;

    /// <summary>
    /// Set on an Ausgabe that was entered, under the rules before docs/AENDERN-STATT-STORNO.md, while its own
    /// Voranmeldungszeitraum was reported already: the first day of the open period of the same year in which its Vorsteuer
    /// was caught up („nachgeholt“). Stored, so that the answer never changes with the day it is asked; the dates of the
    /// Buchung stay as they are. New Buchungen never get it; an existing one keeps it while a change leaves its own period
    /// as it is. Null for every other Buchung.
    /// </summary>
    public DateOnly? VorsteuerNachgeholtAb { get; private set; }

    /// <summary>
    /// The neighbouring year a person consciously assigned this Buchung to in the Einnahmen-Ausgaben-Rechnung (§ 19 EStG,
    /// regelmäßig wiederkehrend and paid within 15 days of the turn of the year); null: the year of payment counts. It
    /// concerns only the Einnahmen-Ausgaben-Rechnung, never the UVA, and stays changeable until the year is festgeschrieben.
    /// </summary>
    public int? EaJahr { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The person who confirmed the Buchung; null exactly while it is a Vorschlag.</summary>
    public Guid? ConfirmedBy { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    /// <summary>Grows with every change; a save based on an older version is refused.</summary>
    public int Version { get; private set; }

    /// <summary>In the order entered.</summary>
    public IReadOnlyList<BuchungPosition> Positionen => [.. _positionen.OrderBy(position => position.Nr)];

    public bool IsStorno => StornoVonId is not null;

    /// <summary>
    /// Festgeschrieben with the closing of its year: never changed or deleted again. A reported Buchung is not locked; a
    /// closed year that locks a Buchung not yet festgeschrieben is for the books to say (they know the closed years).
    /// </summary>
    public bool IsLocked => Status == BuchungStatus.Festgeschrieben;

    /// <summary>Confirmed by a person and counting: Geprueft or Gemeldet (a reported Buchung stays changeable until its year is closed).</summary>
    public bool IsConfirmedAndOpen => Status is BuchungStatus.Geprueft or BuchungStatus.Gemeldet;

    public string DisplayLabel => LabelOf(Belegnummer, Belegdatum);

    /// <summary>
    /// The label of a Buchung with this number and date, as the change log names it („RE-2026-0219 vom 14.08.2026“).
    /// The one place it is formed: whoever reads the log back by label (deleting a Beleg) compares with exactly this.
    /// </summary>
    public static string LabelOf(string belegnummer, DateOnly belegdatum) =>
        string.Create(CultureInfo.InvariantCulture, $"{belegnummer} vom {belegdatum:dd.MM.yyyy}");

    public static IReadOnlyList<FieldError> Validate(BuchungData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Defined("art", data.Art)
            .Given("geschaeftspartnerId", data.GeschaeftspartnerId)
            .Required("belegnummer", data.Belegnummer, Limits.Number)
            .Day("belegdatum", data.Belegdatum, required: true)
            .Day("leistungsdatum", data.Leistungsdatum, required: false)
            .Day("zahlungsdatum", data.Zahlungsdatum, required: false)
            .Defined("zahlungsweg", data.Zahlungsweg)
            .Optional("begruendung", data.Begruendung, Limits.Note);

        var positionen = data.Positionen ?? [];
        if (positionen.Count == 0)
        {
            check.Add("positionen", FieldErrorCode.Required);
        }
        else if (positionen.Count > MaxPositionen)
        {
            check.Add("positionen", FieldErrorCode.TooMany, MaxPositionen);
        }

        for (var index = 0; index < positionen.Count; index++)
        {
            if (positionen[index] is { } position)
            {
                BuchungPosition.Validate(position, string.Create(CultureInfo.InvariantCulture, $"positionen.{index}"), check);
            }
            else
            {
                check.Add(string.Create(CultureInfo.InvariantCulture, $"positionen.{index}"), FieldErrorCode.Required);
            }
        }

        return check.Errors;
    }

    /// <summary>Other records the input points to; each must exist in the same Mandant.</summary>
    public static IReadOnlyList<Reference> References(BuchungData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.GeschaeftspartnerId is { } partnerId)
        {
            references.Add(new Reference("geschaeftspartnerId", typeof(Geschaeftspartner), partnerId));
        }

        if (data.TechnischeAnlageId is { } anlageId)
        {
            references.Add(new Reference("technischeAnlageId", typeof(TechnischeAnlage), anlageId));
        }

        var positionen = data.Positionen ?? [];
        for (var index = 0; index < positionen.Count; index++)
        {
            if (positionen[index]?.KategorieId is { } kategorieId)
            {
                references.Add(new Reference(string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.kategorieId"), typeof(Kategorie), kategorieId));
            }
        }

        return references;
    }

    /// <summary>A Buchung prepared by an import or an assistant. It counts nowhere until a person confirms it.</summary>
    public static Buchung Propose(Guid id, Guid mandantId, BuchungData data, Herkunft herkunft, string? urheber, DateTimeOffset now)
    {
        var buchung = New(id, mandantId, data, herkunft, urheber, now);
        buchung.Status = BuchungStatus.Vorschlag;
        return buchung;
    }

    /// <summary>
    /// A Buchung entered or checked by a person, confirmed by that person at once. <paramref name="vorsteuerNachgeholtAb"/>:
    /// see <see cref="VorsteuerNachgeholtAb"/>; only for an Ausgabe, and only to record data the way the rules before
    /// docs/AENDERN-STATT-STORNO.md stored it – the books never pass it for a new Buchung.
    /// </summary>
    public static Buchung Record(Guid id, Guid mandantId, BuchungData data, Herkunft herkunft, Confirmation confirmation, DateOnly? vorsteuerNachgeholtAb = null)
    {
        var buchung = New(id, mandantId, data, herkunft, urheber: null, confirmation.At);
        buchung.SetNachgeholt(vorsteuerNachgeholtAb);
        buchung.SetConfirmed(confirmation);
        return buchung;
    }

    /// <summary>
    /// Cancels <paramref name="original"/> with a new Buchung of the same Positionen with negated
    /// amounts, dated <paramref name="datum"/> so that it lands in the open period. The original,
    /// possibly reported, is not touched; whether it is cancelled already is for the database to
    /// say (one Storno per Buchung). <paramref name="belegnummer"/> is the number of the document that cancels, when it has
    /// one of its own (a Stornorechnung); otherwise the Storno repeats the Belegnummer of its original.
    /// </summary>
    public static Buchung Storno(Guid id, Buchung original, DateOnly datum, DateOnly? zahlungsdatum, string? begruendung, Confirmation confirmation, string? belegnummer = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.IsStorno)
        {
            throw new RuleViolationException(RuleViolation.StornoOfStorno, "A Storno cannot be cancelled; enter the Buchung anew instead.");
        }

        if (original.Status == BuchungStatus.Vorschlag)
        {
            throw new RuleViolationException(RuleViolation.StornoOfVorschlag, "A Vorschlag counts nowhere; reject it instead of cancelling it.");
        }

        var check = new Checker()
            .Day("belegdatum", datum, required: true)
            .Day("zahlungsdatum", zahlungsdatum, required: false)
            .Optional("begruendung", begruendung, Limits.Note)
            .Optional("belegnummer", belegnummer, Limits.Number);
        ThrowIfInvalid(check.Errors);
        if (id == Guid.Empty || id == original.Id)
        {
            throw new ArgumentException("A Storno is a Buchung of its own and needs its own ID.", nameof(id));
        }

        var storno = new Buchung
        {
            Id = id,
            MandantId = original.MandantId,
            Art = original.Art,
            GeschaeftspartnerId = original.GeschaeftspartnerId,
            Belegnummer = Checker.Clean(belegnummer) ?? original.Belegnummer,
            Belegdatum = datum,
            Leistungsdatum = datum,
            Zahlungsdatum = zahlungsdatum,
            Zahlungsweg = original.Zahlungsweg,
            TechnischeAnlageId = original.TechnischeAnlageId,
            Begruendung = Checker.Clean(begruendung),
            Herkunft = Herkunft.Manuell,
            StornoVonId = original.Id,
            CreatedAt = confirmation.At,
        };
        storno._positionen.AddRange(original.Positionen.Select(position => BuchungPosition.Negated(id, position)));
        storno.SetConfirmed(confirmation);
        return storno;
    }

    /// <summary>Refines a Vorschlag, for example by an import that learned more. It stays a Vorschlag.</summary>
    public void ChangeVorschlag(BuchungData data)
    {
        if (Status != BuchungStatus.Vorschlag)
        {
            throw Transition("Only a Vorschlag can be changed without a confirmation.");
        }

        ThrowIfInvalid(Validate(data));
        Apply(data);
        Version++;
    }

    /// <summary>
    /// A person changes the Buchung and thereby confirms it as it is now: a Vorschlag becomes Geprueft, a Geprueft one names
    /// the new confirmation, a Gemeldet one stays Gemeldet with the new confirmation – later than its report, which is how a
    /// change after the report is recognised; the report keeps its own figures. Refused once festgeschrieben, and for a Storno.
    /// <paramref name="vorsteuerNachgeholtAb"/> is what the books keep of an earlier catching-up (see
    /// <see cref="VorsteuerNachgeholtAb"/>); null lets it go. The assignment to another year (<see cref="EaJahr"/>) stays only
    /// while <paramref name="jahreswechselErlaubt"/> (every Kategorie is regelmäßig wiederkehrend) and the new dates still allow it.
    /// </summary>
    public void Change(BuchungData data, Confirmation confirmation, DateOnly? vorsteuerNachgeholtAb = null, bool jahreswechselErlaubt = false)
    {
        EnsureNotLocked();
        if (IsStorno)
        {
            throw new RuleViolationException(RuleViolation.StornoNotEditable, "A Storno is not edited; remove it while its year is open and cancel again.");
        }

        ThrowIfInvalid(Validate(data));
        PruefeNachgeholt(data.Art, vorsteuerNachgeholtAb);
        Apply(data);
        SetNachgeholt(vorsteuerNachgeholtAb);
        if (EaJahr is not null && !BehaeltEaJahr(Zahlungsdatum, Leistungsdatum, jahreswechselErlaubt))
        {
            EaJahr = null;
        }

        SetConfirmed(confirmation);
        Version++;
    }

    /// <summary>
    /// Records or takes back the payment of a confirmed Buchung, Storno included, and nothing else: the day the money flowed
    /// and how. For a Buchung whose content is owned by another document (an issued invoice) that confirms the payment
    /// itself. The assignment to another year (<see cref="EaJahr"/>) stays only while <paramref name="jahreswechselErlaubt"/>
    /// and the new dates still allow it, as with <see cref="Change"/> (whether it may be let go – the year assigned to is
    /// closed – the caller asks first with <see cref="VerliertEaJahr"/>). Whether the period of the new day is open is for
    /// the rules of the periods to say.
    /// <para>
    /// Refused once festgeschrieben. A Gemeldet Buchung stays Gemeldet. With <paramref name="gemeldetOhneKennzahl"/> the
    /// caller has made sure that the day of payment of a Gemeldet Buchung feeds no reported figure (Sollbesteuerung: the
    /// period follows the service, the payment counts only in the Einnahmen-Ausgaben-Rechnung): then the confirmation stays as
    /// it is, so that the Buchung does not count as changed after its report.
    /// </para>
    /// </summary>
    public void ZahlungSetzen(DateOnly? zahlungsdatum, Zahlungsweg zahlungsweg, Confirmation confirmation, bool jahreswechselErlaubt, bool gemeldetOhneKennzahl = false)
    {
        EnsureNotLocked();
        if (!IsConfirmedAndOpen)
        {
            throw Transition("Only a confirmed Buchung is paid.");
        }

        var gemeldet = Status == BuchungStatus.Gemeldet && gemeldetOhneKennzahl;
        var check = new Checker().Day("zahlungsdatum", zahlungsdatum, required: false).Defined("zahlungsweg", (Zahlungsweg?)zahlungsweg);
        ThrowIfInvalid(check.Errors);
        Zahlungsdatum = zahlungsdatum;
        Zahlungsweg = zahlungsweg;
        if (EaJahr is not null && !BehaeltEaJahr(Zahlungsdatum, Leistungsdatum, jahreswechselErlaubt))
        {
            EaJahr = null;
        }

        if (!gemeldet)
        {
            SetConfirmed(confirmation);
        }

        Version++;
    }

    /// <summary>
    /// Whether the change to <paramref name="data"/> lets go of the assignment to another year (<see cref="EaJahr"/>): the
    /// new dates no longer allow it, or not every Kategorie is regelmäßig wiederkehrend any more. A caller that must not
    /// let it go silently (the year assigned to is closed) asks first.
    /// </summary>
    public bool VerliertEaJahr(BuchungData data, bool jahreswechselErlaubt)
    {
        ArgumentNullException.ThrowIfNull(data);
        return EaJahr is not null && !BehaeltEaJahr(data.Zahlungsdatum, data.Leistungsdatum, jahreswechselErlaubt);
    }

    private bool BehaeltEaJahr(DateOnly? zahlungsdatum, DateOnly? leistungsdatum, bool jahreswechselErlaubt) =>
        jahreswechselErlaubt && Periodenzuordnung.JahreswechselJahr(zahlungsdatum, leistungsdatum) == EaJahr;

    /// <summary>Vorschlag → Geprueft. <paramref name="vorsteuerNachgeholtAb"/>: see <see cref="VorsteuerNachgeholtAb"/>.</summary>
    public void Confirm(Confirmation confirmation, DateOnly? vorsteuerNachgeholtAb = null)
    {
        if (Status != BuchungStatus.Vorschlag)
        {
            throw Transition("Only a Vorschlag can be confirmed.");
        }

        SetNachgeholt(vorsteuerNachgeholtAb);
        SetConfirmed(confirmation);
        Version++;
    }

    /// <summary>
    /// Assigns the Buchung in the Einnahmen-Ausgaben-Rechnung to the neighbouring year (<see cref="EaJahr"/>), or with null
    /// back to the year of payment. Only the year its dates allow (<see cref="Periodenzuordnung.JahreswechselJahr"/>);
    /// whether its Kategorien are regelmäßig wiederkehrend is for the caller to check. It changes nothing a UVA reads, so it
    /// does not touch the confirmation; refused once festgeschrieben, for a Storno and a Vorschlag.
    /// </summary>
    public void ZuordnenEaJahr(int? jahr)
    {
        if (Status == BuchungStatus.Festgeschrieben)
        {
            throw new RuleViolationException(RuleViolation.BuchungLocked, "The Buchung is festgeschrieben with its year; its year in the Einnahmen-Ausgaben-Rechnung stays.");
        }

        if (Status == BuchungStatus.Vorschlag || IsStorno)
        {
            throw Transition("Only a confirmed Buchung that is no Storno is assigned to another year.");
        }

        if (jahr is { } year && Periodenzuordnung.JahreswechselJahr(Zahlungsdatum, Leistungsdatum) != year)
        {
            throw new RuleViolationException(RuleViolation.JahreswechselNichtMoeglich, $"The dates of the Buchung do not allow counting it in {year}.");
        }

        EaJahr = jahr;
        Version++;
    }

    /// <summary>Geprueft → Vorschlag: takes a confirmation back, for example right after confirming in the Eingang.</summary>
    public void Unconfirm()
    {
        EnsureNotLocked();
        if (Status != BuchungStatus.Geprueft || IsStorno)
        {
            throw Transition("Only a confirmed Buchung that is no Storno can become a Vorschlag again.");
        }

        Status = BuchungStatus.Vorschlag;

        // An earlier catching-up goes with the confirmation: confirmed anew, it counts by its dates.
        VorsteuerNachgeholtAb = null;
        ConfirmedBy = null;
        ConfirmedAt = null;
        Version++;
    }

    /// <summary>
    /// Geprueft → Gemeldet, as part of the UVA report <paramref name="meldungId"/>; a Gemeldet one moves on to the later
    /// report that contains it again (a Berichtigung, or the report of the period it moved to). Nothing else changes, the
    /// confirmation neither. <paramref name="stand"/> is what the report read of it (<see cref="GemeldetStand"/>).
    /// </summary>
    public void MarkGemeldet(Guid meldungId, string? stand = null)
    {
        if (!IsConfirmedAndOpen)
        {
            throw Transition("Only a confirmed Buchung can be reported.");
        }

        if (meldungId == Guid.Empty)
        {
            throw new ArgumentException("A reported Buchung names its report.", nameof(meldungId));
        }

        if (stand is { Length: not GemeldetStandLength })
        {
            throw new ArgumentException($"The fingerprint of a report has {GemeldetStandLength} characters.", nameof(stand));
        }

        if (Status == BuchungStatus.Gemeldet && MeldungId == meldungId && GemeldetStand == stand)
        {
            return;
        }

        Status = BuchungStatus.Gemeldet;
        MeldungId = meldungId;
        GemeldetStand = stand;
        Version++;
    }

    /// <summary>
    /// Whether the Buchung differs from what its report read: by the fingerprint <paramref name="standJetzt"/> when one was
    /// kept, else – reported before fingerprints were kept – by a confirmation later than the report (<paramref name="gemeldetUm"/>).
    /// False for a Buchung that is not Gemeldet.
    /// </summary>
    public bool WeichtVonMeldungAb(string standJetzt, DateTimeOffset? gemeldetUm) =>
        Status == BuchungStatus.Gemeldet
        && (GemeldetStand is { } stand ? !string.Equals(stand, standJetzt, StringComparison.Ordinal) : gemeldetUm is { } um && ConfirmedAt > um);

    /// <summary>Geprueft or Gemeldet → Festgeschrieben, with the filed annual declaration.</summary>
    public void Festschreiben()
    {
        if (Status is not (BuchungStatus.Geprueft or BuchungStatus.Gemeldet))
        {
            throw Transition("Only a confirmed or reported Buchung can be festgeschrieben.");
        }

        Status = BuchungStatus.Festgeschrieben;
        Version++;
    }

    /// <summary>
    /// A Vorschlag can be rejected and a confirmed Buchung – also a reported one – deleted, as long as it is not
    /// festgeschrieben; the change log keeps it, a report keeps its own figures. Throws otherwise. Whether a closed year keeps
    /// it is for the books to say; a Buchung something else refers to (Storno, Wirtschaftsgut) is additionally kept by the database.
    /// </summary>
    public void EnsureDeletable() => EnsureNotLocked();

    public BuchungData ToData() =>
        new(Art, GeschaeftspartnerId, Belegnummer, Belegdatum, Leistungsdatum, Zahlungsdatum, Zahlungsweg, TechnischeAnlageId, Begruendung, [.. Positionen.Select(position => position.ToData())]);

    private static Buchung New(Guid id, Guid mandantId, BuchungData data, Herkunft herkunft, string? urheber, DateTimeOffset now)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A Buchung needs its ID and its Mandant.", nameof(id));
        }

        var check = new Checker().Defined("herkunft", (Herkunft?)herkunft).Optional("urheber", urheber, UrheberMaxLength);
        ThrowIfInvalid([.. check.Errors, .. Validate(data)]);
        var buchung = new Buchung
        {
            Id = id,
            MandantId = mandantId,
            Herkunft = herkunft,
            Urheber = Checker.Clean(urheber),
            CreatedAt = now,
        };
        buchung.Apply(data);
        return buchung;
    }

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The Buchung is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }

    private void Apply(BuchungData data)
    {
        Art = data.Art!.Value;
        GeschaeftspartnerId = data.GeschaeftspartnerId!.Value;
        Belegnummer = Checker.Clean(data.Belegnummer)!;
        Belegdatum = data.Belegdatum!.Value;
        Leistungsdatum = data.Leistungsdatum;
        Zahlungsdatum = data.Zahlungsdatum;
        Zahlungsweg = data.Zahlungsweg!.Value;
        TechnischeAnlageId = data.TechnischeAnlageId;
        Begruendung = Checker.Clean(data.Begruendung);

        // Lines are changed in place by their number, so that the change log shows what changed in each.
        _positionen.Sort((left, right) => left.Nr.CompareTo(right.Nr));
        var lines = data.Positionen!;
        for (var index = 0; index < lines.Count; index++)
        {
            if (index < _positionen.Count)
            {
                _positionen[index].Apply(lines[index]);
            }
            else
            {
                _positionen.Add(BuchungPosition.Create(MandantId, Id, index + 1, lines[index]));
            }
        }

        if (_positionen.Count > lines.Count)
        {
            _positionen.RemoveRange(lines.Count, _positionen.Count - lines.Count);
        }
    }

    /// <summary>
    /// The shape of a catching-up day: only an Ausgabe, only the first day of a month (a period starts there). Which period
    /// it is – later than the Buchung's own Stichtag, in the same year, not reported – is decided by the rules of the
    /// periods (<c>BuchungPerioden.Einordnen</c>), which know the Stichtag; the entity does not repeat that with other dates.
    /// Checked before anything is applied, so that a refusal changes nothing.
    /// </summary>
    private static void PruefeNachgeholt(BuchungArt? art, DateOnly? ab)
    {
        if (ab is not { } tag)
        {
            return;
        }

        if (art != BuchungArt.Ausgabe)
        {
            throw new ArgumentException("Only the Vorsteuer of an Ausgabe was ever caught up in a later period.", nameof(ab));
        }

        if (tag.Day != 1)
        {
            throw new ArgumentException("The Vorsteuer is caught up from the first day of a period.", nameof(ab));
        }
    }

    private void SetNachgeholt(DateOnly? ab)
    {
        PruefeNachgeholt(Art, ab);
        VorsteuerNachgeholtAb = ab;
    }

    private void SetConfirmed(Confirmation confirmation)
    {
        if (confirmation.UserId == Guid.Empty)
        {
            throw new ArgumentException("A confirmation names the person who gave it.", nameof(confirmation));
        }

        // A reported Buchung stays reported: the status says which report it was part of, not that it is unchanged.
        if (Status != BuchungStatus.Gemeldet)
        {
            Status = BuchungStatus.Geprueft;
        }

        ConfirmedBy = confirmation.UserId;
        ConfirmedAt = confirmation.At;
    }

    private void EnsureNotLocked()
    {
        if (IsLocked)
        {
            throw new RuleViolationException(
                RuleViolation.BuchungLocked,
                $"The Buchung is {Status} with its closed year and can no longer be changed or deleted; correct it with a Storno or a new Buchung in an open year.");
        }
    }

    private RuleViolationException Transition(string message) =>
        IsLocked ? new RuleViolationException(RuleViolation.BuchungLocked, $"The Buchung is {Status}. {message}") : new RuleViolationException(RuleViolation.InvalidStatusTransition, message);
}
