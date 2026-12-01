using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Anlagen;

/// <summary>
/// The book value of a Wirtschaftsgut at the cut-off date 31.12. of <see cref="Jahr"/>, for a
/// Wirtschaftsgut bought before the books were kept here (taken over without the old Belege).
/// </summary>
public sealed record Anfangsbestand(int Jahr, decimal Buchwert)
{
    public DateOnly Stichtag => new(Jahr, 12, 31);
}

/// <summary>
/// What the depreciation of one Wirtschaftsgut is calculated from: plain values, no entity.
/// </summary>
/// <param name="Anschaffungskosten">Net cost in euros with at most two decimals, more than zero.</param>
/// <param name="Inbetriebnahme">The day it was put into operation; depreciation starts in this year.</param>
/// <param name="NutzungsdauerJahre">Useful life in whole years, 1 to 100.</param>
/// <param name="Anfangsbestand">The book value it was taken over with, when it was bought before the books were kept here.</param>
/// <param name="Abgangsdatum">The day it left the business (sale, scrapping), if it did.</param>
public sealed record AbschreibungInput(
    decimal Anschaffungskosten,
    DateOnly Inbetriebnahme,
    int NutzungsdauerJahre,
    Anfangsbestand? Anfangsbestand = null,
    DateOnly? Abgangsdatum = null)
{
    public const int MaxNutzungsdauerJahre = 100;

    /// <summary>The largest amount a decimal(18,2) column holds.</summary>
    public const decimal MaxBetrag = 9_999_999_999_999_999.99m;

    /// <summary>
    /// Checks an input. An empty list means a plan can be calculated. Fields: anschaffungskosten,
    /// nutzungsdauerJahre, anfangsbestand.jahr, anfangsbestand.buchwert, abgangsdatum.
    /// </summary>
    public static IReadOnlyList<FieldError> Validate(AbschreibungInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var check = new Checker();
        var kostenGueltig = Amount(check, "anschaffungskosten", input.Anschaffungskosten, 0.01m, MaxBetrag);

        if (input.NutzungsdauerJahre is < 1 or > MaxNutzungsdauerJahre)
        {
            check.Add("nutzungsdauerJahre", FieldErrorCode.OutOfRange);
        }

        var stichtag = default(DateOnly?);
        if (input.Anfangsbestand is { } bestand)
        {
            if (bestand.Jahr < input.Inbetriebnahme.Year)
            {
                // At the cut-off it was not yet in operation: it is an addition, not a takeover.
                check.Add("anfangsbestand.jahr", FieldErrorCode.Inconsistent);
            }
            else if (bestand.Jahr >= DateOnly.MaxValue.Year)
            {
                check.Add("anfangsbestand.jahr", FieldErrorCode.OutOfRange);
            }
            else
            {
                stichtag = bestand.Stichtag;
            }

            Amount(check, "anfangsbestand.buchwert", bestand.Buchwert, 0m, kostenGueltig ? input.Anschaffungskosten : MaxBetrag);
        }

        if (input.Abgangsdatum is { } abgang && (abgang < input.Inbetriebnahme || abgang <= stichtag))
        {
            // Before it was put into operation, or before the takeover: nothing to depreciate here.
            check.Add("abgangsdatum", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    private static bool Amount(Checker check, string field, decimal value, decimal min, decimal max)
    {
        if (value < min || value > max)
        {
            check.Add(field, FieldErrorCode.OutOfRange);
            return false;
        }

        if (value != MoneyRounding.ToCents(value))
        {
            check.Add(field, FieldErrorCode.InvalidValue);
            return false;
        }

        return true;
    }
}

/// <summary>A plan was asked for an input that does not pass <see cref="AbschreibungInput.Validate"/>.</summary>
public sealed class AbschreibungInputException(IReadOnlyList<FieldError> errors)
    : ArgumentException($"The depreciation input is invalid: {string.Join(", ", errors.Select(error => $"{error.Field} {error.Code}"))}.")
{
    public IReadOnlyList<FieldError> Errors { get; } = errors;
}
