namespace HumerBuchhaltung.Api.Operations;

/// <summary>
/// At Trace, MVC writes the arguments of every controller action to the log: addresses, names,
/// passwords, codes, tokens, IBANs. A filter rule cannot stop that for good, because a rule for one
/// provider, for exactly that category or loaded later from a changed configuration outranks it.
/// So the logger of that one category is wrapped where it is created: it never reports Trace as
/// enabled and never writes it, whatever the configuration says now or after a reload. Everything
/// from Debug up passes unchanged; no other category is touched.
/// </summary>
internal static class ActionArgumentLogging
{
    private const string Category = "Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker";

    /// <summary>Wraps the registered logger factory. Call after logging is registered.</summary>
    public static IServiceCollection PreventActionArgumentLogging(this IServiceCollection services)
    {
        var original = services.LastOrDefault(service => service.ServiceType == typeof(ILoggerFactory))
            ?? throw new InvalidOperationException("Logging must be registered before its factory can be wrapped.");
        services.Remove(original);
        services.AddSingleton<ILoggerFactory>(provider => new GuardedLoggerFactory(Create(provider, original), ownsInner: original.ImplementationInstance is null));
        return services;
    }

    private static ILoggerFactory Create(IServiceProvider provider, ServiceDescriptor original) =>
        original.ImplementationInstance as ILoggerFactory
        ?? original.ImplementationFactory?.Invoke(provider) as ILoggerFactory
        ?? (ILoggerFactory)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!);

    private sealed class GuardedLoggerFactory(ILoggerFactory inner, bool ownsInner) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName)
        {
            var logger = inner.CreateLogger(categoryName);
            return categoryName == Category ? new WithoutTrace(logger) : logger;
        }

        public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

        public void Dispose()
        {
            if (ownsInner)
            {
                inner.Dispose();
            }
        }
    }

    private sealed class WithoutTrace(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel > LogLevel.Trace && inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
