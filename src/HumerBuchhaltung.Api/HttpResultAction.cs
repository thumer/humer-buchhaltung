using Microsoft.AspNetCore.Mvc;

namespace HumerBuchhaltung.Api;

/// <summary>
/// Lets MVC places that demand an <see cref="IActionResult"/> (filters, the answer to an invalid
/// request) answer with an <see cref="IResult"/>, written exactly as a minimal-API endpoint writes it.
/// </summary>
internal sealed class HttpResultAction(IResult result) : IActionResult
{
    public Task ExecuteResultAsync(ActionContext context) => result.ExecuteAsync(context.HttpContext);
}
