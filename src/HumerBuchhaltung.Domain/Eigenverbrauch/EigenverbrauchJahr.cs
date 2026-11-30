using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Eigenverbrauch;

/// <summary>
/// The Eigenverbrauch of one Standort in one year: the value of the PV electricity the household
/// used itself, which the business states as income. Holds the quantities with their sources
/// (<see cref="Quellen"/>), the supplier's invoices (<see cref="Rechnungszeilen"/>: the price of the valuation by the
/// purchase price, otherwise for comparison), the settings of the valuation – an own value per kWh
/// (<see cref="EigenerWert"/>) or the purchase price –, and once taken over into the books the result and the Buchung.
/// </summary>
/// <remarks>
/// <para>
/// One record per Mandant, year and Standort (the database refuses a second). Only the site with
/// the house meter is concerned; the kWp of its plants come from the Stammdaten
/// (<see cref="TechnischeAnlage.PowerKwp"/>) and last year's figures from last year's record, so
/// neither is stored here.
/// </para>
/// <para>
/// The record is an aggregate: sources and invoice lines are added, changed, chosen and removed
/// through it, and every such change raises <see cref="Version"/>, which guards against lost
/// updates of the whole year. Choosing: the first source of a quantity is chosen by itself; with
/// several, exactly the one a person chose counts; removing the chosen one of two leaves the other chosen.
/// </para>
/// <para>
/// Taking over (<see cref="Uebernehmen"/>) stores the result, a snapshot of the whole calculation
/// and the Buchung it created. From then on nothing of the year changes – neither settings nor
/// sources nor invoice lines – until the transfer is taken back (<see cref="UebernahmeZuruecknehmen"/>),
/// which the service allows only while the Buchung can still be taken back. The PDF annex can be
/// added once after the transfer.
/// </para>
/// </remarks>
public sealed class EigenverbrauchJahr : IBuchhaltungsdaten
{
    /// <summary>The text column that keeps the parameters of the valuation (<see cref="EigenerWert"/>) as JSON.</summary>
    public const int MethodeParameterMaxLength = 4000;

    /// <summary>Where an own value per kWh comes from, in a few words; short enough to fit its column in any spelling.</summary>
    public const int EigenerWertQuelleMaxLength = 200;

    /// <summary>An own value per kWh: more than 0 and below 100 Cent, at most three decimals.</summary>
    public const decimal EigenerWertMaxCent = 100m;

    public const int EigenerWertCentDecimalPlaces = 3;

    /// <summary>Price per kWh is kept to six decimals (decimal(9,6)): finer than any invoice prints it.</summary>
    public const int PreisDecimalPlaces = 6;

    public const string StandardBegruendungPreisbestandteile =
        "Startwert: nur der Energiepreis laut Lieferantenrechnungen, ohne Grundpreis, Netzentgelte und Abgaben. " +
        "Diese fallen für den Netzanschluss an und würden auch ohne die Photovoltaikanlage bezahlt.";

    public const string StandardBegruendungUmsatzsteuer =
        "Bisher ohne Umsatzsteuer erklärt. Ob auf den Eigenverbrauch Umsatzsteuer anfällt, ist eine offene Frage an den Steuerberater.";

    /// <summary>The line of the Einnahmen-Ausgaben-Rechnung the Eigenverbrauch goes into.</summary>
    public const string Auswertungszeile = "Eigenverbrauch";

    /// <summary>
    /// The Steuerschlüssel of the rule sets for the stated choice „no Umsatzsteuer“: an Einnahme without rate
    /// that feeds no Kennzahl, so the UVA stays untouched. The taxable choice names its key in <see cref="Steuerschluessel"/>.
    /// </summary>
    public const string SteuerschluesselOhneUmsatzsteuer = "EVohneUSt";

    /// <summary>The Steuerschlüssel of the rule sets for the taxable Eigenverbrauch at 20 %: Kennzahl 001 and 022.</summary>
    public const string SteuerschluesselMitUmsatzsteuer = "EVUSt20";

    private readonly List<EigenverbrauchQuelle> _quellen = [];
    private readonly List<EigenverbrauchRechnungszeile> _rechnungszeilen = [];

    private EigenverbrauchJahr()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public int Jahr { get; private set; }

