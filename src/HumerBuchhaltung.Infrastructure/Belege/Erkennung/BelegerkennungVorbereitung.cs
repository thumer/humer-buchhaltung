using HumerBuchhaltung.Application.Belege;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>
/// Creates the analyzer of the Belegerkennung shortly after the start, so that the first person who
/// clicks „Erkennen“ does not wait for it (creating it can take longer than an analysis). Sends no
/// document. A failure is logged; the first recognition then tries again.
/// </summary>
internal sealed class BelegerkennungVorbereitung(IServiceScopeFactory scopes) : BackgroundService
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
    }
}
