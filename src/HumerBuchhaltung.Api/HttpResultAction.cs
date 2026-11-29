using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api;

/// <summary>
/// Lets MVC places that demand an <see cref="IActionResult"/> (filters, the answer to an invalid
/// request) answer with an <see cref="IResult"/>, so that every answer of the API is written by the
/// same result types as the answers of the actions.
/// </summary>
internal sealed class HttpResultAction(IResult result) : IActionResult
{
    public Task ExecuteResultAsync(ActionContext context) => result.ExecuteAsync(context.HttpContext);
}
