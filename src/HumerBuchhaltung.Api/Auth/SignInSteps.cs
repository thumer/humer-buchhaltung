using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace HumerBuchhaltung.Api.Auth;

internal static class SignInSteps
{
    /// <summary>
    /// Removes every controller marked <see cref="SignInStepAttribute"/> from the application: its
    /// routes do not exist, so they answer like any unknown path under /api. For demo mode, which
    /// signs everyone in automatically.
    /// </summary>
    public static IServiceCollection RemoveSignInSteps(this IServiceCollection services) =>
        services.Configure<MvcOptions>(mvc => mvc.Conventions.Add(new WithoutSignInSteps()));

    private sealed class WithoutSignInSteps : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            foreach (var controller in application.Controllers.Where(controller => controller.Attributes.OfType<SignInStepAttribute>().Any()).ToList())
            {
                application.Controllers.Remove(controller);
            }
        }
    }
}
