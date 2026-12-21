using System.Diagnostics;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using HumerBuchhaltung.Application.Postfach;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// The secret store in Azure Key Vault, reached with the identity of the application (role „Key Vault Secrets Officer“ on
/// the vault: read, write, delete and purge secrets).
/// </summary>
/// <remarks>
/// <para>
/// The vault keeps deleted secrets for a while (soft delete) and has no purge protection, so removing a secret deletes it,
/// waits until the deletion is complete and then purges it: once a connection is forgotten, its token is gone for good.
/// </para>
/// <para>
/// A failure becomes a <see cref="GeheimnisspeicherException"/> with the error code or the status of the vault – never its
/// message and never the original exception, whose text carries the answer of the vault. The log gets the operation, the
/// code and the duration; never a name or a value.
/// </para>
/// </remarks>
internal sealed partial class KeyVaultGeheimnisspeicher : IGeheimnisspeicher
{
    /// <summary>How long removing waits for the vault to finish deleting before it purges.</summary>
    internal static readonly TimeSpan MaxLoeschdauer = TimeSpan.FromMinutes(1);

    private const int SetzenVersuche = 5;

    private readonly SecretClient _client;
    private readonly ILogger<KeyVaultGeheimnisspeicher> _logger;
    private readonly TimeSpan _wartezeit;

    public KeyVaultGeheimnisspeicher(SecretClient client, ILogger<KeyVaultGeheimnisspeicher> logger)
        : this(client, logger, TimeSpan.FromSeconds(2))
    {
    }

    /// <param name="wartezeit">How long to wait before writing again over a secret that is still being purged.</param>
    internal KeyVaultGeheimnisspeicher(SecretClient client, ILogger<KeyVaultGeheimnisspeicher> logger, TimeSpan wartezeit)
    {
        _client = client;
        _logger = logger;
        _wartezeit = wartezeit;
    }

    public bool IsAvailable => true;

    public Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken) =>
        AusfuehrenAsync("read", async () =>
        {
            try
            {
                var secret = (await _client.GetSecretAsync(name, cancellationToken: cancellationToken)).Value;
                return new Geheimnis(secret.Value, secret.Properties.UpdatedOn ?? secret.Properties.CreatedOn);
            }
            catch (RequestFailedException exception) when (exception.Status == 404)
            {
                // Never written, or deleted and not yet purged: there is no secret to read.
                return null;
            }
        }, cancellationToken);

    public Task SetzenAsync(string name, string wert, CancellationToken cancellationToken) =>
        AusfuehrenAsync<object?>("write", async () =>
        {
            for (var versuch = 1; ; versuch++)
            {
                try
                {
                    await _client.SetSecretAsync(name, wert, cancellationToken);
                    return null;
                }
                catch (RequestFailedException exception) when (exception.Status == 409 && versuch < SetzenVersuche)
                {
                    // A deleted secret of that name still waits in the vault (a removal stopped before its purge); it has
                    // to be purged before the name can be written again, and the purge takes a moment.
                    LogConflict(_logger, versuch);
                    await PurgenAsync(name, cancellationToken);
                    await Task.Delay(_wartezeit, cancellationToken);
                }
            }
        }, cancellationToken);

    public Task EntfernenAsync(string name, CancellationToken cancellationToken) =>
        AusfuehrenAsync<object?>("remove", async () =>
        {
            try
            {
                var operation = await _client.StartDeleteSecretAsync(name, cancellationToken);
                using var frist = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                frist.CancelAfter(MaxLoeschdauer);
                try
                {
                    await operation.WaitForCompletionAsync(frist.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new GeheimnisspeicherException("delete_timeout");
                }
            }
            catch (RequestFailedException exception) when (exception.Status == 404)
            {
                // Nothing to delete; a deleted one left over from an earlier attempt is still purged below.
            }

            await PurgenAsync(name, cancellationToken);
            return null;
        }, cancellationToken);

    /// <summary>Purges a deleted secret; nothing happens when there is none.</summary>
    private async Task PurgenAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            await _client.PurgeDeletedSecretAsync(name, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
        }
    }

    private async Task<T> AusfuehrenAsync<T>(string operation, Func<Task<T>> ausfuehren, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var ergebnis = await ausfuehren();
            LogDone(_logger, operation, watch.ElapsedMilliseconds);
            return ergebnis;
        }
        catch (GeheimnisspeicherException exception)
        {
            LogFailed(_logger, operation, exception.Code, watch.ElapsedMilliseconds);
            throw;
        }
        catch (RequestFailedException exception)
        {
            var code = Code(exception);
            LogFailed(_logger, operation, code, watch.ElapsedMilliseconds);
            throw new GeheimnisspeicherException(code);
        }
        catch (AuthenticationFailedException)
        {
            LogFailed(_logger, operation, "credential", watch.ElapsedMilliseconds);
            throw new GeheimnisspeicherException("credential");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(_logger, operation, "timeout", watch.ElapsedMilliseconds);
            throw new GeheimnisspeicherException("timeout");
        }
    }

    /// <summary>The error code of the vault (<c>Forbidden</c>, <c>SecretNotFound</c>), else its status; never the message.</summary>
    internal static string Code(RequestFailedException exception) =>
        PostfachFehlercode.Kurz(exception.ErrorCode) ?? (exception.Status == 0 ? "unreachable" : exception.Status.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [LoggerMessage(Level = LogLevel.Debug, Message = "Key Vault {Operation} done after {ElapsedMs} ms.")]
    private static partial void LogDone(ILogger logger, string operation, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Key Vault {Operation} failed with {Code} after {ElapsedMs} ms.")]
    private static partial void LogFailed(ILogger logger, string operation, string code, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Key Vault write found a deleted secret of the same name (attempt {Attempt}); purging it first.")]
    private static partial void LogConflict(ILogger logger, int attempt);
}
