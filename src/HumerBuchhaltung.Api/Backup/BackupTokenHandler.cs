using System.Security.Claims;
using System.Text.Encodings.Web;
using HumerBuchhaltung.Application.Backup;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Backup;

/// <summary>
/// Recognises the device that fetches backups by its token in the "Authorization: Bearer" header.
/// Such a request is not a person: it gets the backup endpoints and nothing else.
/// </summary>
internal sealed class BackupTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IBackupAdministrationService administration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The authentication scheme this handler is registered under.</summary>
    public const string SchemeName = "BackupToken";

    /// <summary>The claim that marks the device; its value is the ID of the token.</summary>
    public const string TokenClaim = "hb:backup";

    private const string Bearer = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var tokenId = await administration.AuthenticateAsync(header[Bearer.Length..].Trim(), Context.RequestAborted);
        if (tokenId is null)
        {
            return AuthenticateResult.Fail("Unknown or revoked backup token.");
        }

        var identity = new ClaimsIdentity([new Claim(TokenClaim, tokenId.Value.ToString())], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
