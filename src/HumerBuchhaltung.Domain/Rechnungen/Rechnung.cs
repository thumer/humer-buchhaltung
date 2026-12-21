using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Rechnungen;

public enum RechnungArt
{
    Rechnung,

    /// <summary>Cancels an issued invoice with the negated amounts and refers to it by its number (UStR 2000 Rz 1541).</summary>
    Stornorechnung,
}

/// <summary>
/// Where an invoice stands. Entwurf → Ausgestellt (a person issues it: number, date, Buchung and PDF in one step) →
/// Bezahlt (the payment is confirmed; it can be taken back). Storniert only through a Stornorechnung of its own. A
/// Stornorechnung is Ausgestellt, and Bezahlt once the refund of a paid original is confirmed.
/// </summary>
public enum RechnungStatus
{
    Entwurf,
    Ausgestellt,
    Bezahlt,
    Storniert,
}

/// <summary>
/// An invoice as entered while it is a draft. Everything may still be missing; what an issued invoice must have is checked
/// when it is issued (<see cref="Pflichtangaben"/>). <see cref="Rechnungsdatum"/> and <see cref="FaelligAm"/> are the
/// dates the draft is meant to be issued with; issuing takes them unless it is given others, and checks them then.
/// <see cref="AuftragsangabenDrucken"/>: whether the PDF prints the order details under a commission line.
/// </summary>
public sealed record RechnungData(
    Guid? GeschaeftspartnerId,
    DateOnly? LeistungVon,
    DateOnly? LeistungBis,
    string? Betreff,
    string? Text,
    IReadOnlyList<RechnungPositionData>? Positionen,
    DateOnly? Rechnungsdatum = null,
    DateOnly? FaelligAm = null,
    bool AuftragsangabenDrucken = true);

/// <summary>The number of an issued invoice: the text printed, its year, and its running number when it fits the pattern.</summary>
public sealed record RechnungNummer(string Text, int Jahr, int? Laufend);

/// <summary>The recipient as printed on the invoice, fixed when it is issued; later changes of the Geschäftspartner do not reach it.</summary>
public sealed record RechnungEmpfaenger(string Name, string? Zusatz, string? Strasse, string? Plz, string? Ort, string Land, string? Uid);

/// <summary>
/// What issuing fixes: number and date, due date, recipient, how the invoice is taxed and the amounts per line, the Buchung
/// in the books and the PDF that proves it, and who issued it when.
/// </summary>
public sealed record RechnungAusstellung(
    RechnungNummer Nummer,
    DateOnly Rechnungsdatum,
    DateOnly FaelligAm,
    RechnungEmpfaenger Empfaenger,
    UmsatzsteuerStatus Umsatzsteuer,
    string? Befreiungshinweis,
    Rechnungsbetraege Betraege,
    Guid BuchungId,
    Guid? BelegId,
    Confirmation Confirmation);

/// <summary>
/// An outgoing invoice of a Mandant (requirements H-01 to H-14).
/// </summary>
/// <remarks>
/// <para>
/// A draft has no number and may be changed and deleted freely. Issuing gives it the next number of its year and fixes
/// every field, every line and its amounts at once (§ 11 Abs. 1 Z 3 lit. h UStG: the number is given once); from then on
/// only the payment (<see cref="BezahltAm"/>), the last reminder and the mark „storniert“ change. The database guard
/// refuses everything else also for code that goes around this class.
/// </para>
/// <para>
/// A correction is a Stornorechnung: its own number, the negated amounts, a reference to the original
/// (<see cref="StornoVonId"/>); the original stays and is marked <see cref="RechnungStatus.Storniert"/>. A corrected
/// invoice is then a new draft prepared from the original (<see cref="KorrekturVonId"/>).
/// </para>
/// </remarks>
public sealed class Rechnung : IBuchhaltungsdaten
{
    public const int MaxPositionen = 100;
    public const int NummerMaxLength = Limits.Number;

    private readonly List<RechnungPosition> _positionen = [];

    private Rechnung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public RechnungArt Art { get; private set; }

    public RechnungStatus Status { get; private set; }

    /// <summary>Null while a draft.</summary>
    public string? Nummer { get; private set; }

