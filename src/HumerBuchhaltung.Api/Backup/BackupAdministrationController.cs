using HumerBuchhaltung.Application.Backup;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Backup;

public sealed record SetBackupKeyRequest(string? PublicKeyPem);

public sealed record CreateBackupTokenRequest(string? Name);

/// <summary>A new token. <see cref="Token"/> is shown this once and cannot be retrieved again.</summary>
public sealed record CreatedBackupToken(string Token, BackupTokenInfo Info);

/// <summary>Setting up and watching the backup. For administrators.</summary>
[Route("api/admin/backup")]
public sealed class BackupAdministrationController(IBackupAdministrationService administration) : AdminApiController
{
    [HttpGet(Name = "GetBackupStatus")]
    [EndpointSummary("Returns whether backups are set up and when the last one was reported.")]
    public async Task<Ok<BackupStatus>> GetStatusAsync(CancellationToken cancellationToken) =>
        TypedResults.Ok(await administration.GetStatusAsync(cancellationToken));

    [HttpPut("key", Name = "SetBackupKey")]
    [EndpointSummary("Registers the public key future backups are encrypted for.")]
    public async Task<Results<Ok<BackupStatus>, ValidationProblem>> SetKeyAsync(
        SetBackupKeyRequest request,
        CancellationToken cancellationToken) =>
        await administration.SetKeyAsync(request.PublicKeyPem, cancellationToken) switch
        {
            BackupKeyProblem.TooSmall => InvalidInput.Field("publicKeyPem", "Der Schlüssel ist zu kurz. Nötig ist ein RSA-Schlüssel mit mindestens 3072 Bit."),
            BackupKeyProblem.NotAPublicKey => InvalidInput.Field("publicKeyPem", "Das ist kein öffentlicher RSA-Schlüssel im PEM-Format."),
            _ => TypedResults.Ok(await administration.GetStatusAsync(cancellationToken)),
        };

    [HttpPost("tokens", Name = "CreateBackupToken")]
    [EndpointSummary("Creates the credential for the device that fetches backups. It is shown once.")]
    public async Task<Results<Ok<CreatedBackupToken>, ValidationProblem>> CreateTokenAsync(
        CreateBackupTokenRequest request,
        CancellationToken cancellationToken) =>
        await administration.CreateTokenAsync(request.Name, cancellationToken) is { } created
            ? TypedResults.Ok(new CreatedBackupToken(created.Token, created.Info))
            : InvalidInput.Field("name", "Bitte eine Bezeichnung mit höchstens 100 Zeichen eingeben.");

    [HttpDelete("tokens/{id:guid}", Name = "RevokeBackupToken")]
    [EndpointSummary("Revokes a backup token; it stops working at once.")]
    public async Task<Results<NoContent, ProblemHttpResult>> RevokeTokenAsync(Guid id, CancellationToken cancellationToken) =>
        await administration.RevokeTokenAsync(id, cancellationToken)
            ? TypedResults.NoContent()
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound);
}
