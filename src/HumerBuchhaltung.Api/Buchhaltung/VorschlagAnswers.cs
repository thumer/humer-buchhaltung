using System.Globalization;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Buchhaltung;

/// <summary>
/// A Vorschlag of the Eingang as the screen reads it: <see cref="VorschlagView"/> with the rules it
/// breaks as it is, in the sentences confirming it would be refused with.
/// </summary>
public sealed record VorschlagAntwort(
    BuchungView Buchung,
    string? Bezeichnung,
    DateTimeOffset EingegangenAm,
    string? Zeitraum,
    IReadOnlyList<DuplicateHint> Dubletten,
    IReadOnlyList<string> Regelverstoesse,
    IReadOnlyList<string> Hinweise)
{
    public static VorschlagAntwort From(VorschlagView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new VorschlagAntwort(
            view.Buchung,
            view.Bezeichnung,
            view.EingegangenAm,
            view.Zeitraum,
            view.Dubletten,
            [.. view.Regelverstoesse.Select(BuchungAnswers.For).Distinct()],
            view.Hinweise ?? []);
    }
}

/// <summary>Vorschläge named for a step: each once, with the version that was read.</summary>
public sealed record VorschlaegeAuswahl(IReadOnlyList<VorschlagVersion>? Vorschlaege);

/// <summary>Confirmations of Vorschläge, each as proposed or with the changes of the person.</summary>
public sealed record VorschlaegeBestaetigen(IReadOnlyList<VorschlagBestaetigung>? Vorschlaege);

/// <summary>Rejected Vorschläge handed back as the rejection answered with them.</summary>
public sealed record VorschlaegeWiederherstellen(IReadOnlyList<VorschlagWiederherstellung>? Vorschlaege);

/// <summary>
/// Turns the outcome of a step on several Vorschläge into the answer. A refusal answers like the
/// refusal of a single Buchung for the first one refused (same status, title and sentences), and adds
/// one sentence per refused Vorschlag at <c>errors["vorschlaege.&lt;ID&gt;"]</c>, so that the screen can
/// say it at each of them and offer to leave them out.
/// </summary>
internal static class VorschlagAnswers
{
    public const string Field = "vorschlaege";

    public static readonly RefusalTexts Texts = new(
        "Das ist bei diesem Vorschlag nicht mehr möglich: Er wurde inzwischen bestätigt. Bitte die Seite neu laden.",
        NotFoundTitle: "Vorschlag nicht gefunden",
        NotFound: "Diesen Vorschlag gibt es nicht (mehr); vielleicht wurde er inzwischen abgelehnt. Bitte die Seite neu laden.",
        InUse: "Zu diesem Vorschlag gehört schon ein Storno oder ein Wirtschaftsgut. Bitte das zuerst lösen.",
        Stale: "Dieser Vorschlag wurde inzwischen an anderer Stelle geändert. Bitte die Seite neu laden und noch einmal versuchen.");

    public static readonly RefusalTexts Zuruecknehmen = new(
        "Diese Bestätigung lässt sich hier nicht mehr zurücknehmen. Rückgängig geht nur bald nach dem Bestätigen im Eingang und nur für die Person, die bestätigt hat; jetzt wird die Buchung in der Buchungsliste geändert oder gelöscht.",
        InUse: "Zu dieser Buchung gibt es schon ein Storno oder ein Wirtschaftsgut. Deshalb lässt sich die Bestätigung nicht mehr zurücknehmen; korrigiert wird in der Buchungsliste.",
        Stale: "Diese Buchung wurde inzwischen an anderer Stelle geändert. Rückgängig geht deshalb nicht mehr; korrigiert wird im Buchungsformular.");

    public static readonly RefusalTexts Wiederherstellen = new(
        "Dieser Vorschlag lässt sich nicht mehr zurückholen. Rückgängig geht nur bald nach dem Ablehnen und nur für die Person, die abgelehnt hat.");

    /// <summary>The empty, too long or repeating list of a step; null when it is fine.</summary>
    public static ValidationProblem? CheckSelection(IEnumerable<Guid>? ids, string what)
    {
        var list = ids?.ToList() ?? [];
        var problem = list.Count == 0 ? $"Bitte mindestens {what} angeben."
            : list.Count > IVorschlagService.MaxJeSchritt ? string.Create(CultureInfo.InvariantCulture, $"Höchstens {IVorschlagService.MaxJeSchritt} auf einmal, bitte in Teilen.")
            : list.Distinct().Count() != list.Count ? "Jeder Eintrag nur einmal, bitte."
            : null;
        return problem is null ? null : InvalidInput.Field(Field, problem);
    }

    public static Results<Ok<IReadOnlyList<TAnswer>>, ValidationProblem, ProblemHttpResult> From<T, TAnswer>(
        VorschlaegeResult<T> result,
        Func<T, TAnswer> answer,
        RefusalTexts texts)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(answer);
        if (result.Succeeded)
        {
            return TypedResults.Ok<IReadOnlyList<TAnswer>>([.. result.Value.Select(answer)]);
        }

        var refusals = result.Problems.Select(problem => (problem.Id, Refusal: BuchungAnswers.Describe(problem.Result, texts))).ToList();
        var first = refusals[0].Refusal;

        // With one refused, its sentences stay at its fields; with several, the fields would mix.
        var errors = refusals.Count == 1 ? new Dictionary<string, string[]>(first.Errors) : [];
        foreach (var (id, refusal) in refusals)
        {
            errors[string.Create(CultureInfo.InvariantCulture, $"{Field}.{id}")] = [refusal.Sentence];
        }

        var refused = first with
        {
            Detail = refusals.Count == 1 || first.Detail is null
                ? first.Detail
                : string.Create(CultureInfo.InvariantCulture, $"{refusals.Count} Vorschläge gehen so nicht, deshalb wurde keiner geändert. Der erste: {first.Detail}"),
            Errors = errors,
        };
        return refused.IsValidation ? refused.AsValidationProblem() : refused.AsProblem();
    }
}
