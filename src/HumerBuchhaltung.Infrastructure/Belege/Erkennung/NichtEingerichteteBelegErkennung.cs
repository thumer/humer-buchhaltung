using HumerBuchhaltung.Application.Belege;

namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>Recognition when none is set up: off, and the Belegprüfung says so. Never called.</summary>
internal sealed class NichtEingerichteteBelegErkennung : IBelegErkennung
{
    public bool IsAvailable => false;

    public int MaxSeiten => 0;

    public Task<BelegErkennungAntwort> ErkennenAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken) =>
        Task.FromResult(BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtEingerichtet));
}