    /// <summary>The site with the house meter.</summary>
    public Guid StandortId { get; private set; }

    public Bewertungsmethode Methode { get; private set; }

    /// <summary>
    /// The own value per kWh of <see cref="Bewertungsmethode.EigenerWert"/>, null while none is entered and for another
    /// valuation. Kept as JSON in the text column for the parameters of the method.
    /// </summary>
    public EigenverbrauchEigenerWert? EigenerWert { get; private set; }

    public Preisbestandteile Preisbestandteile { get; private set; }

    /// <summary>Why exactly these price parts count: documented, because the choice changes the result.</summary>
    public string PreisbestandteileBegruendung { get; private set; } = string.Empty;

    public EigenverbrauchUmsatzsteuer Umsatzsteuer { get; private set; }

    /// <summary>The Steuerschlüssel of an Einnahme when the Eigenverbrauch is subject to Umsatzsteuer; otherwise empty.</summary>
    public string? Steuerschluessel { get; private set; }

    public string UmsatzsteuerBegruendung { get; private set; } = string.Empty;

    public string? Note { get; private set; }

    /// <summary>When the year was taken over into the books; null while it is open.</summary>
    public DateTimeOffset? UebernommenAm { get; private set; }

    public Guid? UebernommenVon { get; private set; }

    /// <summary>The Einnahme „Eigenverbrauch“ the transfer created in the Einnahmen-Ausgaben-Rechnung.</summary>
    public Guid? BuchungId { get; private set; }

    /// <summary>The result as taken over: self-consumed kWh.</summary>
    public decimal? ErgebnisKwh { get; private set; }

    /// <summary>The result as taken over: the price per kWh, net, the amount was calculated with (own value or purchase price, rounded).</summary>
    public decimal? ErgebnisPreis { get; private set; }

    public decimal? ErgebnisNetto { get; private set; }

    public decimal? ErgebnisUmsatzsteuer { get; private set; }

    public decimal? ErgebnisBrutto { get; private set; }

    /// <summary>The whole calculation as taken over; null while the year is open.</summary>
    public EigenverbrauchSnapshot? Snapshot { get; private set; }

    /// <summary>The stored PDF annex of the calculation (an <c>IDocumentStore</c> name), once it exists.</summary>
    public string? AnhangDocumentId { get; private set; }

    /// <summary>Grows with every change of the year, its sources and invoice lines.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<EigenverbrauchQuelle> Quellen => _quellen;

    public IReadOnlyList<EigenverbrauchRechnungszeile> Rechnungszeilen => _rechnungszeilen;

    public bool IsUebernommen => UebernommenAm is not null;

    /// <summary>The result as taken over, null while the year is open.</summary>
    public EigenverbrauchErgebnis? Ergebnis =>
        IsUebernommen ? new EigenverbrauchErgebnis(ErgebnisKwh!.Value, ErgebnisPreis!.Value, ErgebnisNetto!.Value, ErgebnisUmsatzsteuer!.Value, ErgebnisBrutto!.Value) : null;

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Eigenverbrauch {Jahr}");

    /// <summary>The kWh of the chosen source of <paramref name="menge"/>, or null while none is chosen.</summary>
    public decimal? MengeKwh(EigenverbrauchMenge menge) => GewaehlteQuelle(menge)?.Kwh;

    /// <summary>Consumption of the site: Zukauf + Erzeugung − Verkauf, or null while a quantity has no chosen source.</summary>
    public decimal? Standortverbrauch =>
        MengeKwh(EigenverbrauchMenge.Zukauf) is { } zukauf && MengeKwh(EigenverbrauchMenge.Erzeugung) is { } erzeugung && MengeKwh(EigenverbrauchMenge.Verkauf) is { } verkauf
            ? zukauf + erzeugung - verkauf
            : null;

    /// <summary>Self-consumed PV electricity: Erzeugung − Verkauf, or null while one of them has no chosen source.</summary>
    public decimal? EigenverbrauchKwh =>
        MengeKwh(EigenverbrauchMenge.Erzeugung) is { } erzeugung && MengeKwh(EigenverbrauchMenge.Verkauf) is { } verkauf ? erzeugung - verkauf : null;

