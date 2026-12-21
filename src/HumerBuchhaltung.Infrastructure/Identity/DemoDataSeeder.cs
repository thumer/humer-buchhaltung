using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Infrastructure.Anlagen;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
        if (await users.FindByIdAsync(DemoUser.Id.ToString()) is null)
        {
            // All or nothing: half the people would never be completed, because the demo
            // user marks this part as done.
            await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                context.ChangeTracker.Clear();
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                await SeedUsersAsync(users, timeProvider.GetUtcNow());
                await transaction.CommitAsync(cancellationToken);
            });
            context.ChangeTracker.Clear();
        }

        // The fictitious Mandanten come in through the same import an administrator uses for
        // the real ones. It skips Mandanten that exist already, so it can run at every start.
        var import = scope.ServiceProvider.GetRequiredService<IStammdatenImportService>();
        var report = await import.ImportAsync(DemoSeed.Load(), trialRun: false, cancellationToken);
        if (report.Mandanten.Any(mandant => mandant.Outcome == ImportOutcome.Invalid))
        {
            throw new InvalidOperationException("The demo seed file has errors; see the test of the demo data.");
        }

        if (report.Mandanten.Any(mandant => mandant.Outcome == ImportOutcome.Created))
        {
            LogSeeded(logger);
        }

        await DemoBuchungenSeeder.SeedAsync(scope.ServiceProvider, timeProvider.GetUtcNow(), cancellationToken);
        await SeedBackupAsync(scope.ServiceProvider, context, timeProvider.GetUtcNow(), cancellationToken);
        await Belege.DemoBelegeSeeder.SeedAsync(scopeFactory, cancellationToken);
        await DemoAnlagenSeeder.SeedAsync(scopeFactory, cancellationToken);

        // After the Belege it takes along, before the quarters are reported (it seeds a fresh database only).
        await Buchhaltung.DemoVorschlaegeSeeder.SeedAsync(scopeFactory, cancellationToken);
        await Pruefung.DemoPruefungSeeder.SeedAsync(scopeFactory, cancellationToken);

        // Last: reporting locks the quarters, so every other step that adds Buchungen comes first.
        await Uva.DemoUvaSeeder.SeedAsync(scopeFactory, cancellationToken);
        await Fahrten.DemoFahrtenSeeder.SeedAsync(scopeFactory, cancellationToken);
        await Eigenverbrauch.DemoEigenverbrauchSeeder.SeedAsync(scopeFactory, cancellationToken);

        // The Arbeitnehmerveranlagung of the private Mandant; independent of the books above.
        await Veranlagung.DemoLohnzettelSeeder.SeedAsync(scopeFactory, timeProvider.GetUtcNow(), cancellationToken);
        await Veranlagung.DemoVeranlagungSeeder.SeedAsync(scopeFactory, timeProvider.GetUtcNow(), cancellationToken);

        // After the reported quarters: its invoices lie in the fourth quarter, the open one.
        await Rechnungen.DemoRechnungenSeeder.SeedAsync(scopeFactory, cancellationToken);

        // After the Buchungen it fits: a statement of the fourth quarter, the open one.
        await Bank.DemoBankSeeder.SeedAsync(scopeFactory, timeProvider.GetUtcNow(), cancellationToken);

        // After the statement: a repair booked from its bank line and again from its invoice, to be merged.
        await Buchhaltung.DemoDoppelteSeeder.SeedAsync(scopeFactory, timeProvider.GetUtcNow(), cancellationToken);

        // After the Belege and the books above, which it leaves alone: the invented mailbox, fetched once by both firms.
        await Postfach.DemoPostfachSeeder.SeedAsync(scopeFactory, timeProvider.GetUtcNow(), cancellationToken);

        // Invented Unterlagen for the Steuerwissen, before the Assistent reads.
        await Steuerwissen.DemoSteuerwissenSeeder.SeedAsync(scopeFactory, cancellationToken);

        // Last: its answers read everything above.
        await Assistent.DemoAssistentSeeder.SeedAsync(scopeFactory, timeProvider, cancellationToken);
    }

    /// <summary>
    /// Shows a backup that is set up and arrives every night. Runs at every start and adds the
    /// nights that are missing, so that the demo looks like a system in use whenever it is opened.
    /// </summary>
    private static async Task SeedBackupAsync(IServiceProvider services, AppDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var administration = services.GetRequiredService<IBackupAdministrationService>();
        var status = await administration.GetStatusAsync(cancellationToken);
        if (status.Key is null)
        {
            // The private key is thrown away at once: nothing the demo hands out can ever be read.
            using var key = RSA.Create(BackupEncryption.MinimumKeyBits);
            await administration.SetKeyAsync(key.ExportSubjectPublicKeyInfoPem(), cancellationToken);
        }

        if (status.Tokens.Count == 0)
        {
            await administration.CreateTokenAsync("NAS im Keller", cancellationToken);
        }

        status = await administration.GetStatusAsync(cancellationToken);
        for (var nightsAgo = 4; nightsAgo >= 0; nightsAgo--)
        {
            var completedAt = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-nightsAgo).AddHours(1).AddMinutes(30).AddSeconds(41 + nightsAgo);
            var name = completedAt.ToString("yyyy-MM-dd'T'HH-mm-ss'Z'", CultureInfo.InvariantCulture);
            if (completedAt > now || await context.Set<BackupRun>().AnyAsync(run => run.SetName == name, cancellationToken))
            {
                continue;
            }

            var files = 14 - nightsAgo;
            context.Add(BackupRun.Record(
                Guid.CreateVersion7(), status.Tokens[0].Id, completedAt, name, status.Key!.KeyId, 184_320 + (files * 1_217), files, files * 412_331L, "0.1.0"));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SeedUsersAsync(UserManager<AppUser> users, DateTimeOffset now)
    {
        var demo = await CreateAsync(users, DemoUser.Id, DemoUser.Email, DemoUser.DisplayName, isAdmin: true, now.AddDays(-40), DemoUser.Password);
        await ActivateSecondFactorAsync(users, demo, now.AddMinutes(-5));
        demo.SecondEmail = "demo.zweitadresse@example.invalid";
        await users.UpdateAsync(demo);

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

/// <summary>
/// The fictitious Mandanten of the demo mode, in the format of a seed file. Also the worked
/// example for writing the private file with the real master data.
/// </summary>
public static class DemoSeed
{
    private const string ResourceName = "HumerBuchhaltung.Infrastructure.Stammdaten.seed.demo.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static SeedFile Load()
    {
        using var stream = typeof(DemoSeed).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        return JsonSerializer.Deserialize<SeedFile>(stream, Options)
            ?? throw new InvalidOperationException("The demo seed file is empty.");
    }
}

public static class DemoDataExtensions
{
    /// <summary>
    /// Demo mode only: fills an empty demo database with fictitious data at startup. The Belegerkennung
    /// is replaced by a stand-in that knows the demo documents, and the mailboxes by an invented one,
    /// so that nothing ever goes outside.
    /// </summary>
    public static IServiceCollection AddDemoData(this IServiceCollection services)
    {
        services.RemoveAll<Application.Belege.IBelegErkennung>();
        services.AddSingleton<Application.Belege.IBelegErkennung, Belege.Erkennung.DemoBelegErkennung>();
        Assistent.AssistentSetup.AddDemoAssistent(services);
        services.AddSingleton<Application.Assistent.IDemoStrukturierteAntwort, Pruefung.PruefDurchsichtDemoAntwort>();
        services.AddSingleton<Application.Assistent.IDemoStrukturierteAntwort, Postfach.PostfachVorpruefungDemoAntwort>();
        Postfach.PostfachDemoSetup.AddDemoPostfach(services);
        return services.AddHostedService<DemoDataSeeder>();
    }
}