    /// <summary>The year of the number range the number belongs to.</summary>
    public int? NummerJahr { get; private set; }

    /// <summary>The running number within the year; null for a taken-over number that does not fit the pattern.</summary>
    public int? NummerLaufend { get; private set; }

    /// <summary>The day of issue (Ausstellungsdatum, § 11 Abs. 1 Z 3 lit. g UStG); on a draft the day it is meant to be issued.</summary>
    public DateOnly? Rechnungsdatum { get; private set; }

    public DateOnly? LeistungVon { get; private set; }

    /// <summary>The last day of the service period; the Leistungsdatum of the Buchung.</summary>
    public DateOnly? LeistungBis { get; private set; }

    public Guid? GeschaeftspartnerId { get; private set; }

    /// <summary>A short line under the title, for example „Vermittlungsprovision Dezember 2026“.</summary>
    public string? Betreff { get; private set; }

    /// <summary>A free text printed below the lines.</summary>
    public string? Text { get; private set; }

    /// <summary>
    /// Whether the PDF prints the small line with order number, order sum and rate under a commission line („Auftrag A-77 ·
    /// Auftragssumme … · Provision 3 %“). The details stay stored on the lines either way; fixed with issuing like every field.
    /// </summary>
    public bool AuftragsangabenDrucken { get; private set; } = true;

    public string? EmpfaengerName { get; private set; }

    public string? EmpfaengerZusatz { get; private set; }

    public string? EmpfaengerStrasse { get; private set; }

    public string? EmpfaengerPlz { get; private set; }

    public string? EmpfaengerOrt { get; private set; }

    public string? EmpfaengerLand { get; private set; }

    public string? EmpfaengerUid { get; private set; }

    /// <summary>How the invoice was taxed on its day: Kleinunternehmer (no tax, the note) or Regelbesteuerung.</summary>
    public UmsatzsteuerStatus? Umsatzsteuer { get; private set; }

    /// <summary>The note on the exemption printed on an invoice of a Kleinunternehmer, as the rule set of its year words it.</summary>
    public string? Befreiungshinweis { get; private set; }

    public decimal? SummeNetto { get; private set; }

    public decimal? SummeUmsatzsteuer { get; private set; }

    public decimal? SummeBrutto { get; private set; }

    /// <summary>The due day; on a draft the one it is meant to be issued with.</summary>
    public DateOnly? FaelligAm { get; private set; }

    /// <summary>The Einnahme-Buchung issuing created; a Stornorechnung has the Storno of that Buchung.</summary>
    public Guid? BuchungId { get; private set; }

    /// <summary>The PDF of the invoice among the Belege, laid to <see cref="BuchungId"/>.</summary>
    public Guid? BelegId { get; private set; }

    /// <summary>Set on a Stornorechnung: the invoice it cancels.</summary>
    public Guid? StornoVonId { get; private set; }

    /// <summary>Set on a draft prepared from a cancelled invoice to correct it.</summary>
    public Guid? KorrekturVonId { get; private set; }

    /// <summary>Written outside the application and taken over with its number (requirement H-12).</summary>
    public bool Uebernommen { get; private set; }

    /// <summary>
    /// A correction issued with the payment of its paid original (<see cref="KorrekturVonId"/>) carried over: no money moved,
    /// the Stornorechnung of the original counts as settled and this invoice as paid on that day.
    /// </summary>
    public bool ZahlungUebertragen { get; private set; }

    /// <summary>The day the full amount arrived (for a Stornorechnung: the day it was paid back).</summary>
    public DateOnly? BezahltAm { get; private set; }

    public Zahlungsweg? Zahlungsweg { get; private set; }

    public DateOnly? LetzteErinnerungAm { get; private set; }

    public DateTimeOffset? AusgestelltAm { get; private set; }

