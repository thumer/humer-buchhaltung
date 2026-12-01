using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Application.Uva;

/// <summary>
/// What the UVA page and the exports say where a figure is reported other than its items add up to, in German. A rule of the
/// application: the calculation is the Fachkern's (<c>NegativeBetraege</c>), this only says it in words, and names the
/// source once.
/// </summary>
public static class UvaHinweise
{
    /// <summary>The reading used and where it is written, said once below the figures it concerns.</summary>
    public const string Grundlage =
        "So verlangt es das Finanzministerium für Entgeltsänderungen in der UVA: Gutschriften und Stornos werden in ihrer Kennzahl verrechnet; bleibt eine Kennzahl im Zeitraum negativ, wird dort Null gemeldet und der Betrag als Berichtigung in Kennzahl 090 (Umsatzsteuer) oder 067 (Vorsteuer) erfasst (BMF, „Entgeltsänderungen in der Umsatzsteuervoranmeldung“). Die Zahllast ändert sich dadurch nicht.";

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<string> Fuer(IEnumerable<UvaKennzahlView> kennzahlen)
    {
        ArgumentNullException.ThrowIfNull(kennzahlen);
        var hinweise = new List<string>();
        foreach (var kennzahl in kennzahlen)
        {
            if (kennzahl.RechnerischBetrag is not { } rechnerisch)
            {
                continue;
            }

            hinweise.Add((kennzahl.Rolle, kennzahl.Betrag, kennzahl.RechnerischSteuer) switch
            {
                (UvaKennzahlRole.Vorsteuer, _, _) =>
                    $"{kennzahl.Label} (Kennzahl {kennzahl.Nummer}) ist in diesem Zeitraum rechnerisch negativ ({Euro(rechnerisch)}). Gemeldet wird dort Null und der Betrag als Berichtigung in Kennzahl 067 mit Plus ({Euro(-rechnerisch)}).",
                (_, 0m, { } steuer) =>
                    $"Kennzahl {kennzahl.Nummer} ist in diesem Zeitraum rechnerisch negativ ({Euro(rechnerisch)}, Steuer {Euro(steuer)}). Gemeldet wird dort Null und die Steuer als Berichtigung in Kennzahl 090.",
                (_, 0m, null) =>
                    $"Kennzahl {kennzahl.Nummer} ist in diesem Zeitraum rechnerisch negativ ({Euro(rechnerisch)}). Gemeldet wird dort Null; ohne Steuer gibt es nichts zu berichtigen, und auf die Zahlung wirkt sich das nicht aus.",
                _ =>
                    $"Kennzahl {kennzahl.Nummer} ergibt rechnerisch {Euro(rechnerisch)}; gemeldet wird {Euro(kennzahl.Betrag)}: Sie nimmt die Entgeltsänderungen nur so weit auf, wie die Kennzahlen darunter sie aufnehmen.",
            });
        }

        if (hinweise.Count > 0)
        {
            hinweise.Add(Grundlage);
        }

        return hinweise;
    }

    /// <summary>„−1.234,56 €“, with a real minus sign.</summary>
    public static string Euro(decimal betrag) => betrag.ToString("#,##0.00;−#,##0.00", Deutsch) + " €";
}
