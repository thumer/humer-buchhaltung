using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;

namespace HumerBuchhaltung.Api.Operations;

internal static class Telemetry
{
    private const string ConnectionStringName = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    /// Sends requests, failures and timings to Application Insights when it is configured
    /// (in Azure). Recorded are paths, status codes and durations; no request or response
    /// bodies, no addresses, no signed-in names. Paths contain IDs only. The application
    /// signs in with its managed identity; the service accepts no keys.
    /// </summary>
    public static IServiceCollection AddTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration[ConnectionStringName];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return services;
        }

        services.AddOpenTelemetry().UseAzureMonitor(monitor =>
        {
            monitor.ConnectionString = connectionString;
            monitor.Credential = new DefaultAzureCredential();

            // The live view keeps an extra connection open and shows single requests as they
            // happen; nothing here needs that.
            monitor.EnableLiveMetrics = false;
        });
        return services;
    }
}
