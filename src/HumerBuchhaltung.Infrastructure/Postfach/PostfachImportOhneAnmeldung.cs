using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Stands in for the sign-in at the providers as long as none is registered (<see cref="PostfachAnbindungSetup"/> registers
/// the real one first, then this is not used): every provider is not set up, nothing is reached.
/// </summary>
internal sealed class PostfachImportOhneAnmeldung : IPostfachAnmeldung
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
        Task.FromResult<PostfachProblem?>(null);
}
