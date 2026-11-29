using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>
/// The session as the web app needs it: who is signed in and whether the second factor was presented.
/// <see cref="DemoMode"/> is true only in demo mode. The web app then also shows the prototype
/// screens, whose fictitious data lives in the browser and must never appear beside real data.
/// </summary>
public sealed record SessionInfo(CurrentUser User, bool SecondFactorVerified, bool DemoMode)
{
    public static SessionInfo For(CurrentUser user, bool secondFactorVerified, AppOptions options) =>
        new(user, secondFactorVerified, options.Mode == OperatingMode.Demo);
}

/// <summary>
/// The current session. Works with the session alone and therefore also in demo mode.
/// Any session, even one without the second factor yet: the web app must learn that it has to
/// ask for the code, and signing out must always be possible.
/// </summary>
[Route("api/auth")]
[Authorize(Policy = AuthPolicies.AnySession)]
public sealed class SessionController(IOptions<AppOptions> options) : ApiController
{
    [HttpGet("me", Name = "GetSession")]
    [EndpointSummary("Returns the signed-in user and whether the second factor was presented.")]
    public Ok<SessionInfo> Get() => TypedResults.Ok(User.ToSessionInfo(options.Value));

    [HttpPost("logout", Name = "Logout")]
    [EndpointSummary("Ends the session.")]
    public async Task<NoContent> LogoutAsync()
    {
        await HttpContext.SignOutAsync();
        return TypedResults.NoContent();
    }
}
