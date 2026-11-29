using System.Security.Claims;
using System.Text.Encodings.Web;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Users;
using HumerBuchhaltung.Application.Backup;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Backup;

internal sealed record SetBackupKeyRequest(string? PublicKeyPem);

internal sealed record CreateBackupTokenRequest(string? Name);

/// <summary>A new token. <see cref="Token"/> is shown this once and cannot be retrieved again.</summary>
internal sealed record CreatedBackupToken(string Token, BackupTokenInfo Info);

internal static class BackupEndpoints
{
    public const string TokenScheme = "BackupToken";
    public const string TokenClaim = "hb:backup";

    private const string NoKeyTitle = "Sicherung nicht eingerichtet";
    private const string NoKeyDetail = "Es ist noch kein Schlüssel für die Sicherung hinterlegt. Ohne ihn gibt die Anwendung nichts heraus.";

    /// <summary>
    /// What the device that fetches backups calls. These endpoints are the one place where a
    /// machine gets in without a person's session and second factor: with a backup token, to
    /// read only, and everything handed out is encrypted for a key the device does not have.
    /// </summary>
    public static RouteGroupBuilder MapBackupEndpoints(this RouteGroupBuilder api)
    {
        // No rate limit: one backup run asks for every new file, and the token is far too long to guess.
        var backup = api.MapGroup("/backup").RequireAuthorization(AuthPolicies.Backup);

        backup.MapGet("/plan", async Task<Results<Ok<BackupPlan>, ProblemHttpResult>> (IBackupService service, CancellationToken cancellationToken) =>
                await service.GetPlanAsync(AppVersion.Current, cancellationToken) is { } plan ? TypedResults.Ok(plan) : NoKey())
            .WithName("GetBackupPlan")
            .WithSummary("Says what a backup consists of right now: the key it is encrypted for and the stored files.");

        backup.MapGet("/database", async (HttpContext context, IBackupService service, CancellationToken cancellationToken) =>
            {
                // Checked before the answer starts: afterwards the status can no longer be changed.
                if (!await service.HasKeyAsync(cancellationToken))
                {
                    return (IResult)NoKey();
                }

                Streamed(context);
                await service.WriteDatabaseAsync(context.Response.Body, cancellationToken);
                return Results.Empty;
            })
            .WithName("GetBackupDatabase")
            .WithSummary("Streams the whole database as of one moment, encrypted.");

        backup.MapGet("/files/{name}", async (string name, HttpContext context, IBackupService service, CancellationToken cancellationToken) =>
            {
                // Checked before the answer starts: afterwards the status can no longer be changed.
                var status = await service.CheckFileAsync(name, cancellationToken);
                switch (status)
                {
                    case BackupFileStatus.Available:
                        break;
                    case BackupFileStatus.NoKey:
                        return (IResult)NoKey();
                    case BackupFileStatus.NotFound:
                        return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound);
                    default:
                        throw UnexpectedOutcome.Of(status);
                }

                Streamed(context);
                await service.WriteFileAsync(name, context.Response.Body, cancellationToken);
                return Results.Empty;
            })
            .WithName("GetBackupFile")
            .WithSummary("Streams one stored file, encrypted.");

        backup.MapPost("/completed", async (BackupReport report, ClaimsPrincipal principal, IBackupService service, CancellationToken cancellationToken) =>
            {
                await service.RecordCompletedAsync(Guid.Parse(principal.FindFirstValue(TokenClaim)!), report, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("ReportBackupCompleted")
            .WithSummary("Records that the device stored a complete backup.");

        return api;
    }

    /// <summary>Setting up and watching the backup. For administrators.</summary>
    public static RouteGroupBuilder MapBackupAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/backup")
            .RequireAuthorization(AuthPolicies.Admin)
            .AddEndpointFilter<ActiveAdminFilter>();

        admin.MapGet("/", async (IBackupAdministrationService administration, CancellationToken cancellationToken) =>
                TypedResults.Ok(await administration.GetStatusAsync(cancellationToken)))
            .WithName("GetBackupStatus")
            .WithSummary("Returns whether backups are set up and when the last one was reported.");

        admin.MapPut("/key", async Task<Results<Ok<BackupStatus>, ValidationProblem>> (SetBackupKeyRequest request, IBackupAdministrationService administration, CancellationToken cancellationToken) =>
                await administration.SetKeyAsync(request.PublicKeyPem, cancellationToken) switch
                {
                    BackupKeyProblem.TooSmall => Invalid("publicKeyPem", "Der Schlüssel ist zu kurz. Nötig ist ein RSA-Schlüssel mit mindestens 3072 Bit."),
                    BackupKeyProblem.NotAPublicKey => Invalid("publicKeyPem", "Das ist kein öffentlicher RSA-Schlüssel im PEM-Format."),
                    _ => TypedResults.Ok(await administration.GetStatusAsync(cancellationToken)),
                })
            .WithName("SetBackupKey")
            .WithSummary("Registers the public key future backups are encrypted for.");

        admin.MapPost("/tokens", async Task<Results<Ok<CreatedBackupToken>, ValidationProblem>> (CreateBackupTokenRequest request, IBackupAdministrationService administration, CancellationToken cancellationToken) =>
                await administration.CreateTokenAsync(request.Name, cancellationToken) is { } created
                    ? TypedResults.Ok(new CreatedBackupToken(created.Token, created.Info))
                    : Invalid("name", "Bitte eine Bezeichnung mit höchstens 100 Zeichen eingeben."))
            .WithName("CreateBackupToken")
            .WithSummary("Creates the credential for the device that fetches backups. It is shown once.");

        admin.MapDelete("/tokens/{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, IBackupAdministrationService administration, CancellationToken cancellationToken) =>
                await administration.RevokeTokenAsync(id, cancellationToken)
                    ? TypedResults.NoContent()
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound))
            .WithName("RevokeBackupToken")
            .WithSummary("Revokes a backup token; it stops working at once.");

        return api;
    }

    private static void Streamed(HttpContext context)
    {
        context.Response.ContentType = "application/octet-stream";

        // Sent as it is produced; nothing is collected in memory first.
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
    }

    private static ProblemHttpResult NoKey() =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: NoKeyTitle, detail: NoKeyDetail);

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "Die Eingabe wurde nicht übernommen.");
}

/// <summary>
/// Recognises the device that fetches backups by its token in the "Authorization: Bearer" header.
/// Such a request is not a person: it gets the backup endpoints and nothing else.
/// </summary>
internal sealed class BackupTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IBackupAdministrationService administration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string Bearer = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var tokenId = await administration.AuthenticateAsync(header[Bearer.Length..].Trim(), Context.RequestAborted);
        if (tokenId is null)
        {
            return AuthenticateResult.Fail("Unknown or revoked backup token.");
        }

        var identity = new ClaimsIdentity([new Claim(BackupEndpoints.TokenClaim, tokenId.Value.ToString())], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
