using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HumerBuchhaltung.Api.Operations;

/// <summary>How controllers read requests and write answers, and what they never write to the log.</summary>
internal static class ControllerSetup
{
    /// <summary>The serializer's own limit; MVC would lower it to 32 for request bodies.</summary>
    private const int JsonMaxDepth = 64;

    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        // Request bodies are read with MVC's options, answers are written by TypedResults with the
        // HTTP options. Both follow the same conventions, so that what goes out can come back in.
        services.ConfigureHttpJsonOptions(options => ApplyJsonConventions(options.SerializerOptions));
        services
            .AddControllers(mvc =>
            {
                // Without this, MVC would treat every non-nullable reference property (most strings
                // of the request records) as required. Whether a field may be empty is decided by
                // the domain and the services.
                mvc.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;

                // No validation of bound values: input is checked where the rules live, in the
                // domain and the services, which answer with German messages per field. MVC would
                // otherwise walk every bound body (a seed file of several megabytes) for nothing,
                // and a validation attribute added by mistake would refuse requests with a 400
                // that names no field.
                mvc.ModelMetadataDetailsProviders.Add(new SuppressChildValidationMetadataProvider(typeof(object)));

                mvc.ModelBinderProviders.Insert(0, new StrictSimpleValueBinderProvider());
            })
            .AddJsonOptions(options => ApplyJsonConventions(options.JsonSerializerOptions))
            .ConfigureApiBehaviorOptions(behavior => behavior.InvalidModelStateResponseFactory = ErrorResponses.InvalidRequest);

        services.PreventActionArgumentLogging();

        // A body above the limit is the caller's fault and answered with 413. MVC lets that
        // exception reach the exception handler, which would log and report it as an unexpected
        // error; every other exception still is logged and reported.
        services.Configure<ExceptionHandlerOptions>(handler =>
            handler.SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException);

        return services;
    }

    /// <summary>The JSON conventions of every request and answer: enums as names, the serializer's nesting limit.</summary>
    private static void ApplyJsonConventions(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter());
        options.MaxDepth = JsonMaxDepth;
    }
}
