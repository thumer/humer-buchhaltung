using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Application.Uva;

/// <summary>
/// What the UVA page and the exports say about a negative figure, in German, from the figures of a period. A rule of the
/// application: the calculation is the Fachkern's (<c>UvaCalculator</c>), this only says it in words.
/// <list type="bullet">
/// <item>A Bemessungsgrundlage negative in the period is reported as zero; with a tax column its tax is in Kennzahl 090
/// (Ausfüllhilfe U 30a 2026, Version vom 20.08.2025). Without a tax column nothing is corrected, and the Ausfüllhilfe does not
/// say where the amount counts instead: it is said so, as a question for the tax adviser.</item>
/// <item>A negative Vorsteuer (060, 065) stays as it is; the Ausfüllhilfe says nothing about it, so the page asks to clarify.</item>
/// </list>
/// </summary>
public static class UvaHinweise
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<string> Fuer(IEnumerable<UvaKennzahlView> kennzahlen)
    {
        ArgumentNullException.ThrowIfNull(kennzahlen);
        var hinweise = new List<string>();
        foreach (var kennzahl in kennzahlen)
        {
            if (kennzahl.RechnerischBetrag is { } betrag)
            {
                hinweise.Add(kennzahl.RechnerischSteuer is { } steuer
                    ? $"Kennzahl {kennzahl.Nummer} ist in diesem Zeitraum rechnerisch negativ ({Euro(betrag)}, Steuer {Euro(steuer)}). Gemeldet wird dort Null; die Steuer steht als Berichtigung in Kennzahl 090, wie es die Ausfüllhilfe zur U 30 verlangt. Die Zahllast ändert sich dadurch nicht."
                    : $"Kennzahl {kennzahl.Nummer} ist in diesem Zeitraum rechnerisch negativ ({Euro(betrag)}). Gemeldet wird dort Null; ohne Steuer gibt es nichts zu berichtigen, und der Betrag wird in diesem Zeitraum nicht gemeldet. Wo er stattdessen zählt, sagt die Ausfüllhilfe nicht – bitte mit der Steuerberatung klären.");
            }
            else if (kennzahl.Rolle == UvaKennzahlRole.Vorsteuer && kennzahl.Betrag < 0m)
            {
                hinweise.Add($"{kennzahl.Label} (Kennzahl {kennzahl.Nummer}) ist in diesem Zeitraum negativ ({Euro(kennzahl.Betrag)}). Wie das zu melden ist, bitte mit dem Finanzamt oder der Steuerberatung klären; hier steht der Betrag, wie er sich ergibt.");
            }
        }

        return hinweise;
    }

    /// <summary>„−1.234,56 €“, with a real minus sign.</summary>
    public static string Euro(decimal betrag) => betrag.ToString("#,##0.00;−#,##0.00", Deutsch) + " €";
}
