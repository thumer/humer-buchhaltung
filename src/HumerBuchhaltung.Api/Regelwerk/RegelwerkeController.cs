using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Regelwerk;

/// <summary>A Steuerschlüssel as pickers show it.</summary>
public sealed record SteuerschluesselOption(string Code, KategorieKind Kind, decimal RatePercent, string Label, string Explanation);

/// <summary>A line of the Einnahmen-Ausgaben-Rechnung as pickers show it.</summary>
public sealed record AuswertungszeileOption(string Code, KategorieKind Kind, string Label, string Explanation);

/// <summary>A general kind of cost that is not entered, with the hint why.</summary>
public sealed record KostenartOption(string Code, string Label, string Hint);

/// <summary>What the forms need of the rule set of one year.</summary>
public sealed record RegelwerkSummary(
    int Jahr,
    IReadOnlyList<SteuerschluesselOption> Steuerschluessel,
    IReadOnlyList<AuswertungszeileOption> Auswertungszeilen,
    IReadOnlyList<KostenartOption> NichtAnsetzbareKostenarten);

/// <summary>
/// The rule sets of all years, for the pickers of the forms, so that the web app does not keep a copy of
/// its own. The same for every Mandant and part of the program, not data of anyone: a session is enough.
/// </summary>
[Route("api/regelwerke")]
public sealed class RegelwerkeController : ApiController
{
    [HttpGet(Name = "ListRegelwerke")]
    [EndpointSummary("Returns the Steuerschlüssel, the lines of the Einnahmen-Ausgaben-Rechnung and the kinds of cost not entered, per year.")]
    public Ok<IReadOnlyList<RegelwerkSummary>> List() =>
        TypedResults.Ok<IReadOnlyList<RegelwerkSummary>>([.. Regelwerke.Jahre.Select(jahr => Summarize(Regelwerke.ForJahr(jahr)))]);

    private static RegelwerkSummary Summarize(Jahresregelwerk regelwerk) =>
        new(
            regelwerk.Jahr,
            [.. regelwerk.Steuerschluessel.Select(key => new SteuerschluesselOption(key.Code, key.Kind, key.RatePercent, key.Label, key.Explanation))],
            [.. regelwerk.Gliederung.Zeilen.Select(zeile => new AuswertungszeileOption(zeile.Code, zeile.Kind, zeile.Label, zeile.Explanation))],
            [.. regelwerk.NichtAnsetzbareKostenarten.Select(kostenart => new KostenartOption(kostenart.Code, kostenart.Label, kostenart.Hint))]);
}
