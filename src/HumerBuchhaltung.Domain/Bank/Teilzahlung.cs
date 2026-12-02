namespace HumerBuchhaltung.Domain.Bank;

/// <summary>How far the bank lines assigned to a Buchung pay it.</summary>
public enum Zahlungsstand
{
    /// <summary>Less than the full amount is assigned so far: the Buchung stays unpaid.</summary>
    Teilweise,

    /// <summary>The full amount, every line in one period: paid on the day of the last line.</summary>
    Vollstaendig,

    /// <summary>
    /// The full amount, but the lines fall into different periods (or years). One day of payment would move part of the
    /// money into the wrong period; the Buchung is split into one Buchung per payment instead.
    /// </summary>
    Uneinheitlich,

    /// <summary>More than the full amount, or money in the wrong direction.</summary>
    Ueberzahlt,
}

/// <summary>
/// <see cref="Erwartet"/>: the full amount as it shows on the account (an Einnahme positive, an Ausgabe negative);
/// <see cref="Zugeordnet"/>: what the lines bring so far; <see cref="Zahlungstag"/>: the day of payment when complete.
/// </summary>
public sealed record Zahlungsbild(Zahlungsstand Stand, decimal Erwartet, decimal Zugeordnet, DateOnly? Zahlungstag)
{
    public decimal Offen => Erwartet - Zugeordnet;
}

/// <summary>
/// The rule for a Buchung paid in parts. A Buchung has one day of payment (the model of the books stays as it is), so the
/// lines are assigned one by one and the payment is recorded only when they add up to the full amount, on the Buchungsdatum
/// of the last line. Under Istbesteuerung and in the Einnahmen-Ausgaben-Rechnung every part counts when it flows; that is
/// only true to the day while all parts fall into the same Voranmeldungszeitraum and year – otherwise the Buchung must be
/// split (<see cref="Zahlungsstand.Uneinheitlich"/>).
/// </summary>
public static class Teilzahlung
{
    /// <param name="erwartet">The full amount with the sign it has on the account.</param>
    /// <param name="zahlungen">The lines assigned, with their day and the part of their amount that belongs to the Buchung.</param>
    /// <param name="zeitraum">The period a day falls into, as a key („2026-Q4“; without UVA the year).</param>
    public static Zahlungsbild Bewerten(decimal erwartet, IReadOnlyList<(DateOnly Tag, decimal Betrag)> zahlungen, Func<DateOnly, string> zeitraum)
    {
        ArgumentNullException.ThrowIfNull(zahlungen);
        ArgumentNullException.ThrowIfNull(zeitraum);
        var summe = zahlungen.Sum(zahlung => zahlung.Betrag);
        if (erwartet == 0m || zahlungen.Any(zahlung => Math.Sign(zahlung.Betrag) != Math.Sign(erwartet)) || Math.Abs(summe) > Math.Abs(erwartet))
        {
            return new Zahlungsbild(Zahlungsstand.Ueberzahlt, erwartet, summe, null);
        }

        if (summe != erwartet)
        {
            return new Zahlungsbild(Zahlungsstand.Teilweise, erwartet, summe, null);
        }

        var tag = zahlungen.Max(zahlung => zahlung.Tag);
        var einheitlich = zahlungen.Select(zahlung => (zahlung.Tag.Year, zeitraum(zahlung.Tag))).Distinct().Count() == 1;
        return new Zahlungsbild(einheitlich ? Zahlungsstand.Vollstaendig : Zahlungsstand.Uneinheitlich, erwartet, summe, einheitlich ? tag : null);
    }
}
