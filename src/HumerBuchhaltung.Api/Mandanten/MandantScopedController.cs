using HumerBuchhaltung.Application.Mandanten;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api.Mandanten;

/// <summary>
/// Base of every controller that serves data of a Mandant. Its routes start with
/// <see cref="MandantRoute"/>; <see cref="MandantAccessFilter"/> checks on each request that the
/// signed-in user may work in the Mandant named there, and only then opens it. Route and check
/// belong together, so a controller with data of a Mandant derives from here and nowhere else.
/// </summary>
[TypeFilter<MandantAccessFilter>]
public abstract class MandantScopedController : ApiController
{
    internal const string MandantIdParameter = "mandantId";

    /// <summary>The start of every route of a Mandant; a controller adds its own part after it.</summary>
    protected const string MandantRoute = "api/mandanten/{" + MandantIdParameter + ":guid}";

    /// <summary>The Mandant this request works in, opened by the access check.</summary>
    protected MandantSummary OpenMandant => MandantAccessFilter.OpenMandant(HttpContext);
}