    public Guid? AusgestelltVon { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Grows with every change; a save based on an older version is refused.</summary>
    public int Version { get; private set; }

    /// <summary>In the order entered.</summary>
    public IReadOnlyList<RechnungPosition> Positionen => [.. _positionen.OrderBy(position => position.Nr)];

    public bool IsEntwurf => Status == RechnungStatus.Entwurf;

    public string DisplayLabel => Nummer is { } nummer
        ? (Art == RechnungArt.Stornorechnung ? $"Stornorechnung {nummer}" : $"Rechnung {nummer}")
        : "Rechnungsentwurf";

    public static IReadOnlyList<FieldError> Validate(RechnungData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Day("leistungVon", data.LeistungVon, required: false)
            .Day("leistungBis", data.LeistungBis, required: false)
            .Day("rechnungsdatum", data.Rechnungsdatum, required: false)
            .Day("faelligAm", data.FaelligAm, required: false)
            .Optional("betreff", data.Betreff, Limits.Text)
            .Optional("text", data.Text, Limits.Note);
        if (data is { LeistungVon: { } von, LeistungBis: { } bis } && von > bis)
        {
            check.Add("leistungBis", FieldErrorCode.Inconsistent);
        }

        if (data is { Rechnungsdatum: { } datum, FaelligAm: { } faellig } && faellig < datum)
        {
            check.Add("faelligAm", FieldErrorCode.Inconsistent);
        }

        var positionen = data.Positionen ?? [];
        if (positionen.Count > MaxPositionen)
        {
            check.Add("positionen", FieldErrorCode.TooMany, MaxPositionen);
        }

        for (var index = 0; index < positionen.Count; index++)
        {
            var prefix = string.Create(CultureInfo.InvariantCulture, $"positionen.{index}");
            if (positionen[index] is { } position)
            {
                RechnungPosition.Validate(position, prefix, check);
            }
            else
            {
                check.Add(prefix, FieldErrorCode.Required);
            }
        }

        var faelle = positionen.OfType<RechnungPositionData>().Select(position => position.VermittlungsfallId).OfType<Guid>().ToList();
        if (faelle.Count != faelle.Distinct().Count())
        {
            // One line per case: a case is invoiced once.
            check.Add("positionen", FieldErrorCode.Duplicate);
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(RechnungData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.GeschaeftspartnerId is { } partnerId)
        {
            references.Add(new Reference("geschaeftspartnerId", typeof(Geschaeftspartner), partnerId));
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

    public static Rechnung Entwurf(Guid id, Guid mandantId, RechnungData data, DateTimeOffset now)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("An invoice needs its ID and its Mandant.", nameof(id));
        }

        ThrowIfInvalid(Validate(data));
        var rechnung = new Rechnung { Id = id, MandantId = mandantId, Art = RechnungArt.Rechnung, Status = RechnungStatus.Entwurf, CreatedAt = now };
        rechnung.Apply(data);
        return rechnung;
    }

    /// <summary>
    /// A new draft prepared from <paramref name="original"/> to correct it after its Stornorechnung: the same customer,
    /// period, texts and lines, cases included (the Stornorechnung freed them).
    /// </summary>
    public static Rechnung Korrekturentwurf(Guid id, Rechnung original, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Art != RechnungArt.Rechnung || original.IsEntwurf)
        {
            throw new RuleViolationException(RuleViolation.RechnungFalscherStatus, "Only an issued invoice is corrected.");
        }

        // A correction gets its own dates when it is issued.
        var entwurf = Entwurf(id, original.MandantId, original.ToData() with { Rechnungsdatum = null, FaelligAm = null }, now);
        entwurf.KorrekturVonId = original.Id;
        return entwurf;
    }

    public void ChangeEntwurf(RechnungData data)
    {
        EnsureEntwurf();
        ThrowIfInvalid(Validate(data));
        Apply(data);
        Version++;
    }

    /// <summary>Only a draft is deleted; an issued invoice stays with its number for good.</summary>
    public void EnsureDeletable() => EnsureEntwurf();

    /// <summary>
    /// A taken-over invoice that is not cancelled may be withdrawn when it was taken over by mistake (a wrong number): it never
    /// came from this application, so its number was never given here. Whether anything was issued after it, or its Buchung is
    /// reported, is for the caller to check.
    /// </summary>
    public void EnsureZuruecknehmbar()
    {
        if (!Uebernommen || Art != RechnungArt.Rechnung || Status is not (RechnungStatus.Ausgestellt or RechnungStatus.Bezahlt))
        {
            throw Falsch("Only a taken-over invoice that is not cancelled is withdrawn.");
        }
    }

    /// <summary>
    /// Draft → Ausgestellt. The lines must be complete (text, Steuerschlüssel, Kategorie) and the amounts must be those of
    /// these lines; customer and service period must be given. Checking the mandatory details as a whole is the job of
    /// <see cref="Pflichtangaben"/> before; this guards the invariants.
    /// </summary>
    public void Ausstellen(RechnungAusstellung ausstellung)
    {
        ArgumentNullException.ThrowIfNull(ausstellung);
        EnsureEntwurf();
        Festschreiben(ausstellung);
        Status = RechnungStatus.Ausgestellt;
        Version++;
    }

    /// <summary>
    /// An invoice written outside the application, taken over with its number (requirement H-12): issued as of its own
    /// date, paid when <paramref name="bezahltAm"/> is given. It books like an issued one.
    /// </summary>
    public static Rechnung Uebernehmen(Guid id, Guid mandantId, RechnungData data, RechnungAusstellung ausstellung, DateOnly? bezahltAm, Zahlungsweg zahlungsweg, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ausstellung);
        var rechnung = Entwurf(id, mandantId, data, now);
        rechnung.Uebernommen = true;
        rechnung.Festschreiben(ausstellung);
        rechnung.Status = RechnungStatus.Ausgestellt;
        if (bezahltAm is { } am)
        {
            rechnung.Bezahlen(am, zahlungsweg);
        }

        return rechnung;
    }

