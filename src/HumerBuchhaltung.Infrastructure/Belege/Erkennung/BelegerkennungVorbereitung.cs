using HumerBuchhaltung.Application.Belege;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>
/// Creates the analyzer of the Belegerkennung shortly after the start, so that the first person who
/// clicks „Erkennen“ does not wait for it (creating it can take longer than an analysis). Sends no
/// document. A failure is logged; the first recognition then tries again.
/// </summary>
/// <remarks>
/// Nothing may escape from here: an exception of a background service stops the whole application,
/// and the Belegerkennung is a convenience the books must never depend on.
/// </remarks>
internal sealed partial class BelegerkennungVorbereitung(IServiceScopeFactory scopes, ILogger<BelegerkennungVorbereitung> logger) : BackgroundService
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(Delay, stoppingToken);
            await using var scope = scopes.CreateAsyncScope();
            if (scope.ServiceProvider.GetRequiredService<IBelegErkennung>() is ContentUnderstandingBelegErkennung erkennung)
            {
                await erkennung.VorbereitenAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application stops before it was needed.
        }
#pragma warning disable CA1031 // By design: whatever goes wrong here must not stop the application (see remarks).
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogPreparationFailed(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Preparing the analyzer of the Belegerkennung failed ({ErrorType}); the first recognition tries again.")]
    private static partial void LogPreparationFailed(ILogger logger, string errorType);
}
