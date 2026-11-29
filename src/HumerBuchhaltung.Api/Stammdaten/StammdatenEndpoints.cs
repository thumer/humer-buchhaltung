using HumerBuchhaltung.Api.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>
/// Master data of a Mandant. All of it lives in the Mandant group, so every request is
/// checked for access and sees this one Mandant only.
/// </summary>
internal static class StammdatenEndpoints
{
    public static RouteGroupBuilder MapStammdatenEndpoints(this RouteGroupBuilder api)
    {
        var mandant = api.MapMandantGroup();

        mandant.MapGet("/stammdaten", async (IStammdatenStore store, CancellationToken cancellationToken) =>
                TypedResults.Ok(await store.GetMandantStammdatenAsync(cancellationToken)))
            .WithName("GetMandantStammdaten")
            .WithSummary("Returns name, address and tax numbers of the Mandant.");

        mandant.MapPut("/stammdaten", async ([FromBody] MandantStammdatenData data, IStammdatenStore store, CancellationToken cancellationToken) =>
                ToResponse(await store.SaveMandantStammdatenAsync(data, cancellationToken)))
            .WithName("SaveMandantStammdaten")
            .WithSummary("Stores name, address and tax numbers of the Mandant.");

        Map<Person, PersonData>(mandant, "personen", "Personen");
        Map<Steuerprofil, SteuerprofilData>(mandant, "steuerprofile", "Steuerprofile");
        Map<Bankkonto, BankkontoData>(mandant, "bankkonten", "Bankkonten");
        Map<Kategorie, KategorieData>(mandant, "kategorien", "Kategorien");
        Map<Geschaeftspartner, GeschaeftspartnerData>(mandant, "geschaeftspartner", "Geschaeftspartner");
        Map<Standort, StandortData>(mandant, "standorte", "Standorte");
        Map<TechnischeAnlage, TechnischeAnlageData>(mandant, "anlagen", "TechnischeAnlagen");
        Map<Zaehlpunkt, ZaehlpunktData>(mandant, "zaehlpunkte", "Zaehlpunkte");

        var beteiligungen = mandant.MapGroup("/beteiligungen");

        beteiligungen.MapGet("/", async (IStammdatenStore store, CancellationToken cancellationToken) =>
                TypedResults.Ok(await store.ListVerteilungenAsync(cancellationToken)))
            .WithName("ListBeteiligungen")
            .WithSummary("Lists the distribution keys of the Mandant, newest first.");

        beteiligungen.MapPut("/", async ([FromBody] VerteilungData data, IStammdatenStore store, CancellationToken cancellationToken) =>
                ToResponse(await store.SaveVerteilungAsync(data, cancellationToken)))
            .WithName("SaveBeteiligungen")
            .WithSummary("Stores the distribution key for its start date; the shares must add up to 100 %.");

        beteiligungen.MapDelete("/{validFrom}", async Task<Results<NoContent, ProblemHttpResult>> (DateOnly validFrom, IStammdatenStore store, CancellationToken cancellationToken) =>
                await store.DeleteVerteilungAsync(validFrom, cancellationToken) ? TypedResults.NoContent() : NotFound())
            .WithName("DeleteBeteiligungen")
            .WithSummary("Removes the distribution key that starts on the given day.");

        return api;
    }

    /// <summary>The same four operations for every kind of master data.</summary>
    private static void Map<TEntity, TData>(RouteGroupBuilder mandant, string path, string name)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        var resource = mandant.MapGroup($"/{path}");

        resource.MapGet("/", async (IStammdatenStore store, CancellationToken cancellationToken) =>
                TypedResults.Ok(await store.ListAsync<TEntity, TData>(cancellationToken)))
            .WithName($"List{name}");

        resource.MapPost("/", async ([FromBody] TData data, IStammdatenStore store, CancellationToken cancellationToken) =>
                ToResponse(await store.CreateAsync<TEntity, TData>(data, cancellationToken)))
            .WithName($"Create{name}");

        resource.MapPut("/{id:guid}", async (Guid id, [FromBody] TData data, IStammdatenStore store, CancellationToken cancellationToken) =>
                ToResponse(await store.UpdateAsync<TEntity, TData>(id, data, cancellationToken)))
            .WithName($"Update{name}");

        resource.MapDelete("/{id:guid}", async (Guid id, IStammdatenStore store, CancellationToken cancellationToken) =>
                ToResponse(await store.DeleteAsync<TEntity, TData>(id, cancellationToken)))
            .WithName($"Delete{name}");
    }

    private static Results<Ok<Stored<TData>>, ValidationProblem, ProblemHttpResult> ToResponse<TData>(StammdatenResult<TData> result)
    {
        if (result.Value is { } stored)
        {
            return TypedResults.Ok(stored);
        }

        return result.Failure switch
        {
            StammdatenFailure.Invalid => TypedResults.ValidationProblem(
                result.Errors
                    .GroupBy(error => error.Field)
                    .ToDictionary(group => group.Key, group => group.Select(Message).Distinct().ToArray()),
                title: "Die Eingabe wurde nicht übernommen."),
            StammdatenFailure.InUse => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Wird noch verwendet",
                detail: "Dieser Eintrag wird an anderer Stelle noch verwendet und kann deshalb nicht gelöscht werden."),
            _ => NotFound(),
        };
    }

    private static ProblemHttpResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Eintrag nicht gefunden",
            detail: "Diesen Eintrag gibt es nicht (mehr).");

    /// <summary>Says in German what is wrong and, where possible, what a correct value looks like.</summary>
    internal static string Message(FieldError error) => error.Code switch
    {
        FieldErrorCode.Required => "Bitte ausfüllen.",
        FieldErrorCode.TooLong => $"Zu lang: höchstens {error.Limit} Zeichen.",
        FieldErrorCode.TooMany => $"Zu viele Einträge: höchstens {error.Limit}.",
        FieldErrorCode.InvalidIban => "Das ist keine gültige IBAN. Bitte Ziffern und Länge prüfen.",
        FieldErrorCode.InvalidUid => "Das ist keine gültige UID-Nummer. Eine österreichische lautet ATU und acht Ziffern.",
        FieldErrorCode.InvalidEmail => "Das ist keine gültige E-Mail-Adresse.",
        FieldErrorCode.InvalidPostalCode => "Die Postleitzahl ist zu lang.",
        FieldErrorCode.InvalidCountry => "Bitte das Land mit zwei Buchstaben angeben, zum Beispiel AT oder DE.",
        FieldErrorCode.InvalidSozialversicherungsnummer => "Die Sozialversicherungsnummer hat zehn Ziffern.",
        FieldErrorCode.InvalidZaehlpunkt => "Eine Zählpunktnummer beginnt mit AT und hat 33 Zeichen.",
        FieldErrorCode.InvalidGln => "Eine GLN hat 13 Ziffern.",
        FieldErrorCode.InvalidYear => "Bitte ein Jahr zwischen 2000 und 2100 angeben.",
        FieldErrorCode.OutOfRange => "Der Wert liegt außerhalb des möglichen Bereichs.",
        FieldErrorCode.UnknownReference => "Der gewählte Eintrag existiert in diesem Mandanten nicht.",
        FieldErrorCode.Duplicate => "Dazu gibt es schon einen Eintrag.",
        FieldErrorCode.SharesNotComplete => "Die Anteile müssen zusammen 100 % ergeben.",
        FieldErrorCode.Inconsistent => "Das passt nicht zu den anderen Angaben.",
        _ => "Dieser Wert ist nicht möglich.",
    };
}