    /// <summary>
    /// The Stornorechnung of <paramref name="original"/>: the same recipient, period and lines with negated amounts, its own
    /// number and date. The original is marked separately (<see cref="Stornieren"/>), in the same save.
    /// </summary>
    public static Rechnung Storno(Guid id, Rechnung original, RechnungNummer nummer, DateOnly datum, string? text, Guid buchungId, Guid? belegId, Confirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(nummer);
        if (original.Art != RechnungArt.Rechnung || original.Status is not (RechnungStatus.Ausgestellt or RechnungStatus.Bezahlt))
        {
            throw new RuleViolationException(RuleViolation.RechnungFalscherStatus, "Only an issued invoice that is not cancelled gets a Stornorechnung.");
        }

        if (id == Guid.Empty || id == original.Id)
        {
            throw new ArgumentException("A Stornorechnung is an invoice of its own and needs its own ID.", nameof(id));
        }

        var check = new Checker().Optional("text", text, Limits.Note).Day("datum", datum, required: true);
        ThrowIfInvalid(check.Errors);
        if (datum < original.Rechnungsdatum)
        {
            throw new ArgumentException("A Stornorechnung is not dated before the invoice it cancels.", nameof(datum));
        }

        var storno = new Rechnung
        {
            Id = id,
            MandantId = original.MandantId,
            Art = RechnungArt.Stornorechnung,
            Status = RechnungStatus.Ausgestellt,
            StornoVonId = original.Id,
            GeschaeftspartnerId = original.GeschaeftspartnerId,
            LeistungVon = original.LeistungVon,
            LeistungBis = original.LeistungBis,
            Betreff = original.Betreff,
            Text = Checker.Clean(text),
            AuftragsangabenDrucken = original.AuftragsangabenDrucken,
            EmpfaengerName = original.EmpfaengerName,
            EmpfaengerZusatz = original.EmpfaengerZusatz,
            EmpfaengerStrasse = original.EmpfaengerStrasse,
            EmpfaengerPlz = original.EmpfaengerPlz,
            EmpfaengerOrt = original.EmpfaengerOrt,
            EmpfaengerLand = original.EmpfaengerLand,
            EmpfaengerUid = original.EmpfaengerUid,
            Umsatzsteuer = original.Umsatzsteuer,
            Befreiungshinweis = original.Befreiungshinweis,
            SummeNetto = -original.SummeNetto,
            SummeUmsatzsteuer = -original.SummeUmsatzsteuer,
            SummeBrutto = -original.SummeBrutto,
            Nummer = nummer.Text,
            NummerJahr = nummer.Jahr,
            NummerLaufend = nummer.Laufend,
            Rechnungsdatum = datum,
            FaelligAm = datum,
            BuchungId = buchungId,
            BelegId = belegId,
            AusgestelltAm = confirmation.At,
            AusgestelltVon = confirmation.UserId,
            CreatedAt = confirmation.At,
        };
        storno._positionen.AddRange(original.Positionen.Select(position => RechnungPosition.Negated(id, position)));
        return storno;
    }

