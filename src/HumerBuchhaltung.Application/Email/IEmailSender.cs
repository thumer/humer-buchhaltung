namespace HumerBuchhaltung.Application.Email;

/// <summary>A plain-text e-mail to one recipient. Subject and body are German; users read them.</summary>
public sealed record EmailMessage(string To, string Subject, string Body);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
