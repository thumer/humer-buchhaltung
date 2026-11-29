using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Mandanten;

public sealed record SetMandantUsersRequest(IReadOnlyList<Guid>? UserIds);

public sealed record ImportErrorResponse(string Path, string Message);

public sealed record ImportedMandantResponse(
    string Name,
    ImportOutcome Outcome,
    int Records,
    IReadOnlyList<string> AssignedUsers,
    IReadOnlyList<string> UnknownUsers,
    IReadOnlyList<ImportErrorResponse> Errors);

/// <summary>The report of an import with the errors as German sentences.</summary>
public sealed record ImportResponse(bool TrialRun, bool Stored, IReadOnlyList<ImportedMandantResponse> Mandanten)
{
    public static ImportResponse From(ImportReport report) =>
        new(
            report.TrialRun,
            report.Stored,
            [
                .. report.Mandanten.Select(mandant => new ImportedMandantResponse(
                    mandant.Name,
                    mandant.Outcome,
                    mandant.Records,
                    mandant.AssignedUsers,
                    mandant.UnknownUsers,
                    [.. mandant.Errors.Select(error => new ImportErrorResponse(error.Path, FieldErrorMessages.For(new FieldError(error.Path, error.Code, error.Limit))))])),
            ]);
}

/// <summary>The administrator's part: Mandanten, who may work in them, and the administrative change log.</summary>
[Route("api/admin")]
public sealed class MandantAdministrationController(
    IMandantAdministrationService administration,
    IStammdatenImportService import,
    IAuditLogService log)
    : AdminApiController
{
    [HttpGet("mandanten", Name = "ListAllMandanten")]
    [EndpointSummary("Lists all Mandanten and who has access to each.")]
    public async Task<Ok<IReadOnlyList<MandantWithAccess>>> ListAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await administration.ListAsync(cancellationToken));

    [HttpPost("mandanten", Name = "CreateMandant")]
    [EndpointSummary("Creates a Mandant. Nobody has access to it until users are assigned.")]
    public async Task<Results<Ok<MandantWithAccess>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        MandantInput request,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.CreateAsync(request, cancellationToken));

    [HttpPut("mandanten/{id:guid}", Name = "UpdateMandant")]
    [EndpointSummary("Changes name and kind of a Mandant.")]
    public async Task<Results<Ok<MandantWithAccess>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id,
        MandantInput request,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.UpdateAsync(id, request, cancellationToken));

    [HttpPut("mandanten/{id:guid}/users", Name = "SetMandantUsers")]
    [EndpointSummary("Replaces the list of users who may work in a Mandant.")]
    public async Task<Results<Ok<MandantWithAccess>, ValidationProblem, ProblemHttpResult>> SetUsersAsync(
        Guid id,
        SetMandantUsersRequest request,
        CancellationToken cancellationToken) =>
        ToResponse(await administration.SetUsersAsync(id, request.UserIds ?? [], cancellationToken));

    [HttpPost("stammdaten-import", Name = "ImportStammdaten")]
    [RequestSizeLimit(RequestLimits.ImportBodyBytes)]
    [EndpointSummary("Creates whole Mandanten with their master data from an uploaded file. Existing Mandanten are never touched.")]
    public async Task<Ok<ImportResponse>> ImportStammdatenAsync(
        bool? trialRun,
        [FromBody] SeedFile file,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(ImportResponse.From(await import.ImportAsync(file, trialRun ?? false, cancellationToken)));

    [HttpGet("audit", Name = "ListAdministrativeAudit")]
    [EndpointSummary("Returns changes to Mandanten, access and user accounts, newest first.")]
    public async Task<Ok<AuditPage>> ListAuditAsync(
        long? before,
        int? take,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await log.ListAdministrativeAsync(before, take ?? IAuditLogService.DefaultPageSize, cancellationToken));

    private static Results<Ok<MandantWithAccess>, ValidationProblem, ProblemHttpResult> ToResponse(MandantAdminResult result)
    {
        if (result.Mandant is { } mandant)
        {
            return TypedResults.Ok(mandant);
        }

        return result.Error switch
        {
            MandantAdminError.InvalidName => InvalidInput.Field(
                "name",
                $"Bitte einen Namen mit höchstens {Mandant.NameMaxLength} Zeichen eingeben."),
            MandantAdminError.InvalidType => InvalidInput.Field("type", "Bitte die Art des Mandanten wählen."),
            MandantAdminError.UnknownUser => InvalidInput.Field("userIds", "Mindestens einen der gewählten Zugänge gibt es nicht."),
            _ => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Mandant nicht gefunden",
                detail: "Diesen Mandanten gibt es nicht."),
        };
    }
}
