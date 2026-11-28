using System.Collections.Concurrent;
using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Runs the real application against its own throwaway database. E-mails are captured
/// instead of sent. Call <see cref="InitializeAsync"/> before the first request.
/// </summary>
internal sealed class ApiFactory(params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    public const string ClientHeader = "X-HB-Client";

    private readonly string _connectionString = TestDatabase.NewConnectionString();

    public RecordingEmailSender Emails { get; } = new();

    public Task InitializeAsync() => TestDatabase.MigrateAsync(_connectionString);

    /// <summary>A client that behaves like the web app: keeps cookies and sends the client header.</summary>
    public HttpClient CreateWebClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(ClientHeader, "web");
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

    public async Task<AppUser?> FindUserAsync(string email)
    {
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Database", _connectionString);
        builder.UseSetting("App:AuthRequestsPerMinute", "100000");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await TestDatabase.DropAsync(_connectionString);
    }
}

internal sealed class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages;

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage SingleTo(string address) => _messages.Single(message => message.To == address);
}
