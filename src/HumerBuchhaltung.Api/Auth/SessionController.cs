using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>The session as the web app needs it: who is signed in and whether the second factor was presented.</summary>
public sealed record SessionInfo(CurrentUser User, bool SecondFactorVerified);

/// <summary>
/// The current session. Works with the session alone and therefore also in demo mode.
/// Any session, even one without the second factor yet: the web app must learn that it has to
/// ask for the code, and signing out must always be possible.
/// </summary>
[Route("api/auth")]
[Authorize(Policy = AuthPolicies.AnySession)]
public sealed class SessionController : ApiController
{
    [HttpGet("me", Name = "GetSession")]
    [EndpointSummary("Returns the signed-in user and whether the second factor was presented.")]
    public Ok<SessionInfo> Get() => TypedResults.Ok(User.ToSessionInfo());

    [HttpPost("logout", Name = "Logout")]
    [EndpointSummary("Ends the session.")]
    public async Task<NoContent> LogoutAsync()
    {
        await HttpContext.SignOutAsync();
        return TypedResults.NoContent();
    }
}
