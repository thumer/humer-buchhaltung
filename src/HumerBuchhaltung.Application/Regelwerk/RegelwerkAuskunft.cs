using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Regelwerk;

/// <summary>A Steuerschlüssel of one year as the pickers show it.</summary>
/// <param name="Code">Stable code stored with a position, for example "VSt20".</param>
/// <param name="Art">Whether it is for an Einnahme or an Ausgabe.</param>
/// <param name="SatzProzent">The rate printed on the Beleg; 0 when the Beleg shows no Umsatzsteuer.</param>
/// <param name="Label">Short German name.</param>
/// <param name="Erklaerung">One German sentence for whoever is unsure.</param>
/// <param name="Vorsteuerabzug">Whether the Umsatzsteuer of such a position is claimed back as Vorsteuer.</param>
/// <param name="NurFuerZeile">The line of the Einnahmen-Ausgaben-Rechnung the key is reserved for; the general pickers leave such a key out.</param>
/// <param name="ErwerbsteuerProzent">For an innergemeinschaftlicher Erwerb the rate of the Erwerbsteuer the Fachkern calculates; else 0.</param>
/// <param name="NurFuerUmsatzsteuer">
/// The Umsatzsteuer status the Steuerprofil must have on the day of the service („Kleinunternehmer“ for „KU“); the pickers
/// offer such a key only to such a Mandant. Null: any.
/// </param>
public sealed record SteuerschluesselInfo(string Code, BuchungArt Art, decimal SatzProzent, string Label, string Erklaerung, bool Vorsteuerabzug, string? NurFuerZeile = null, decimal ErwerbsteuerProzent = 0m, UmsatzsteuerStatus? NurFuerUmsatzsteuer = null);

/// <summary>A line of the Einnahmen-Ausgaben-Rechnung as the pickers of a Kategorie show it.</summary>
/// <param name="Code">Stable code stored with a Kategorie, for example "Erloese".</param>
/// <param name="Art">Whether Kategorien for Einnahmen or for Ausgaben go there.</param>
public sealed record AuswertungszeileInfo(string Code, BuchungArt Art, string Label, string Erklaerung);

/// <summary>A general kind of cost that is not entered at all, with the German hint why.</summary>
public sealed record KostenartInfo(string Code, string Label, string Hinweis);

/// <summary>A value of a rule set carried forward unverified, with the German sentence the application shows (<see cref="VorlaeufigerPunkt"/>).</summary>
public sealed record VorlaeufigInfo(RegelwerkBereich Bereich, string Text);

/// <summary>
/// The rule set of a year as far as the forms need it: the Steuerschlüssel in the order of the pickers,
/// the lines of the Einnahmen-Ausgaben-Rechnung, the kinds of cost that are not entered, and what of it is still
/// provisional (empty when everything is enacted and checked).
/// </summary>
public sealed record RegelwerkInfo(
    int Jahr,
    IReadOnlyList<SteuerschluesselInfo> Steuerschluessel,
    IReadOnlyList<AuswertungszeileInfo> Auswertungszeilen,
    IReadOnlyList<KostenartInfo> NichtAnsetzbareKostenarten,
    IReadOnlyList<VorlaeufigInfo> Vorlaeufig);

/// <summary>Answers from the rule sets for the forms, so that the web app keeps no copy of its own.</summary>
public static class RegelwerkAuskunft
{
    /// <summary>The years that have a rule set, ascending.</summary>
    public static IReadOnlyList<int> Jahre => Regelwerke.Jahre;

    /// <summary>The rule sets of all years, oldest first. They change only with a new release of the program.</summary>
    public static IReadOnlyList<RegelwerkInfo> Alle => [.. Regelwerke.Jahre.Select(jahr => Describe(Regelwerke.ForJahr(jahr)))];

    private static RegelwerkInfo Describe(Jahresregelwerk regelwerk) =>
        new(
            regelwerk.Jahr,
            [
                .. regelwerk.Steuerschluessel.Select(key => new SteuerschluesselInfo(
                    key.Code,
                    Art(key.Kind),
                    key.RatePercent,
                    key.Label,
                    key.Explanation,
                    key.AllowsVorsteuerabzug,
                    key.NurFuerZeile,
                    key.ErwerbsteuerProzent,
                    key.NurFuerUmsatzsteuer)),
            ],
            [.. regelwerk.Gliederung.Zeilen.Select(zeile => new AuswertungszeileInfo(zeile.Code, Art(zeile.Kind), zeile.Label, zeile.Explanation))],
            [.. regelwerk.NichtAnsetzbareKostenarten.Select(kostenart => new KostenartInfo(kostenart.Code, kostenart.Label, kostenart.Hint))],
            Vorlaeufig(regelwerk.Jahr));

    /// <summary>The provisional points of the year, of one part of the application or all; empty for a year without rule set.</summary>
    public static IReadOnlyList<VorlaeufigInfo> Vorlaeufig(int jahr, RegelwerkBereich? bereich = null) =>
        Regelwerke.Exists(jahr)
            ? [.. Regelwerke.ForJahr(jahr).Vorlaeufig.Where(punkt => bereich is null || punkt.Bereich == bereich).Select(punkt => new VorlaeufigInfo(punkt.Bereich, punkt.Text))]
            : [];

    private static BuchungArt Art(KategorieKind kind) => kind == KategorieKind.Einnahme ? BuchungArt.Einnahme : BuchungArt.Ausgabe;
}
