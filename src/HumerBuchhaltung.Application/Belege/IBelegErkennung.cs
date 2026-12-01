namespace HumerBuchhaltung.Application.Belege;

/// <summary>
/// The service outside that reads a stored Beleg (Azure AI Content Understanding in operation, a
/// stand-in for the invented documents in demo mode). It only reads: what it returns is a neutral
/// result with confidence and place per value, never a Buchung and never a calculated tax amount.
/// What the application makes of it decides <see cref="BelegerkennungRegeln"/>.
/// </summary>
/// <remarks>
/// An implementation never writes the content of a document, a recognised value or a name into a
/// log: only the Beleg ID, the operation ID of the service, durations and status codes.
/// </remarks>
public interface IBelegErkennung
{
    /// <summary>Whether recognition is set up; when not, the feature is off and the Belegprüfung says so.</summary>
    bool IsAvailable { get; }

    /// <summary>The most pages one recognition reads; a longer document is refused before anything is sent.</summary>
    int MaxSeiten { get; }

    Task<BelegErkennungAntwort> ErkennenAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken);
}

/// <summary>A stored Beleg to read. <paramref name="Content"/> is read once while the call runs.</summary>
public sealed record BelegErkennungEingabe(Guid BelegId, string MediaType, string Sha256, long Size, Stream Content);

/// <summary>Why a recognition did not deliver a result; each one has a sentence the person can act on.</summary>
public enum BelegErkennungProblem
{
    /// <summary>No service is configured (endpoint, analyzer) or recognition is switched off.</summary>
    NichtEingerichtet,

    /// <summary>The service did not answer, answered with a server error or kept running too long; trying later may help.</summary>
    NichtErreichbar,

    /// <summary>The service refused the kind of file.</summary>
    FormatNichtUnterstuetzt,

    /// <summary>The document has more pages than one recognition reads.</summary>
    ZuVieleSeiten,

    /// <summary>The file is larger than recognition takes (<see cref="BelegerkennungRegeln.MaxBytes"/>).</summary>
    ZuGross,

    /// <summary>A kind of file the service does not read (WebP); refused before anything is sent.</summary>
    DateiartNichtUnterstuetzt,

    /// <summary>The service refused the request for another reason (permissions, analyzer missing); an administrator has to look.</summary>
    Abgelehnt,

    /// <summary>
    /// The model defaults of the resource (which deployment serves which model) could not be read or
    /// set, so no analyzer can be created; an administrator has to look (role, deployment names).
    /// </summary>
    StandardwerteNichtGesetzt,
}

/// <summary>The result, or why there is none.</summary>
public sealed record BelegErkennungAntwort(ErkannterBeleg? Beleg, BelegErkennungProblem? Problem)
{
    public static BelegErkennungAntwort Ok(ErkannterBeleg beleg) => new(beleg, null);

    public static BelegErkennungAntwort Failed(BelegErkennungProblem problem) => new(null, problem);
}

/// <summary>What kind of document the service took it for.</summary>
public enum ErkannteBelegart
{
    /// <summary>An invoice: the issuer supplies, the recipient pays.</summary>
    Rechnung,

    /// <summary>
    /// A credit note issued by the customer (Gutschrift im Sinn des § 11 Abs. 7 UStG): the issuer
    /// is the one who receives the supply and pays, for example the buyer of the electricity.
    /// </summary>
    Gutschrift,

    /// <summary>A till receipt, usually paid in cash or by card on the spot.</summary>
    Kassenbon,

    /// <summary>
    /// A credit note of a supplier: a Rechnungskorrektur, a credit for returned goods, the credit of an
    /// annual settlement. It reduces an Ausgabe and is booked as one with negative amounts.
    /// </summary>
    Lieferantengutschrift,

    /// <summary>No document to book: a reminder, a delivery note, an offer, a bank statement.</summary>
    Sonstiges,
}

