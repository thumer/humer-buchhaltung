using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Eigenverbrauch;

/// <summary>
/// One figure for one quantity of a year and site, with where it comes from: a meter reading,
/// the supplier's invoices, the grid operator, the inverter portal. A quantity may have several;
/// when they differ, the difference is shown and one is chosen (<see cref="Gewaehlt"/>).
/// </summary>
/// <remarks>Part of its <see cref="EigenverbrauchJahr"/>, which adds, changes and chooses it.</remarks>
public sealed class EigenverbrauchQuelle : IBuchhaltungsdaten
{
    private EigenverbrauchQuelle()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid EigenverbrauchJahrId { get; private set; }

    public EigenverbrauchMenge Menge { get; private set; }

    public EigenverbrauchQuellenArt Art { get; private set; }

    /// <summary>The quantity in kWh, at most three decimals.</summary>
    public decimal Kwh { get; private set; }

    public decimal? ZaehlerstandBeginn { get; private set; }

    public decimal? ZaehlerstandEnde { get; private set; }

    /// <summary>The day, or the period, the figure is for; for a meter reading the days of the two readings.</summary>
    public DateOnly? Von { get; private set; }

    public DateOnly? Bis { get; private set; }

    /// <summary>The valid figure for its quantity. At most one source per quantity is chosen; with only one, that one.</summary>
    public bool Gewaehlt { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => $"Quelle für {Menge}";

    public static IReadOnlyList<FieldError> Validate(EigenverbrauchQuelleData data, int jahr)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Defined("menge", data.Menge)
            .Defined("art", data.Art)
            .Kwh("kwh", data.Kwh, required: true)
            .Kwh("zaehlerstandBeginn", data.ZaehlerstandBeginn, required: false)
            .Kwh("zaehlerstandEnde", data.ZaehlerstandEnde, required: false)
            .Zeitraum(data.Von, data.Bis, jahr, required: false)
            .Optional("note", data.Note, Limits.Note);

        if (data.Art == EigenverbrauchQuellenArt.Zaehlerstand)
        {
            check.Given("zaehlerstandBeginn", data.ZaehlerstandBeginn).Given("zaehlerstandEnde", data.ZaehlerstandEnde);
            if (data is { ZaehlerstandBeginn: { } beginn, ZaehlerstandEnde: { } ende })
            {
                if (ende < beginn)
                {
                    check.Add("zaehlerstandEnde", FieldErrorCode.Inconsistent);
                }
                else if (data.Kwh is { } kwh && kwh != ende - beginn)
                {
                    // The quantity of a meter reading is the difference of the two readings.
                    check.Add("kwh", FieldErrorCode.Inconsistent);
                }
            }
        }
        else if (data.ZaehlerstandBeginn is not null || data.ZaehlerstandEnde is not null)
        {
            check.Add("art", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    internal static EigenverbrauchQuelle Create(Guid id, EigenverbrauchJahr jahr, EigenverbrauchQuelleData data)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A source needs its ID.", nameof(id));
        }

        var quelle = new EigenverbrauchQuelle { Id = id, MandantId = jahr.MandantId, EigenverbrauchJahrId = jahr.Id };
        quelle.Apply(data);
        return quelle;
    }

    internal void Apply(EigenverbrauchQuelleData data)
    {
        Menge = data.Menge!.Value;
        Art = data.Art!.Value;
        Kwh = data.Kwh!.Value;
        ZaehlerstandBeginn = data.ZaehlerstandBeginn;
        ZaehlerstandEnde = data.ZaehlerstandEnde;
        Von = data.Von;
        Bis = data.Bis;
        Note = Checker.Clean(data.Note);
    }

    internal void SetGewaehlt(bool gewaehlt) => Gewaehlt = gewaehlt;

    public EigenverbrauchQuelleData ToData() => new(Menge, Art, Kwh, ZaehlerstandBeginn, ZaehlerstandEnde, Von, Bis, Note);

    public EigenverbrauchQuelleSnapshot ToSnapshot() => new(Id, Menge, Art, Kwh, ZaehlerstandBeginn, ZaehlerstandEnde, Von, Bis, Gewaehlt, Note);
}
