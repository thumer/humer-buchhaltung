using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;

/// <summary>Text recognition when none is set up: a scan is refused at the upload, as before. Never called.</summary>
internal sealed class NichtEingerichteteTexterkennung : ITexterkennung
{
    public bool IsAvailable => false;

    public Task<TexterkennungAntwort> ErkennenAsync(TexterkennungEingabe eingabe, CancellationToken cancellationToken) =>
        Task.FromResult(TexterkennungAntwort.Failed(TexterkennungProblem.NichtEingerichtet));
}