/// <summary>Where a value stands: page (from 1) and, if known, the polygon around it in the unit of the page.</summary>
public sealed record ErkannteStelle(int Seite, IReadOnlyList<double>? Polygon = null);

/// <summary>A value as read, with the confidence of the service (0 to 1) and its place, where known.</summary>
public sealed record Erkannt<T>(T Wert, double? Konfidenz = null, ErkannteStelle? Stelle = null);

/// <summary>One line of the document as printed. Amounts as printed: the rate in percent (20, not 0.2).</summary>
public sealed record ErkanntePosition(
    Erkannt<string>? Bezeichnung = null,
    Erkannt<decimal>? Netto = null,
    Erkannt<decimal>? SteuersatzProzent = null,
    Erkannt<decimal>? Umsatzsteuer = null,
    Erkannt<decimal>? Brutto = null);

/// <summary>One line of the tax summary of the document: rate, net amount and tax for that rate.</summary>
public sealed record ErkannteSteuerzeile(
    Erkannt<decimal>? SteuersatzProzent = null,
    Erkannt<decimal>? Netto = null,
    Erkannt<decimal>? Umsatzsteuer = null);

/// <summary>
/// What a service read off a document, named after what the application needs, not after the
/// service. Every value may be missing; nothing here is guessed or calculated.
/// </summary>
public sealed record ErkannterBeleg
{
    /// <summary>Which service and model read it, for the record.</summary>
    public required string Quelle { get; init; }

    /// <summary>The pages the service read.</summary>
    public int? Seiten { get; init; }

    /// <summary>The pages the file has, as far as known before sending; more than <see cref="Seiten"/> means not all were read.</summary>
    public int? SeitenDerDatei { get; init; }

    /// <summary>How many documents the service found in the file; only the first is read.</summary>
    public int? AnzahlDokumente { get; init; }

    public Erkannt<ErkannteBelegart>? Belegart { get; init; }

    /// <summary>Who issued the document (on a Gutschrift: the customer who pays).</summary>
    public Erkannt<string>? AusstellerName { get; init; }

    public Erkannt<string>? AusstellerUid { get; init; }

    public Erkannt<string>? AusstellerAnschrift { get; init; }

    /// <summary>To whom it is addressed (on a Gutschrift: the one who supplied).</summary>
    public Erkannt<string>? EmpfaengerName { get; init; }

    public Erkannt<string>? EmpfaengerUid { get; init; }

    public Erkannt<string>? Belegnummer { get; init; }

    public Erkannt<DateOnly>? Belegdatum { get; init; }

    /// <summary>Start of the period of the supply, or the day of supply.</summary>
    public Erkannt<DateOnly>? LeistungVon { get; init; }

    public Erkannt<DateOnly>? LeistungBis { get; init; }

    public IReadOnlyList<ErkanntePosition> Positionen { get; init; } = [];

    public IReadOnlyList<ErkannteSteuerzeile> Steuerzeilen { get; init; } = [];

    public Erkannt<decimal>? SummeNetto { get; init; }

    public Erkannt<decimal>? SummeUmsatzsteuer { get; init; }

    public Erkannt<decimal>? SummeBrutto { get; init; }

    /// <summary>ISO code such as „EUR“.</summary>
    public Erkannt<string>? Waehrung { get; init; }

    public Erkannt<string>? Iban { get; init; }

    public Erkannt<string>? Zahlungsreferenz { get; init; }

    /// <summary>Whether the document says that the recipient owes the tax („Übergang der Steuerschuld“, „Reverse Charge“).</summary>
    public Erkannt<bool>? UebergangSteuerschuld { get; init; }

    /// <summary>A metering point number (33 characters, „AT…“), to tell which plant the document is for.</summary>
    public Erkannt<string>? Zaehlpunkt { get; init; }

    /// <summary>The address of the site the supply is for, if it is not the address of the recipient.</summary>
    public Erkannt<string>? Leistungsort { get; init; }
}
