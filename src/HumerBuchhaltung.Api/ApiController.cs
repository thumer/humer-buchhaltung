using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api;

/// <summary>
/// Base of every controller. Actions return <see cref="TypedResults"/>, so that an answer is
/// written by the same code whether it comes from a controller or from a minimal-API endpoint.
/// </summary>
[ApiController]
public abstract class ApiController : ControllerBase
{
    /// <summary>A refused input with one German sentence for the field that has to change.</summary>
    protected static ValidationProblem InvalidInput(string field, string message) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [message] },
            title: "Die Eingabe wurde nicht übernommen.");
}
