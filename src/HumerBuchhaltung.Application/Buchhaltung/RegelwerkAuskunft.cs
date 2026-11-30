using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>A Steuerschlüssel of one year as the pickers show it.</summary>
/// <param name="Code">Stable code stored with a position, for example "VSt20".</param>
/// <param name="Art">Whether it is for an Einnahme or an Ausgabe.</param>
/// <param name="SatzProzent">The rate printed on the Beleg; 0 when the Beleg shows no Umsatzsteuer.</param>
/// <param name="Label">Short German name.</param>
/// <param name="Erklaerung">One German sentence for whoever is unsure.</param>
/// <param name="Vorsteuerabzug">Whether the Umsatzsteuer of such a position is claimed back as Vorsteuer.</param>
public sealed record SteuerschluesselInfo(string Code, BuchungArt Art, decimal SatzProzent, string Label, string Erklaerung, bool Vorsteuerabzug);

/// <summary>The rule set of a year as far as the forms need it: the Steuerschlüssel in the order of the pickers.</summary>
public sealed record RegelwerkInfo(int Jahr, IReadOnlyList<SteuerschluesselInfo> Steuerschluessel);

/// <summary>Answers from the rule sets for the forms, so that the web app keeps no copy of its own.</summary>
public static class RegelwerkAuskunft
{
    /// <summary>The years that have a rule set, ascending.</summary>
    public static IReadOnlyList<int> Jahre => Regelwerke.Jahre;

    /// <summary>The rule set of the year, or null for a year without one.</summary>
    public static RegelwerkInfo? For(int jahr)
    {
        if (!Regelwerke.Exists(jahr))
        {
            return null;
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        return new RegelwerkInfo(
            jahr,
            [
                .. regelwerk.Steuerschluessel.Select(key => new SteuerschluesselInfo(
                    key.Code,
                    key.Kind == KategorieKind.Einnahme ? BuchungArt.Einnahme : BuchungArt.Ausgabe,
                    key.RatePercent,
                    key.Label,
                    key.Explanation,
                    key.AllowsVorsteuerabzug)),
            ]);
    }
}
