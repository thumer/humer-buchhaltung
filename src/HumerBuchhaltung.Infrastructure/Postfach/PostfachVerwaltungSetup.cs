using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>The administrator's part of the Postfachimport: connecting mailboxes and assigning folders.</summary>
internal static class PostfachVerwaltungSetup
{
    public static IServiceCollection AddPostfachVerwaltung(this IServiceCollection services)
    {
        // Only when nothing registered the sign-in and the secret store (PostfachAnbindungSetup runs first): then the
        // administration says that nothing is set up, instead of the application failing to start.
        services.TryAddSingleton<IGeheimnisspeicher, KeinGeheimnisspeicher>();
        services.TryAddSingleton<IPostfachAnmeldung, KeineAnmeldung>();
        return services.AddScoped<IPostfachVerwaltungService, PostfachVerwaltungService>();
    }

    private sealed class KeinGeheimnisspeicher : IGeheimnisspeicher
    {
        public bool IsAvailable => false;

        public Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken) => throw new GeheimnisspeicherException("not_configured");

        public Task SetzenAsync(string name, string wert, CancellationToken cancellationToken) => throw new GeheimnisspeicherException("not_configured");

        public Task EntfernenAsync(string name, CancellationToken cancellationToken) => throw new GeheimnisspeicherException("not_configured");
    }

    private sealed class KeineAnmeldung : IPostfachAnmeldung
    {
        public IReadOnlyList<PostfachAnbieter> Eingerichtet => [];

        public Task<PostfachAntwort<PostfachAnmeldungBeginn>> BeginnenAsync(PostfachAnbieter anbieter, Guid administratorId, CancellationToken cancellationToken) =>
            Task.FromResult(PostfachAntwort<PostfachAnmeldungBeginn>.Failed(PostfachProblem.NichtEingerichtet));

        public Task<PostfachAntwort<PostfachAnmeldungAbschluss>> AbschliessenAsync(string state, string code, Guid administratorId, CancellationToken cancellationToken) =>
            Task.FromResult(PostfachAntwort<PostfachAnmeldungAbschluss>.Failed(PostfachProblem.NichtEingerichtet));

        public Task<PostfachProblem?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken) =>
            Task.FromResult<PostfachProblem?>(PostfachProblem.NichtEingerichtet);

        public Task<PostfachAntwort<PostfachZugriff>> ZugriffAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
            Task.FromResult(PostfachAntwort<PostfachZugriff>.Failed(PostfachProblem.NichtEingerichtet));

        public Task<PostfachProblem?> VergessenAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
            Task.FromResult<PostfachProblem?>(PostfachProblem.NichtEingerichtet);
    }
}
