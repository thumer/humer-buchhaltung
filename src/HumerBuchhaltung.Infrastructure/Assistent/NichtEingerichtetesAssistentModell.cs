using HumerBuchhaltung.Application.Assistent;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>The model when none is set up: off, and the Assistent says so in one sentence. Never sends anything.</summary>
internal sealed class NichtEingerichtetesAssistentModell : IAssistentModell
{
    public bool IsAvailable => false;

    public string Quelle => "nicht eingerichtet";

    public Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken) =>
        Task.FromResult(ModellAntwort.Failed(ModellProblem.NichtEingerichtet));

    public Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken) =>
        Task.FromResult(new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.NichtEingerichtet));

    public Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken) =>
        Task.FromResult(EinbettungsAntwort.Failed(ModellProblem.NichtEingerichtet));
}
