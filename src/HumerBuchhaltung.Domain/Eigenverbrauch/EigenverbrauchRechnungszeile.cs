using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Eigenverbrauch;

/// <summary>
/// One invoice of the electricity supplier for the house, entered by hand for the average price
/// of the year: period, supplier, kWh bought and the net cost of the price parts that count
/// (<see cref="EigenverbrauchJahr.Preisbestandteile"/>). It may name the Buchung or the Beleg of
/// the invoice; the invoice itself is a private expense and usually not booked in these books.
/// </summary>
/// <remarks>Part of its <see cref="EigenverbrauchJahr"/>. A period may reach into the year before or after, but must touch the year.</remarks>
public sealed class EigenverbrauchRechnungszeile : IBuchhaltungsdaten
{
    private EigenverbrauchRechnungszeile()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid EigenverbrauchJahrId { get; private set; }

    public DateOnly Von { get; private set; }

    public DateOnly Bis { get; private set; }

    /// <summary>The supplier, a Geschäftspartner of the Mandant. Several suppliers in one year are fine.</summary>
    public Guid LieferantId { get; private set; }

    /// <summary>kWh bought in the period, greater than zero, at most three decimals.</summary>
    public decimal Kwh { get; private set; }

    /// <summary>The net cost of the price parts that count, in euro.</summary>
    public decimal EnergiekostenNetto { get; private set; }

    public Guid? BuchungId { get; private set; }

    public Guid? BelegId { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Rechnung {Von:dd.MM.yyyy} bis {Bis:dd.MM.yyyy}");

    public static IReadOnlyList<FieldError> Validate(EigenverbrauchRechnungszeileData data, int jahr)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Zeitraum(data.Von, data.Bis, jahr, required: true)
            .Given("lieferantId", data.LieferantId)
            .Kwh("kwh", data.Kwh, required: true, min: 0.001m)
            .Money("energiekostenNetto", data.EnergiekostenNetto, required: true)
            .Optional("note", data.Note, Limits.Note);
        if (data.EnergiekostenNetto is < 0)
        {
            check.Add("energiekostenNetto", FieldErrorCode.OutOfRange);
        }

        return check.Errors;
    }

    /// <summary>Other records the input points to; each must exist in the same Mandant.</summary>
    public static IReadOnlyList<Reference> References(EigenverbrauchRechnungszeileData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.LieferantId is { } lieferantId)
        {
            references.Add(new Reference("lieferantId", typeof(Geschaeftspartner), lieferantId));
        }

        if (data.BuchungId is { } buchungId)
        {
            references.Add(new Reference("buchungId", typeof(Buchung), buchungId));
        }

        if (data.BelegId is { } belegId)
        {
            references.Add(new Reference("belegId", typeof(Beleg), belegId));
        }

        return references;
    }

    internal static EigenverbrauchRechnungszeile Create(Guid id, EigenverbrauchJahr jahr, EigenverbrauchRechnungszeileData data)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("An invoice line needs its ID.", nameof(id));
        }

        var zeile = new EigenverbrauchRechnungszeile { Id = id, MandantId = jahr.MandantId, EigenverbrauchJahrId = jahr.Id };
        zeile.Apply(data);
        return zeile;
    }

    internal void Apply(EigenverbrauchRechnungszeileData data)
    {
        Von = data.Von!.Value;
        Bis = data.Bis!.Value;
        LieferantId = data.LieferantId!.Value;
        Kwh = data.Kwh!.Value;
        EnergiekostenNetto = data.EnergiekostenNetto!.Value;
        BuchungId = data.BuchungId;
        BelegId = data.BelegId;
        Note = Checker.Clean(data.Note);
    }

    public EigenverbrauchRechnungszeileData ToData() => new(Von, Bis, LieferantId, Kwh, EnergiekostenNetto, BuchungId, BelegId, Note);

    public EigenverbrauchRechnungszeileSnapshot ToSnapshot(string? lieferantName) =>
        new(Id, Von, Bis, LieferantId, lieferantName, Kwh, EnergiekostenNetto, BuchungId, BelegId, Note);
}
