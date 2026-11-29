using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HumerBuchhaltung.Api.Operations;

/// <summary>
/// Makes controllers read and answer requests the way minimal-API endpoints do, so that moving an
/// endpoint from one form to the other changes nothing a caller can see.
/// </summary>
internal static class ControllerSetup
{
    /// <summary>The serializer's own limit, which minimal APIs keep and MVC lowers to 32.</summary>
    private const int JsonMaxDepth = 64;

    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options => ApplyJsonConventions(options.SerializerOptions));
        services
            .AddControllers(mvc =>
            {
                // Without this, MVC would treat every non-nullable reference property (most strings
                // of the request records) as required. Whether a field may be empty is decided by
                // the domain and the services, as for minimal APIs.
                mvc.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;

                // No validation of bound values: input is checked where the rules live, in the
                // domain and the services, which answer with German messages per field; minimal
                // APIs do not validate either. MVC would otherwise walk every bound body (a seed
                // file of several megabytes) for nothing, and a validation attribute added by
                // mistake would refuse requests with a 400 that names no field.
                mvc.ModelMetadataDetailsProviders.Add(new SuppressChildValidationMetadataProvider(typeof(object)));

                mvc.ModelBinderProviders.Insert(0, new StrictSimpleValueBinderProvider());
            })
            .AddJsonOptions(options => ApplyJsonConventions(options.JsonSerializerOptions))
            .ConfigureApiBehaviorOptions(behavior => behavior.InvalidModelStateResponseFactory = ErrorResponses.InvalidRequest);

        // At Trace, MVC writes the arguments of every action to the log: names, addresses and,
        // once sign-in runs in controllers, passwords. Set in code, after the configuration, so that
        // the general settings (Logging:LogLevel) cannot switch it on; minimal APIs write no arguments.
        services.Configure<LoggerFilterOptions>(filters =>
            filters.AddFilter("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker", LogLevel.Debug));

        // A body above the limit is the caller's fault and answered with 413, as by a minimal-API
        // endpoint. MVC lets that exception reach the exception handler, which would log it as an
        // unexpected error; every other exception still is logged and reported.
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
