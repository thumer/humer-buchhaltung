using System.Security.Claims;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Api.Stammdaten;
using HumerBuchhaltung.Api.Users;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Mandanten;

internal sealed record SetMandantUsersRequest(IReadOnlyList<Guid>? UserIds);

internal sealed record ImportErrorResponse(string Path, string Message);

internal sealed record ImportedMandantResponse(
    string Name,
    ImportOutcome Outcome,
    int Records,
    IReadOnlyList<string> AssignedUsers,
    IReadOnlyList<string> UnknownUsers,
    IReadOnlyList<ImportErrorResponse> Errors);

/// <summary>The report of an import with the errors as German sentences.</summary>
internal sealed record ImportResponse(bool TrialRun, bool Stored, IReadOnlyList<ImportedMandantResponse> Mandanten)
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

internal static class MandantEndpoints
{
    /// <summary>
    /// The group every endpoint that serves data of a Mandant belongs to. Its filter checks on
    /// each request that the signed-in user may work in the Mandant named in the path, and only
    /// then opens it. Never map such an endpoint anywhere else.
    /// </summary>
    public static RouteGroupBuilder MapMandantGroup(this RouteGroupBuilder api) =>
        api.MapGroup("/mandanten/{mandantId:guid}").AddEndpointFilter<MandantAccessFilter>();

    public static RouteGroupBuilder MapMandantEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/mandanten", async (ClaimsPrincipal principal, IMandantAccessService directory, CancellationToken cancellationToken) =>
                TypedResults.Ok(await directory.ListForUserAsync(principal.ToCurrentUser().Id, cancellationToken)))
            .WithName("ListOwnMandanten")
            .WithSummary("Lists the Mandanten the signed-in user may work in.");

        var mandant = api.MapMandantGroup();

        mandant.MapGet("/", (HttpContext context) => TypedResults.Ok(MandantAccessFilter.OpenMandant(context)))
            .WithName("GetMandant")
            .WithSummary("Returns one Mandant.");

        mandant.MapGet("/audit", async (long? before, int? take, IAuditLogService log, CancellationToken cancellationToken) =>
                TypedResults.Ok(await log.ListForCurrentMandantAsync(before, take ?? IAuditLogService.DefaultPageSize, cancellationToken)))
            .WithName("ListMandantAudit")
            .WithSummary("Returns the change log of one Mandant, newest first.");

        return api;
    }

    /// <summary>The administrator's part: Mandanten, who may work in them, and the administrative change log.</summary>
    public static RouteGroupBuilder MapMandantAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin")
            .RequireAuthorization(AuthPolicies.Admin)
            .AddEndpointFilter<ActiveAdminFilter>();

        admin.MapGet("/mandanten", async (IMandantAdministrationService administration, CancellationToken cancellationToken) =>
                TypedResults.Ok(await administration.ListAsync(cancellationToken)))
            .WithName("ListAllMandanten")
            .WithSummary("Lists all Mandanten and who has access to each.");

        admin.MapPost("/mandanten", async (MandantInput request, IMandantAdministrationService administration, CancellationToken cancellationToken) =>
                ToResponse(await administration.CreateAsync(request, cancellationToken)))
            .WithName("CreateMandant")
            .WithSummary("Creates a Mandant. Nobody has access to it until users are assigned.");

        admin.MapPut("/mandanten/{id:guid}", async (Guid id, MandantInput request, IMandantAdministrationService administration, CancellationToken cancellationToken) =>
                ToResponse(await administration.UpdateAsync(id, request, cancellationToken)))
            .WithName("UpdateMandant")
            .WithSummary("Changes name and kind of a Mandant.");

        admin.MapPut("/mandanten/{id:guid}/users", async (Guid id, SetMandantUsersRequest request, IMandantAdministrationService administration, CancellationToken cancellationToken) =>
                ToResponse(await administration.SetUsersAsync(id, request.UserIds ?? [], cancellationToken)))
            .WithName("SetMandantUsers")
            .WithSummary("Replaces the list of users who may work in a Mandant.");

        admin.MapPost("/stammdaten-import", async (bool? trialRun, [FromBody] SeedFile file, IStammdatenImportService import, CancellationToken cancellationToken) =>
                TypedResults.Ok(ImportResponse.From(await import.ImportAsync(file, trialRun ?? false, cancellationToken))))
            .WithBodyLimit(RequestLimits.ImportBodyBytes)
            .WithName("ImportStammdaten")
            .WithSummary("Creates whole Mandanten with their master data from an uploaded file. Existing Mandanten are never touched.");

        admin.MapGet("/audit", async (long? before, int? take, IAuditLogService log, CancellationToken cancellationToken) =>
                TypedResults.Ok(await log.ListAdministrativeAsync(before, take ?? IAuditLogService.DefaultPageSize, cancellationToken)))
            .WithName("ListAdministrativeAudit")
            .WithSummary("Returns changes to Mandanten, access and user accounts, newest first.");

        return api;
    }

    private static Results<Ok<MandantWithAccess>, ValidationProblem, ProblemHttpResult> ToResponse(MandantAdminResult result)
    {
        if (result.Mandant is { } mandant)
        {
            return TypedResults.Ok(mandant);
        }

        return result.Error switch
        {
            MandantAdminError.InvalidName => Invalid(
                "name",
                $"Bitte einen Namen mit höchstens {Mandant.NameMaxLength} Zeichen eingeben."),
            MandantAdminError.InvalidType => Invalid("type", "Bitte die Art des Mandanten wählen."),
            MandantAdminError.UnknownUser => Invalid("userIds", "Mindestens einen der gewählten Zugänge gibt es nicht."),
            _ => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Mandant nicht gefunden",
                detail: "Diesen Mandanten gibt es nicht."),
        };
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "Die Eingabe wurde nicht übernommen.");
}

