using System.Net;
using System.Text.RegularExpressions;
using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using HumerBuchhaltung.Application.Email;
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

    public AcsEmailSender(IOptions<EmailOptions> options)
    {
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
        await _client.SendAsync(
            WaitUntil.Started,
            _sender,
            message.To,
            message.Subject,
            ToHtml(message.Body),
            message.Body,
            cancellationToken);
    }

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
