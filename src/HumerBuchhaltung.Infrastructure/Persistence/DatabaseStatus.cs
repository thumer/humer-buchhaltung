using HumerBuchhaltung.Application.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Persistence;

internal sealed partial class DatabaseStatus(IServiceProvider services, ILogger<DatabaseStatus> logger) : IDatabaseStatus
{
    public async Task<DatabaseState> CheckAsync(CancellationToken cancellationToken)
    {
        // The context is only registered when a connection string is configured.
        var context = services.GetService<AppDbContext>();
        if (context is null)
        {
            return DatabaseState.NotConfigured;
        }

        // The health endpoint must answer quickly even while the database is down,
        // so the check gets its own short deadline instead of waiting for all retries.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(CheckTimeout);

        try
        {
            return await context.Database.CanConnectAsync(deadline.Token)
                ? DatabaseState.Reachable
                : DatabaseState.Unreachable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DatabaseState.Unreachable;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogUnreachable(logger, exception);
            return DatabaseState.Unreachable;
        }
    }

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database health check failed.")]
    private static partial void LogUnreachable(ILogger logger, Exception exception);
}
