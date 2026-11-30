using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Fahrten;

/// <summary>
/// How distances are entered: kilometres with at most one decimal, as an odometer or a route
/// planner shows them ("8,4 km"), stored as <c>decimal(7,1)</c>.
/// </summary>
public static class Kilometer
{
    public const int DecimalPlaces = 1;

    /// <summary>One way of one trip. Far more than any business trip of these Mandanten; a typo of a thousand times is caught.</summary>
    public const decimal MaxEinfach = 5_000m;

    /// <summary>Greater than zero and at most <see cref="MaxEinfach"/> (OutOfRange), with at most one decimal (InvalidValue).</summary>
    public static Checker Km(this Checker check, string field, decimal? value, bool required)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (value is not { } km)
        {
            return required ? check.Add(field, FieldErrorCode.Required) : check;
        }

        if (km <= 0 || km > MaxEinfach)
        {
            return check.Add(field, FieldErrorCode.OutOfRange);
        }

        return km == decimal.Round(km, DecimalPlaces) ? check : check.Add(field, FieldErrorCode.InvalidValue);
    }
}
