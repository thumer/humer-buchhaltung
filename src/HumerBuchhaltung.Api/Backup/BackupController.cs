using System.Security.Claims;
using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Api.Operations;
using HumerBuchhaltung.Application.Backup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Backup;

/// <summary>
/// What the device that fetches backups calls. These endpoints are the one place where a
/// machine gets in without a person's session and second factor: with a backup token, to
/// read only, and everything handed out is encrypted for a key the device does not have.
/// </summary>
/// <remarks>No rate limit: one backup run asks for every new file, and the token is far too long to guess.</remarks>
[Route("api/backup")]
[Authorize(Policy = AuthPolicies.Backup)]
public sealed class BackupController(IBackupService service) : ApiController
{
    [HttpGet("plan", Name = "GetBackupPlan")]
    [EndpointSummary("Says what a backup consists of right now: the key it is encrypted for and the stored files.")]
    public async Task<Results<Ok<BackupPlan>, ProblemHttpResult>> GetPlanAsync(CancellationToken cancellationToken) =>
        await service.GetPlanAsync(AppVersion.Current, cancellationToken) is { } plan ? TypedResults.Ok(plan) : NoKey();

    [HttpGet("database", Name = "GetBackupDatabase")]
    [EndpointSummary("Streams the whole database as of one moment, encrypted.")]
    public async Task<IResult> GetDatabaseAsync(CancellationToken cancellationToken)
    {
        // Checked before the answer starts: afterwards the status can no longer be changed.
        if (!await service.HasKeyAsync(cancellationToken))
        {
            return NoKey();
        }

        StartStream();
        await service.WriteDatabaseAsync(Response.Body, cancellationToken);
        return Results.Empty;
    }

    [HttpGet("files/{name}", Name = "GetBackupFile")]
    [EndpointSummary("Streams one stored file, encrypted.")]
    public async Task<IResult> GetFileAsync(string name, CancellationToken cancellationToken)
    {
        // Checked before the answer starts: afterwards the status can no longer be changed.
        var status = await service.CheckFileAsync(name, cancellationToken);
        switch (status)
        {
            case BackupFileStatus.Available:
                break;
            case BackupFileStatus.NoKey:
                return NoKey();
            case BackupFileStatus.NotFound:
                return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound);
            default:
                throw UnexpectedOutcome.Of(status);
        }

        StartStream();
        await service.WriteFileAsync(name, Response.Body, cancellationToken);
        return Results.Empty;
    }

    [HttpPost("completed", Name = "ReportBackupCompleted")]
    [EndpointSummary("Records that the device stored a complete backup.")]
    public async Task<NoContent> ReportCompletedAsync(BackupReport report, CancellationToken cancellationToken)
    {
        await service.RecordCompletedAsync(Guid.Parse(User.FindFirstValue(BackupTokenHandler.TokenClaim)!), report, cancellationToken);
        return TypedResults.NoContent();
    }

    private void StartStream()
    {
        Response.ContentType = "application/octet-stream";

        // Sent as it is produced; nothing is collected in memory first.
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
    }

    private static ProblemHttpResult NoKey() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Sicherung nicht eingerichtet",
            detail: "Es ist noch kein Schlüssel für die Sicherung hinterlegt. Ohne ihn gibt die Anwendung nichts heraus.");
}
