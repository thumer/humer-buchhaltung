using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Demo mode only: fills an empty demo database with fictitious people and Mandanten, so that every page
/// can be shown and browser-tested with the real services. Runs once; an existing demo
/// database is left as it is. To start over, drop the database and run the DbMigrator again.
/// </summary>
internal sealed partial class DemoDataSeeder(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<DemoDataSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // The schema is never changed at application start, not even here.
        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count > 0)
        {
            throw new InvalidOperationException(
                "The demo database is missing or not up to date. Bring it to the current schema first: " +
                "dotnet run --project src/HumerBuchhaltung.DbMigrator -- --connection \"<connection string of the demo profile>\"");
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var needsUsers = await users.FindByIdAsync(DemoUser.Id.ToString()) is null;
        var needsMandanten = !await context.Mandanten.AnyAsync(cancellationToken);
        if (!needsUsers && !needsMandanten)
        {
            return;
        }

        // Each part all or nothing: a half-filled part would never be completed, because its
        // first record marks it as filled.
        await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var now = timeProvider.GetUtcNow();
            if (needsUsers)
            {
                await SeedUsersAsync(users, now);
            }

            if (needsMandanten)
            {
                await SeedMandantenAsync(context, now, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        });

        LogSeeded(logger);
    }

    /// <summary>
    /// Three fictitious Mandanten, one of each kind. The demo user works in two of them and,
    /// although an administrator, has no access to the third: that shows the separation.
    /// </summary>
    private static async Task SeedMandantenAsync(AppDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var sonnenstrom = Mandant.Create(MandantId(1), "Sonnenstrom Muster GesbR", MandantType.Personengemeinschaft, now.AddDays(-37));
        var vermittlung = Mandant.Create(MandantId(2), "Bernd Beispiel Vermittlung", MandantType.Einzelunternehmen, now.AddDays(-37));
        var privat = Mandant.Create(MandantId(3), "Anna Muster privat", MandantType.Privatperson, now.AddDays(-36));
        context.AddRange(sonnenstrom, vermittlung, privat);

        var anna = NewId(1);
        var bernd = NewId(2);
        context.AddRange(
            MandantAccess.Grant(sonnenstrom.Id, DemoUser.Id, now.AddDays(-37)),
            MandantAccess.Grant(sonnenstrom.Id, anna, now.AddDays(-37)),
            MandantAccess.Grant(sonnenstrom.Id, bernd, now.AddDays(-37)),
            MandantAccess.Grant(vermittlung.Id, DemoUser.Id, now.AddDays(-37)),
            MandantAccess.Grant(vermittlung.Id, bernd, now.AddDays(-37)),
            MandantAccess.Grant(privat.Id, anna, now.AddDays(-36)));
        await context.SaveChangesAsync(cancellationToken);
    }

    private static Guid MandantId(int number) => new($"00000000-0000-7000-8000-0000000da7a{number}");

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SeedUsersAsync(UserManager<AppUser> users, DateTimeOffset now)
    {
        var demo = await CreateAsync(users, DemoUser.Id, DemoUser.Email, DemoUser.DisplayName, isAdmin: true, now.AddDays(-40), DemoUser.Password);
        await ActivateSecondFactorAsync(users, demo, now.AddMinutes(-5));

        var anna = await CreateAsync(users, NewId(1), "anna.muster@example.invalid", "Anna Muster", false, now.AddDays(-38), RandomPassword());
        await ActivateSecondFactorAsync(users, anna, now.AddDays(-1));

        // Locked for a few minutes, as after too many wrong passwords.
        var bernd = await CreateAsync(users, NewId(2), "bernd.beispiel@example.invalid", "Bernd Beispiel", false, now.AddDays(-38), RandomPassword());
        await ActivateSecondFactorAsync(users, bernd, now.AddDays(-9));
        await users.SetLockoutEndDateAsync(bernd, now.AddMinutes(12));

        // Invited: no password yet.
        await CreateAsync(users, NewId(3), "clara.probe@example.invalid", "Clara Probe", false, now.AddDays(-2), password: null);

        // Deactivated by an administrator.
        var dora = await CreateAsync(users, NewId(4), "dora.vorlage@example.invalid", "Dora Vorlage", false, now.AddDays(-30), RandomPassword());
        await ActivateSecondFactorAsync(users, dora, now.AddDays(-20));
        await users.SetLockoutEndDateAsync(dora, DateTimeOffset.MaxValue);
    }

    private static Guid NewId(int number) => new($"00000000-0000-7000-8000-00000000d3a{number}");

    // Nobody signs in as these people; the password only makes the account count as active.
    private static string RandomPassword() => $"demo-{Guid.NewGuid():N}";

    private static async Task<AppUser> CreateAsync(
        UserManager<AppUser> users,
        Guid id,
        string email,
        string displayName,
        bool isAdmin,
        DateTimeOffset createdAt,
        string? password)
    {
        var user = new AppUser
        {
            Id = id,
            UserName = email,
            Email = email,
            EmailConfirmed = password is not null,
            DisplayName = displayName,
            IsAdmin = isAdmin,
            CreatedAt = createdAt,
        };
        var result = password is null
            ? await users.CreateAsync(user)
            : await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Demo user could not be created: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }

        return user;
    }

    private static async Task ActivateSecondFactorAsync(UserManager<AppUser> users, AppUser user, DateTimeOffset lastSignInAt)
    {
        await users.ResetAuthenticatorKeyAsync(user);
        await users.SetTwoFactorEnabledAsync(user, true);
        user.LastSignInAt = lastSignInAt;
        await users.UpdateAsync(user);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo database filled with fictitious data.")]
    private static partial void LogSeeded(ILogger logger);
}

public static class DemoDataExtensions
{
    /// <summary>Demo mode only: fills an empty demo database with fictitious data at startup.</summary>
    public static IServiceCollection AddDemoData(this IServiceCollection services) =>
        services.AddHostedService<DemoDataSeeder>();
}
