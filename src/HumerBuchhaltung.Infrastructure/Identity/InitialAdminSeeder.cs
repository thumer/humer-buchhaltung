using HumerBuchhaltung.Application;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Makes sure the first administrator exists. The account is created without a password;
/// the person sets one through "forgot password", which proves control of the mailbox.
/// </summary>
internal sealed partial class InitialAdminSeeder(
    IServiceScopeFactory scopeFactory,
    IOptions<AppOptions> options,
    TimeProvider timeProvider,
    ILogger<InitialAdminSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var email = options.Value.InitialAdminEmail?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            if (await users.FindByEmailAsync(email) is not null)
            {
                return;
            }

            var admin = new AppUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                DisplayName = "Administrator",
                IsAdmin = true,
                CreatedAt = timeProvider.GetUtcNow(),
            };
            var result = await users.CreateAsync(admin);
            if (result.Succeeded)
            {
                LogCreated(logger);
            }
            else
            {
                LogFailed(logger, string.Join(", ", result.Errors.Select(error => error.Code)));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The application must still start (and report "degraded") when the database is down.
            LogUnavailable(logger, exception);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Initial administrator account created.")]
    private static partial void LogCreated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Initial administrator account could not be created: {Errors}")]
    private static partial void LogFailed(ILogger logger, string errors);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Initial administrator account could not be checked; the database is not available.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}