    /// <summary>The figures of the issued invoice from its stored lines; null for a draft (its figures depend on the day it is issued).</summary>
    public Rechnungsbetraege? Betraege() =>
        IsEntwurf
            ? null
            : Rechnungsbetraege.Aus([.. Positionen.Select(position => new RechnungsPositionBetrag(position.Netto, position.SteuersatzProzent ?? 0m, position.Umsatzsteuer ?? 0m, position.Brutto ?? position.Netto))]);

    /// <summary>
    /// Marks a correction draft to be issued with the payment of its original carried over; only a correction, only while a
    /// draft (the mark is fixed with issuing).
    /// </summary>
    public void ZahlungUebertragenVermerken()
    {
        EnsureEntwurf();
        if (KorrekturVonId is null)
        {
            throw Falsch("Only the correction of a cancelled invoice takes over its payment.");
        }

        ZahlungUebertragen = true;
    }

    /// <summary>Ausgestellt → Bezahlt: the full amount arrived on <paramref name="am"/>; for a Stornorechnung it was paid back.</summary>
    public void Bezahlen(DateOnly am, Zahlungsweg zahlungsweg)
    {
        if (Status != RechnungStatus.Ausgestellt)
        {
            throw Falsch("Only an issued invoice that is not paid or cancelled is paid.");
        }

        var check = new Checker().Day("bezahltAm", am, required: true).Defined("zahlungsweg", (Zahlungsweg?)zahlungsweg);
        ThrowIfInvalid(check.Errors);
        if (zahlungsweg == Buchhaltung.Zahlungsweg.Entnahme)
        {
            throw new ArgumentException("An invoice is paid with money, never by an Entnahme.", nameof(zahlungsweg));
        }

        // A customer may pay before the invoice is written (on the order); the screen says so, the books take the real day.
        Status = RechnungStatus.Bezahlt;
        BezahltAm = am;
        Zahlungsweg = zahlungsweg;
        Version++;
    }

    /// <summary>Bezahlt → Ausgestellt: the payment was confirmed by mistake.</summary>
    public void ZahlungZuruecknehmen()
    {
        if (Status != RechnungStatus.Bezahlt)
        {
            throw Falsch("Only a paid invoice that is not cancelled has a payment to take back.");
        }

        Status = RechnungStatus.Ausgestellt;
        BezahltAm = null;
        Zahlungsweg = null;
        Version++;
    }

    /// <summary>Ausgestellt or Bezahlt → Storniert, together with its Stornorechnung. The payment, if any, stays recorded.</summary>
    public void Stornieren()
    {
        if (Art != RechnungArt.Rechnung || Status is not (RechnungStatus.Ausgestellt or RechnungStatus.Bezahlt))
        {
            throw Falsch("Only an issued invoice that is not cancelled is cancelled.");
        }

        Status = RechnungStatus.Storniert;
        Version++;
    }

    /// <summary>A payment reminder for this invoice was written on <paramref name="am"/>.</summary>
    public void ErinnerungVermerken(DateOnly am)
    {
        if (Art != RechnungArt.Rechnung || Status != RechnungStatus.Ausgestellt)
        {
            throw Falsch("Only an open invoice is reminded of.");
        }

        LetzteErinnerungAm = am;
        Version++;
    }

    public RechnungData ToData() =>
        new(GeschaeftspartnerId, LeistungVon, LeistungBis, Betreff, Text, [.. Positionen.Select(position => position.ToData())], Rechnungsdatum, FaelligAm, AuftragsangabenDrucken);

