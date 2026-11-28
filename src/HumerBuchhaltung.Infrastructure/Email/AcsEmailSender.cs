using System.Net;
using System.Text.RegularExpressions;
using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using HumerBuchhaltung.Application.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using EmailMessage = HumerBuchhaltung.Application.Email.EmailMessage;

namespace HumerBuchhaltung.Infrastructure.Email;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Endpoint of the Azure Communication Services resource, for example <c>https://name.europe.communication.azure.com</c>.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Sender address of the linked e-mail domain.</summary>
    public string? Sender { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(Sender);
}

/// <summary>
/// Sends e-mail through Azure Communication Services. Signs in with the application's
/// managed identity; there is no connection string or key.
/// </summary>
internal sealed partial class AcsEmailSender : IEmailSender
{
    private readonly EmailClient _client;
    private readonly string _sender;
    private readonly ILogger<AcsEmailSender> _logger;

    public AcsEmailSender(IOptions<EmailOptions> options, ILogger<AcsEmailSender> logger)
    {
        _logger = logger;
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new InvalidOperationException("Email:Endpoint and Email:Sender must be configured.");
        }

        _client = new EmailClient(new Uri(settings.Endpoint!), new DefaultAzureCredential());
        _sender = settings.Sender!;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        // "Started" returns once the service has accepted the message; delivery continues in the background.
        var operation = await _client.SendAsync(
            WaitUntil.Started,
            _sender,
            message.To,
            message.Subject,
            ToHtml(message.Body),
            message.Body,
            cancellationToken);

        // Neither recipient nor content: the operation ID is enough to find the delivery
        // result in the e-mail service's logs.
        LogAccepted(_logger, operation.Id);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "E-mail accepted by the e-mail service, operation {OperationId}.")]
    private static partial void LogAccepted(ILogger logger, string operationId);

    /// <summary>Minimal HTML version of a plain-text body: same text, links clickable.</summary>
    internal static string ToHtml(string plainText)
    {
        var encoded = WebUtility.HtmlEncode(plainText);
        var linked = Link().Replace(encoded, match => $"<a href=\"{match.Value}\">{match.Value}</a>");
        return $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;line-height:1.5;white-space:pre-wrap\">{linked}</div>";
    }

    [GeneratedRegex(@"https?://[^\s<]+")]
    private static partial Regex Link();
}
