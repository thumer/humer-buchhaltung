using System.Collections.Concurrent;
using System.Net.Http.Json;
using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Runs the real application against its own throwaway database. E-mails are captured
/// instead of sent. Call <see cref="InitializeAsync"/> before the first request.
/// </summary>
internal sealed class ApiFactory(params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    public const string ClientHeader = "X-HB-Client";
    public const string GoodPassword = "ein langes sicheres Passwort";

    /// <summary>The address the test clients appear to come from; passkeys are bound to it.</summary>
    public const string Origin = "http://localhost";

    private readonly string _connectionString = TestDatabase.NewConnectionString();

    /// <summary>The folder this application keeps its stored files (Belege) in; gone with the factory.</summary>
    public string DocumentFolder { get; } = Path.Combine(Path.GetTempPath(), $"hb-test-{Guid.NewGuid():N}");

    public RecordingEmailSender Emails { get; } = new();

    /// <summary>For tests that prepare data directly in the database of this application.</summary>
    public string ConnectionString => _connectionString;

    /// <summary>Extra service registrations for a single test class.</summary>
    public Action<IServiceCollection>? ConfigureTestServices { get; init; }

    /// <summary>The hosting environment; "Development" unless a test needs the behaviour of real operation.</summary>
    public string? Environment { get; init; }

    public async Task InitializeAsync()
    {
        await TestDatabase.MigrateAsync(_connectionString);

        // Start the application now, on one thread: tests of a class run in parallel and
        // would otherwise race to start it.
        _ = Server;
    }

    /// <summary>
    /// Like <see cref="InitializeAsync"/>, but on a real Kestrel server at a free port. For what the
    /// in-memory test server does not do, such as enforcing the limit on the size of a body.
    /// </summary>
    public async Task InitializeOnKestrelAsync()
    {
        await TestDatabase.MigrateAsync(_connectionString);
        UseKestrel(0);
        StartServer();
    }

    /// <summary>The application in demo mode: everyone is signed in as the fictitious demo user.</summary>
    public static ApiFactory Demo() => new(("App:Mode", "Demo"));

    public static string NewEmail() => $"person-{Guid.NewGuid():N}@example.invalid";

    /// <summary>A client that behaves like the web app: keeps cookies and sends the client header.</summary>
    public HttpClient CreateWebClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(ClientHeader, "web");
        client.DefaultRequestHeaders.Add("Origin", Origin);
        return client;
    }

    public async Task<AppUser> CreateUserAsync(string email, string? password, bool isAdmin = false)
    {
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            DisplayName = "Testperson",
            IsAdmin = isAdmin,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var result = password is null
            ? await users.CreateAsync(user)
            : await users.CreateAsync(user, password);
        Assert.IsTrue(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Description)));
        return user;
    }

    /// <summary>Creates a user whose second factor is already set up. Returns the key and the recovery codes.</summary>
    public async Task<(string Key, IReadOnlyList<string> RecoveryCodes)> CreateUserWithSecondFactorAsync(string email, bool isAdmin = false)
    {
        var created = await CreateUserAsync(email, GoodPassword, isAdmin);
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = (await users.FindByIdAsync(created.Id.ToString()))!;
        await users.ResetAuthenticatorKeyAsync(user);
        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, IdentitySetup.RecoveryCodeCount);
        return (key, [.. codes!]);
    }

    /// <summary>Creates a user with a second factor and returns a client that is signed in completely.</summary>
    public async Task<(HttpClient Client, AppUser User)> SignInNewUserAsync(bool isAdmin = false)
    {
        var email = NewEmail();
        var (key, _) = await CreateUserWithSecondFactorAsync(email, isAdmin);
        var client = CreateWebClient();
        using var login = await LoginAsync(client, email, GoodPassword);
        using var code = await SendCodeAsync(client, Totp.Compute(key));
        Assert.IsTrue(code.IsSuccessStatusCode, "The test user could not sign in.");
        return (client, (await FindUserAsync(email))!);
    }

    public async Task<AppUser?> FindUserAsync(string email)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email);
    }

    public static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password, bool rememberMe = false) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password, rememberMe });

    public static Task<HttpResponseMessage> SendCodeAsync(
        HttpClient client,
        string code,
        bool useRecoveryCode = false,
        bool rememberDevice = false) =>
        client.PostAsJsonAsync("/api/auth/login/code", new { code, useRecoveryCode, rememberMe = false, rememberDevice });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (Environment is not null)
        {
            builder.UseEnvironment(Environment);
        }

        builder.UseSetting("ConnectionStrings:Database", _connectionString);
        builder.UseSetting("App:AuthRequestsPerMinute", "100000");
        builder.UseSetting("Storage:LocalPath", DocumentFolder);

        // The timed run of the Postfachimport stays off unless a test asks for it: a minute after the start it would fetch
        // into the very data a test asserts on (in demo mode the invoice that waits for „Jetzt abholen“), in every host at once.
        builder.UseSetting("Postfach:AbholenAlleMinuten", "0");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            ConfigureTestServices?.Invoke(services);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await TestDatabase.DropAsync(_connectionString);
        if (Directory.Exists(DocumentFolder))
        {
            Directory.Delete(DocumentFolder, recursive: true);
        }
    }
}

internal sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages;

    /// <summary>Lets the next message fail, like an e-mail service that is down.</summary>
    public bool FailNext { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (FailNext)
        {
            FailNext = false;
            throw new InvalidOperationException("The e-mail service is not available (simulated).");
        }

        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage SingleTo(string address) => _messages.Single(message => message.To == address);
}

/// <summary>Keeps every log line the application writes, as it would appear in the log.</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(Lines);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{formatter(state, exception)} {exception}");
    }
}

/// <summary>Shapes of the JSON answers the tests read.</summary>
internal sealed record UserBody(Guid Id, string Email, string DisplayName, bool IsAdmin);

internal sealed record SessionBody(UserBody User, bool SecondFactorVerified, bool DemoMode);

internal sealed record LoginBody(string Next, SessionBody? Session);