/// <summary>
/// The access check of the Mandantentrennung. A user without access gets the same answer as
/// for a Mandant that does not exist, and being an administrator makes no difference.
/// </summary>
internal sealed class MandantAccessFilter(IMandantAccessService directory, MandantScope scope) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var userId = http.User.ToCurrentUser().Id;
        var mandant = Guid.TryParse(http.GetRouteValue("mandantId")?.ToString(), out var mandantId)
            ? await directory.FindForUserAsync(userId, mandantId, http.RequestAborted)
            : null;

        if (mandant is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Mandant nicht gefunden",
                detail: "Diesen Mandanten gibt es nicht, oder er ist diesem Zugang nicht zugeordnet.");
        }

        // From here on every query of this request sees the data of this one Mandant.
        scope.Open(mandant.Id);
        http.Items[typeof(MandantSummary)] = mandant;
        return await next(context);
    }

    /// <summary>The Mandant the filter opened for this request.</summary>
    public static MandantSummary OpenMandant(HttpContext context) =>
        context.Items[typeof(MandantSummary)] as MandantSummary
        ?? throw new InvalidOperationException("No Mandant is open; the endpoint is not part of the Mandant group.");
}

/// <summary>Records the signed-in user as the author of changes; without a session it is the system.</summary>
internal sealed class HttpActorProvider(IHttpContextAccessor accessor) : IActorProvider
{
    public Actor Current
    {
        get
        {
            if (accessor.HttpContext?.User is not { Identity.IsAuthenticated: true } principal)
            {
                return Actor.System;
            }

            // The device that fetches backups is signed in, but it is not a person.
            if (principal.HasClaim(claim => claim.Type == Backup.BackupEndpoints.TokenClaim))
            {
                return Actor.System;
            }

            var user = principal.ToCurrentUser();
            return new Actor(
                Domain.Audit.AuditActorKind.User,
                user.Id,
                string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email : user.DisplayName);
        }
    }
}
