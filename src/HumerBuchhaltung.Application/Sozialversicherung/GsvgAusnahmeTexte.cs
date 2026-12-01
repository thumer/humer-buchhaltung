using System.Globalization;
using HumerBuchhaltung.Domain.Sozialversicherung;

namespace HumerBuchhaltung.Application.Sozialversicherung;

/// <summary>The sentences of the GSVG counter, in one place for the counter and the start page.</summary>
public static class GsvgAusnahmeTexte
{
    private static readonly NumberFormatInfo Deutsch = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    /// <summary>What the application can count and what it cannot.</summary>
    public const string Umfang =
        "Gezählt werden nur die Einkünfte und Umsätze dieses Mandanten. Die SVS rechnet mit allen selbständigen Tätigkeiten der Person und prüft nach dem Einkommensteuer- und Umsatzsteuerbescheid.";

    /// <summary>Where the year stands and what to do, calm and in one or two sentences.</summary>
    public static string Hinweis(GsvgAusnahmeStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        var ueber = Teile(stand, GsvgStufe.Ueberschritten);
        if (ueber.Count > 0)
        {
            return $"{Satzanfang(ueber)} über der Grenze: Die Ausnahme von der Pflichtversicherung fällt für {stand.Jahr} rückwirkend weg, die Beiträge werden nachträglich vorgeschrieben. Bitte das der SVS innerhalb eines Monats melden (§ 18 GSVG).";
        }

        var nahe = Teile(stand, GsvgStufe.NaehertSich);
        return nahe.Count > 0
            ? $"{Satzanfang(nahe)} nahe an der Grenze. Wird sie im Jahr {stand.Jahr} überschritten, fällt die Ausnahme von der Pflichtversicherung für das ganze Jahr weg; das ist dann der SVS innerhalb eines Monats zu melden."
            : $"Einkünfte ({Euro(stand.Einkuenfte.Betrag)} von {Euro(stand.Einkuenfte.Grenze)}) und Umsatz ({Euro(stand.Umsatz.Betrag)} von {Euro(stand.Umsatz.Grenze)}) liegen im Rahmen der Ausnahme von der Pflichtversicherung.";
    }

    private static List<string> Teile(GsvgAusnahmeStand stand, GsvgStufe stufe)
    {
        var teile = new List<string>();
        if (stand.Einkuenfte.Stufe == stufe)
        {
            teile.Add($"Die Einkünfte von {Euro(stand.Einkuenfte.Betrag)} (Grenze {Euro(stand.Einkuenfte.Grenze)})");
        }

        if (stand.Umsatz.Stufe == stufe)
        {
            teile.Add($"{(teile.Count == 0 ? "Der" : "der")} Umsatz von {Euro(stand.Umsatz.Betrag)} (Grenze {Euro(stand.Umsatz.Grenze)})");
        }

        return teile;
    }

    /// <summary>„Die Einkünfte … liegen“, „Der Umsatz … liegt“, „Die Einkünfte … und der Umsatz … liegen“.</summary>
    private static string Satzanfang(List<string> teile) =>
        teile.Count == 2 ? $"{teile[0]} und {teile[1]} liegen"
        : teile[0].StartsWith("Die Einkünfte", StringComparison.Ordinal) ? $"{teile[0]} liegen"
        : $"{teile[0]} liegt";

    private static string Euro(decimal betrag) => betrag.ToString("#,##0.00", Deutsch) + " €";
}