    public EigenverbrauchQuelle? GewaehlteQuelle(EigenverbrauchMenge menge) =>
        _quellen.FirstOrDefault(quelle => quelle.Menge == menge && quelle.Gewaehlt);

    /// <summary>
    /// Whether <paramref name="kategorie"/> can take the Eigenverbrauch of <paramref name="jahr"/>: an Einnahme
    /// in use, entered in the books, that feeds the line <see cref="Auswertungszeile"/> in that year.
    /// </summary>
    public static bool IstEigenverbrauchKategorie(Kategorie kategorie, int jahr)
    {
        ArgumentNullException.ThrowIfNull(kategorie);
        return kategorie is { Kind: KategorieKind.Einnahme, IsActive: true, NichtAnsetzbar: false }
            && kategorie.AuswertungszeileFor(jahr) == Auswertungszeile;
    }

    public static IReadOnlyList<FieldError> Validate(EigenverbrauchJahrData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Defined("methode", data.Methode)
            .Optional("eigenerWertQuelle", data.EigenerWertQuelle, EigenerWertQuelleMaxLength)
            .Required("preisbestandteileBegruendung", data.PreisbestandteileBegruendung, Limits.Note)
            .Defined("umsatzsteuer", data.Umsatzsteuer)
            .Required("umsatzsteuerBegruendung", data.UmsatzsteuerBegruendung, Limits.Note)
            .Optional("note", data.Note, Limits.Note);

        // An own value comes with its source, and the other way round; without both the year has no value yet. The
        // purchase price has no own value.
        var quelle = Checker.Clean(data.EigenerWertQuelle);
        if (data.Methode == Bewertungsmethode.EigenerWert)
        {
            if (data.EigenerWertCent is { } cent && (cent <= 0m || cent >= EigenerWertMaxCent))
            {
                check.Add("eigenerWertCent", FieldErrorCode.OutOfRange);
            }
            else if (data.EigenerWertCent is { } genau && genau != decimal.Round(genau, EigenerWertCentDecimalPlaces))
            {
                check.Add("eigenerWertCent", FieldErrorCode.InvalidValue);
            }
            else if (data.EigenerWertCent is null && quelle is not null)
            {
                check.Add("eigenerWertCent", FieldErrorCode.Required);
            }

            if (data.EigenerWertCent is not null && quelle is null)
            {
                check.Add("eigenerWertQuelle", FieldErrorCode.Required);
            }
        }
        else if (data.EigenerWertCent is not null || quelle is not null)
        {
            check.Add(data.EigenerWertCent is not null ? "eigenerWertCent" : "eigenerWertQuelle", FieldErrorCode.Inconsistent);
        }

        const Preisbestandteile Alle = Preisbestandteile.Energiepreis | Preisbestandteile.Grundpreis | Preisbestandteile.Netzentgelte | Preisbestandteile.AbgabenUndSteuern;
        if (data.Preisbestandteile is not { } teile || teile == 0)
        {
            check.Add("preisbestandteile", FieldErrorCode.Required);
        }
        else if ((teile & ~Alle) != 0)
        {
            check.Add("preisbestandteile", FieldErrorCode.InvalidValue);
        }

        var code = Checker.Clean(data.Steuerschluessel);
        if (data.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig && code is null)
        {
            check.Add("steuerschluessel", FieldErrorCode.Required);
        }
        else if (data.Umsatzsteuer == EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer && code is not null)
        {
            check.Add("steuerschluessel", FieldErrorCode.Inconsistent);
        }
        else if (code is not null && !SteuerschluesselCode.IsWellFormed(code))
        {
            check.Add("steuerschluessel", FieldErrorCode.InvalidValue);
        }

        return check.Errors;
    }