    private void Festschreiben(RechnungAusstellung ausstellung)
    {
        var positionen = Positionen;
        if (GeschaeftspartnerId is null || LeistungBis is null || positionen.Count == 0)
        {
            throw new ArgumentException("An issued invoice names its customer, its service period and at least one line.", nameof(ausstellung));
        }

        if (positionen.Any(position => position.Bezeichnung is null || position.Steuerschluessel is null || position.KategorieId is null))
        {
            throw new ArgumentException("Every line of an issued invoice says what it is for and how it is taxed and booked.", nameof(ausstellung));
        }

        if (ausstellung.Betraege.Positionen.Count != positionen.Count)
        {
            throw new ArgumentException("The amounts belong to other lines.", nameof(ausstellung));
        }

        if (ausstellung.Confirmation.UserId == Guid.Empty || ausstellung.BuchungId == Guid.Empty)
        {
            throw new ArgumentException("An invoice is issued by a person and booked.", nameof(ausstellung));
        }

        if (ausstellung.Nummer.Text.Length is 0 or > NummerMaxLength)
        {
            throw new ArgumentException("The number of an invoice has between 1 and 40 characters.", nameof(ausstellung));
        }

        if (ausstellung.FaelligAm < ausstellung.Rechnungsdatum)
        {
            throw new ArgumentException("An invoice is not due before its date.", nameof(ausstellung));
        }

        for (var index = 0; index < positionen.Count; index++)
        {
            positionen[index].Festschreiben(ausstellung.Betraege.Positionen[index]);
        }

        var empfaenger = ausstellung.Empfaenger;
        Nummer = ausstellung.Nummer.Text;
        NummerJahr = ausstellung.Nummer.Jahr;
        NummerLaufend = ausstellung.Nummer.Laufend;
        Rechnungsdatum = ausstellung.Rechnungsdatum;
        FaelligAm = ausstellung.FaelligAm;
        EmpfaengerName = empfaenger.Name;
        EmpfaengerZusatz = empfaenger.Zusatz;
        EmpfaengerStrasse = empfaenger.Strasse;
        EmpfaengerPlz = empfaenger.Plz;
        EmpfaengerOrt = empfaenger.Ort;
        EmpfaengerLand = empfaenger.Land;
        EmpfaengerUid = empfaenger.Uid;
        Umsatzsteuer = ausstellung.Umsatzsteuer;
        Befreiungshinweis = ausstellung.Befreiungshinweis;
        SummeNetto = ausstellung.Betraege.Netto;
        SummeUmsatzsteuer = ausstellung.Betraege.Umsatzsteuer;
        SummeBrutto = ausstellung.Betraege.Brutto;
        BuchungId = ausstellung.BuchungId;
        BelegId = ausstellung.BelegId;
        AusgestelltAm = ausstellung.Confirmation.At;
        AusgestelltVon = ausstellung.Confirmation.UserId;
    }

    private void Apply(RechnungData data)
    {
        GeschaeftspartnerId = data.GeschaeftspartnerId;
        LeistungVon = data.LeistungVon;
        LeistungBis = data.LeistungBis;
        Betreff = Checker.Clean(data.Betreff);
        Text = Checker.Clean(data.Text);
        Rechnungsdatum = data.Rechnungsdatum;
        FaelligAm = data.FaelligAm;
        AuftragsangabenDrucken = data.AuftragsangabenDrucken;

        // Lines are changed in place by their number, so that the change log shows what changed in each.
        _positionen.Sort((left, right) => left.Nr.CompareTo(right.Nr));
        var lines = data.Positionen ?? [];
        for (var index = 0; index < lines.Count; index++)
        {
            if (index < _positionen.Count)
            {
                _positionen[index].Apply(lines[index]);
            }
            else
            {
                _positionen.Add(RechnungPosition.Create(MandantId, Id, index + 1, lines[index]));
            }
        }

        if (_positionen.Count > lines.Count)
        {
            _positionen.RemoveRange(lines.Count, _positionen.Count - lines.Count);
        }
    }

    private void EnsureEntwurf()
    {
        if (!IsEntwurf)
        {
            throw new RuleViolationException(RuleViolation.RechnungAusgestellt, $"{DisplayLabel} is issued and never changes again; a correction is a Stornorechnung.");
        }
    }

    private static RuleViolationException Falsch(string message) => new(RuleViolation.RechnungFalscherStatus, message);

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The invoice is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }
}
