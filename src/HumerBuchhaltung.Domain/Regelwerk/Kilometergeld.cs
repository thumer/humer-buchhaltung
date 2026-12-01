using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The amtliches Kilometergeld for a private car used for the business (§ 26 Z 4 EStG and the
/// Reisegebührenvorschrift it refers to): a rate per kilometre plus a surcharge per passenger and
/// kilometre, for at most <see cref="MaxKmPerJahr"/> kilometres a year.
/// </summary>
public sealed record Kilometergeld
{
    public Kilometergeld(decimal ratePerKm, decimal mitfahrerSurchargePerKm, int maxKmPerJahr)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ratePerKm);
        ArgumentOutOfRangeException.ThrowIfNegative(mitfahrerSurchargePerKm);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxKmPerJahr);
        RatePerKm = ratePerKm;
        MitfahrerSurchargePerKm = mitfahrerSurchargePerKm;
        MaxKmPerJahr = maxKmPerJahr;
    }

    /// <summary>Euro per kilometre for the car.</summary>
    public decimal RatePerKm { get; }

    /// <summary>Euro per kilometre for each passenger whose ride is for the business.</summary>
    public decimal MitfahrerSurchargePerKm { get; }

    /// <summary>Kilometres per year for which Kilometergeld can be claimed at most.</summary>
    public int MaxKmPerJahr { get; }

    /// <summary>
    /// The Kilometergeld of one trip, rounded to cents once per trip; the yearly sum is made of the
    /// rounded trips. Checking the yearly kilometres against <see cref="MaxKmPerJahr"/> is up to the Fahrtenliste.
    /// </summary>
    public decimal CalculateFahrt(decimal km, int mitfahrer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(km);
        ArgumentOutOfRangeException.ThrowIfNegative(mitfahrer);
        return MoneyRounding.ToCents(km * (RatePerKm + (mitfahrer * MitfahrerSurchargePerKm)));
    }
}