    /// <summary>The year and site with its settings, without sources and invoices yet.</summary>
    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public static EigenverbrauchJahr Create(Guid id, Guid mandantId, int jahr, Guid standortId, EigenverbrauchJahrData data)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || standortId == Guid.Empty)
        {
            throw new ArgumentException("The Eigenverbrauch of a year needs its ID, its Mandant and its Standort.", nameof(id));
        }

        ThrowIfInvalid([.. new Checker().Year("jahr", jahr).Errors, .. Validate(data)]);
        var record = new EigenverbrauchJahr { Id = id, MandantId = mandantId, Jahr = jahr, StandortId = standortId };
        record.Apply(data);
        return record;
    }

    /// <summary>A person's change of the settings; it confirms an own value carried over from last year.</summary>
    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public void Change(EigenverbrauchJahrData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        EnsureOffen();
        ThrowIfInvalid(Validate(data));
        Apply(data with { EigenerWertZuPruefen = false });
        Version++;
    }

    /// <summary>Adds a source; the first of its quantity is chosen by itself.</summary>
    /// <param name="data">An input that passed <see cref="EigenverbrauchQuelle.Validate"/> for this year.</param>
    public EigenverbrauchQuelle AddQuelle(Guid id, EigenverbrauchQuelleData data)
    {
        EnsureOffen();
        ThrowIfInvalid(EigenverbrauchQuelle.Validate(data, Jahr));
        var quelle = EigenverbrauchQuelle.Create(id, this, data);
        _quellen.Add(quelle);
        KeepOneChosen();
        Version++;
        return quelle;
    }

    /// <summary>Changes a source. Moved to another quantity, it stays chosen there only if that quantity had none.</summary>
    public void ChangeQuelle(Guid quelleId, EigenverbrauchQuelleData data)
    {
        EnsureOffen();
        ThrowIfInvalid(EigenverbrauchQuelle.Validate(data, Jahr));
        var quelle = Quelle(quelleId);
        if (quelle.Gewaehlt && data.Menge != quelle.Menge && GewaehlteQuelle(data.Menge!.Value) is not null)
        {
            quelle.SetGewaehlt(false);
        }

        quelle.Apply(data);
        KeepOneChosen();
        Version++;
    }

    public void RemoveQuelle(Guid quelleId)
    {
        EnsureOffen();
        _quellen.Remove(Quelle(quelleId));
        KeepOneChosen();
        Version++;
    }

    /// <summary>Makes <paramref name="quelleId"/> the valid figure of its quantity; the others of that quantity no longer count.</summary>
    public void WaehleQuelle(Guid quelleId)
    {
        EnsureOffen();
        var gewaehlt = Quelle(quelleId);
        foreach (var quelle in _quellen.Where(quelle => quelle.Menge == gewaehlt.Menge))
        {
            quelle.SetGewaehlt(quelle == gewaehlt);
        }

        Version++;
    }

    /// <param name="data">An input that passed <see cref="EigenverbrauchRechnungszeile.Validate"/> for this year, with its references found in the Mandant.</param>
    public EigenverbrauchRechnungszeile AddRechnungszeile(Guid id, EigenverbrauchRechnungszeileData data)
    {
        EnsureOffen();
        ThrowIfInvalid(EigenverbrauchRechnungszeile.Validate(data, Jahr));
        var zeile = EigenverbrauchRechnungszeile.Create(id, this, data);
        _rechnungszeilen.Add(zeile);
        Version++;
        return zeile;
    }

    public void ChangeRechnungszeile(Guid zeileId, EigenverbrauchRechnungszeileData data)
    {
        EnsureOffen();
        ThrowIfInvalid(EigenverbrauchRechnungszeile.Validate(data, Jahr));
        Rechnungszeile(zeileId).Apply(data);
        Version++;
    }

    public void RemoveRechnungszeile(Guid zeileId)
    {
        EnsureOffen();
        _rechnungszeilen.Remove(Rechnungszeile(zeileId));
        Version++;
    }

    /// <summary>
    /// Takes the year over into the books as <paramref name="buchungId"/>: stores the result and a
    /// snapshot of the whole calculation. Every quantity must have its chosen source, and the result
    /// must fit them: kWh = Erzeugung − Verkauf, net = kWh × price rounded to cents, gross = net + Umsatzsteuer,
    /// no Umsatzsteuer unless the year is subject to it.
    /// </summary>
    /// <param name="standortName">The name of the site, kept in the snapshot.</param>
    /// <param name="lieferantName">The name of a supplier by ID, kept in the snapshot.</param>
    public void Uebernehmen(EigenverbrauchErgebnis ergebnis, Guid buchungId, Confirmation confirmation, string? standortName, Func<Guid, string?> lieferantName)
    {
        ArgumentNullException.ThrowIfNull(ergebnis);
        ArgumentNullException.ThrowIfNull(lieferantName);
        EnsureOffen();
        if (Enum.GetValues<EigenverbrauchMenge>().Any(menge => GewaehlteQuelle(menge) is null))
        {
            throw new EigenverbrauchException(EigenverbrauchViolation.QuelleFehlt, "Every quantity needs a chosen source before the year can be taken over.");
        }

        if (buchungId == Guid.Empty || confirmation.UserId == Guid.Empty)
        {
            throw new ArgumentException("A transfer names its Buchung and the person who made it.", nameof(buchungId));
        }

        CheckErgebnis(ergebnis);
        UebernommenAm = confirmation.At;
        UebernommenVon = confirmation.UserId;
        BuchungId = buchungId;
        ErgebnisKwh = ergebnis.Kwh;
        ErgebnisPreis = ergebnis.Durchschnittspreis;
        ErgebnisNetto = ergebnis.BetragNetto;
        ErgebnisUmsatzsteuer = ergebnis.Umsatzsteuer;
        ErgebnisBrutto = ergebnis.BetragBrutto;
        Snapshot = new EigenverbrauchSnapshot(
            Jahr,
            StandortId,
            standortName,
            Methode,
            EigenerWert,
            Preisbestandteile,
            PreisbestandteileBegruendung,
            Umsatzsteuer,
            Steuerschluessel,
            UmsatzsteuerBegruendung,
            [.. _quellen.OrderBy(quelle => quelle.Menge).ThenBy(quelle => quelle.Id).Select(quelle => quelle.ToSnapshot())],
            [.. _rechnungszeilen.OrderBy(zeile => zeile.Von).ThenBy(zeile => zeile.Id).Select(zeile => zeile.ToSnapshot(lieferantName(zeile.LieferantId)))],
            ergebnis);
        Version++;
    }

    /// <summary>
    /// Takes the year over with the whole calculation of <see cref="EigenverbrauchRechner"/>: its result as
    /// in <see cref="Uebernehmen(EigenverbrauchErgebnis, Guid, Confirmation, string?, Func{Guid, string?})"/>,
    /// and the calculation with its findings kept in the snapshot, so that screen and annex keep saying the same.
    /// </summary>
    public void Uebernehmen(EigenverbrauchBerechnung berechnung, Guid buchungId, Confirmation confirmation, string? standortName, Func<Guid, string?> lieferantName)
    {
        ArgumentNullException.ThrowIfNull(berechnung);
        EnsureOffen();
        if (berechnung.Ergebnis is not { } ergebnis || berechnung.Fehlt.Count > 0)
        {
            throw new EigenverbrauchException(EigenverbrauchViolation.QuelleFehlt, "The calculation has no result yet; see what it lacks.");
        }

        if (berechnung.Jahr != Jahr)
        {
            throw new ArgumentException("The calculation belongs to another year.", nameof(berechnung));
        }

        Uebernehmen(ergebnis, buchungId, confirmation, standortName, lieferantName);
        Snapshot = Snapshot! with { Berechnung = berechnung };
    }

    /// <summary>Opens the year again: the result, the snapshot, the Buchung and the annex are gone. The service deletes the Buchung.</summary>
    public void UebernahmeZuruecknehmen()
    {
        if (!IsUebernommen)
        {
            throw new EigenverbrauchException(EigenverbrauchViolation.NichtUebernommen, "The year is not taken over; there is nothing to take back.");
        }

        UebernommenAm = null;
        UebernommenVon = null;
        BuchungId = null;
        ErgebnisKwh = null;
        ErgebnisPreis = null;
        ErgebnisNetto = null;
        ErgebnisUmsatzsteuer = null;
        ErgebnisBrutto = null;
        Snapshot = null;
        AnhangDocumentId = null;
        Version++;
    }

    /// <summary>Keeps the stored PDF annex of a taken-over year. Once there, it is not replaced.</summary>
    public void AnhangAblegen(string documentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        if (!IsUebernommen)
        {
            throw new EigenverbrauchException(EigenverbrauchViolation.NichtUebernommen, "Only a taken-over year has an annex.");
        }

        if (AnhangDocumentId is not null)
        {
            throw new EigenverbrauchException(EigenverbrauchViolation.AnhangVorhanden, "The annex is stored already and is not replaced.");
        }

        if (documentId.Length > Beleg.DocumentIdMaxLength)
        {
            throw new ArgumentException("The document name is too long.", nameof(documentId));
        }

        AnhangDocumentId = documentId;
        Version++;
    }

    /// <summary>A year can be deleted with its sources and invoices only while it is not taken over.</summary>
    public void EnsureDeletable() => EnsureOffen();

    public EigenverbrauchJahrData ToData() =>
        new(Methode, EigenerWert?.Cent, EigenerWert?.Quelle, Preisbestandteile, PreisbestandteileBegruendung, Umsatzsteuer, Steuerschluessel, UmsatzsteuerBegruendung, Note, EigenerWert?.ZuPruefen ?? false);

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The Eigenverbrauch is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }

    private void CheckErgebnis(EigenverbrauchErgebnis ergebnis)
    {
        var check = new Checker()
            .Kwh("kwh", ergebnis.Kwh, required: true)
            .Money("betragNetto", ergebnis.BetragNetto, required: true)
            .Money("umsatzsteuer", ergebnis.Umsatzsteuer, required: true)
            .Money("betragBrutto", ergebnis.BetragBrutto, required: true);
        if (ergebnis.Durchschnittspreis < 0 || ergebnis.Durchschnittspreis != decimal.Round(ergebnis.Durchschnittspreis, PreisDecimalPlaces) || ergebnis.Durchschnittspreis >= 1_000m)
        {
            check.Add("durchschnittspreis", FieldErrorCode.OutOfRange);
        }

        if (ergebnis.Kwh != EigenverbrauchKwh)
        {
            check.Add("kwh", FieldErrorCode.Inconsistent);
        }

        if (ergebnis.BetragNetto != MoneyRounding.ToCents(ergebnis.Kwh * ergebnis.Durchschnittspreis))
        {
            check.Add("betragNetto", FieldErrorCode.Inconsistent);
        }

        if (ergebnis.BetragBrutto != ergebnis.BetragNetto + ergebnis.Umsatzsteuer)
        {
            check.Add("betragBrutto", FieldErrorCode.AmountsDoNotAddUp);
        }

        if (Umsatzsteuer == EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer && ergebnis.Umsatzsteuer != 0m)
        {
            check.Add("umsatzsteuer", FieldErrorCode.Inconsistent);
        }

        ThrowIfInvalid(check.Errors);
    }

    private void Apply(EigenverbrauchJahrData data)
    {
        Methode = data.Methode!.Value;
        EigenerWert = data.EigenerWert;
        Preisbestandteile = data.Preisbestandteile!.Value;
        PreisbestandteileBegruendung = Checker.Clean(data.PreisbestandteileBegruendung)!;
        Umsatzsteuer = data.Umsatzsteuer!.Value;
        Steuerschluessel = Checker.Clean(data.Steuerschluessel);
        UmsatzsteuerBegruendung = Checker.Clean(data.UmsatzsteuerBegruendung)!;
        Note = Checker.Clean(data.Note);
    }

    /// <summary>A quantity with exactly one source counts with that one; with several, a person chooses.</summary>
    private void KeepOneChosen()
    {
        foreach (var menge in _quellen.GroupBy(quelle => quelle.Menge))
        {
            var quellen = menge.ToList();
            if (quellen.Count == 1)
            {
                quellen[0].SetGewaehlt(true);
            }
        }
    }

    private EigenverbrauchQuelle Quelle(Guid id) =>
        _quellen.Find(quelle => quelle.Id == id)
        ?? throw new EigenverbrauchException(EigenverbrauchViolation.Unbekannt, $"The source {id} does not belong to this year.");

    private EigenverbrauchRechnungszeile Rechnungszeile(Guid id) =>
        _rechnungszeilen.Find(zeile => zeile.Id == id)
        ?? throw new EigenverbrauchException(EigenverbrauchViolation.Unbekannt, $"The invoice line {id} does not belong to this year.");

    private void EnsureOffen()
    {
        if (IsUebernommen)
        {
            throw new EigenverbrauchException(
                EigenverbrauchViolation.Uebernommen,
                $"The Eigenverbrauch {Jahr} is taken over into the books and no longer changes; take the transfer back first.");
        }
    }
}
