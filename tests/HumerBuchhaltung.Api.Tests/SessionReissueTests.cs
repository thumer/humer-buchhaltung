using System.Security.Claims;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Changing the password and enabling the second factor issue the session of the current request
/// anew. The endpoints only call them for the signed-in user; these tests call the services
/// directly for someone else and expect a refusal instead of a session for the wrong person.
/// </summary>
[TestClass]
public sealed class SessionReissueTests
{
    private const string GuardMessage = "Only the session of the signed-in user can be issued anew.";

    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task ChangePassword_ForSomeoneOtherThanTheSignedInUser_IsRefused()
    {
        var user = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        await using var scope = s_factory.Services.CreateAsyncScope();
        SignInAsSomeoneElse(scope.ServiceProvider);
        var account = scope.ServiceProvider.GetRequiredService<IOwnAccountService>();

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            account.ChangePasswordAsync(user.Id, ApiFactory.GoodPassword, "ein ganz anderes langes Passwort", CancellationToken.None));

        Assert.AreEqual(GuardMessage, exception.Message);
    }

    [TestMethod]
    public async Task EnableSecondFactor_ForSomeoneOtherThanTheSignedInUser_IsRefused()
    {
        var user = await s_factory.CreateUserAsync(ApiFactory.NewEmail(), ApiFactory.GoodPassword);
        await using var scope = s_factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var stored = (await users.FindByIdAsync(user.Id.ToString()))!;
        await users.ResetAuthenticatorKeyAsync(stored);
        var key = (await users.GetAuthenticatorKeyAsync(stored))!;
        SignInAsSomeoneElse(scope.ServiceProvider);
        var secondFactor = scope.ServiceProvider.GetRequiredService<ISecondFactorService>();

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            secondFactor.EnableAsync(user.Id, Totp.Compute(key)));

        Assert.AreEqual(GuardMessage, exception.Message);
    }

    /// <summary>Gives the scope a request that is signed in, completely, as another user.</summary>
    private static void SignInAsSomeoneElse(IServiceProvider services)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.CreateVersion7().ToString()),
                new Claim(IdentitySetup.AuthenticationMethodClaim, IdentitySetup.MultiFactor),
            ],
            IdentityConstants.ApplicationScheme);
        services.GetRequiredService<SignInManager<AppUser>>().Context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity),
            RequestServices = services,
        };
    }
}
