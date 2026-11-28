using HumerBuchhaltung.Application.Email;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Email;

/// <summary>
/// Stand-in until the real e-mail service is connected. During local development the full
/// message is written to the log so that links can be followed. Outside development only the
/// fact is logged: message bodies contain sign-in links and must never reach production logs.
/// </summary>
internal sealed partial class LoggingEmailSender(IHostEnvironment environment, ILogger<LoggingEmailSender> logger)
    : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment())
        {
            LogMessage(logger, message.Subject, message.Body);
        }
        else
        {
            LogNotSent(logger);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "E-mail (development only, not sent): {Subject}\n{Body}")]
    private static partial void LogMessage(ILogger logger, string subject, string body);

    [LoggerMessage(Level = LogLevel.Warning, Message = "An e-mail was requested but no e-mail service is configured; nothing was sent.")]
    private static partial void LogNotSent(ILogger logger);
}
