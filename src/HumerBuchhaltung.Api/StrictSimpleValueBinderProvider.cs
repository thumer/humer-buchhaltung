using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;

namespace HumerBuchhaltung.Api;

/// <summary>
/// Reads single values from the route and the query string as strictly as a minimal-API
/// endpoint does. MVC on its own reads <c>?trialRun=</c> as "not given" and takes the first of
/// <c>?take=1&amp;take=2</c>; for a flag like <c>trialRun</c> that would turn a refused request
/// into a stored import. Here an empty, blank or repeated value is refused (400), and a value
/// that is not there at all still leaves the parameter at its default.
/// </summary>
/// <remarks>
/// Covers every value that is parsed from text (numbers, flags, IDs, dates, enums). Text itself
/// is left to MVC: a minimal-API endpoint accepts an empty string for it, too.
/// </remarks>
internal sealed class StrictSimpleValueBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var source = context.BindingInfo.BindingSource;
        var fromRouteOrQuery = source == BindingSource.Query || source == BindingSource.Path;
        if (!fromRouteOrQuery || context.Metadata.IsComplexType || context.Metadata.UnderlyingOrModelType == typeof(string))
        {
            return null;
        }

        var loggerFactory = context.Services.GetRequiredService<ILoggerFactory>();
        return new StrictBinder(new SimpleTypeModelBinder(context.Metadata.ModelType, loggerFactory));
    }

    private sealed class StrictBinder(IModelBinder inner) : IModelBinder
    {
        public Task BindModelAsync(ModelBindingContext bindingContext)
        {
            var values = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
            if (values.Length > 1 || (values.Length == 1 && string.IsNullOrWhiteSpace(values.FirstValue)))
            {
                bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, "Expected exactly one value that is not blank.");
                bindingContext.Result = ModelBindingResult.Failed();
                return Task.CompletedTask;
            }

            return inner.BindModelAsync(bindingContext);
        }
    }
}
