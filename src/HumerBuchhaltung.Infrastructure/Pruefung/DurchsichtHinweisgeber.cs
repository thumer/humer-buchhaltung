using HumerBuchhaltung.Application.Pruefung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>
/// The conjectures of the last review by the language model of the scope, as Prüfhinweise beside those of the fixed rules. Only
/// reads what is stored: a Prüflauf, the UVA and the start page never ask the model.
/// </summary>
internal sealed class DurchsichtHinweisgeber(AppDbContext context) : IPruefhinweisgeber
{
    public async Task<IReadOnlyList<Pruefhinweis>> HinweiseAsync(PruefGrundlagen grundlagen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        var kennung = grundlagen.Umfang.Kennung;
        var ergebnis = await context.Set<PruefDurchsicht>().AsNoTracking()
            .Where(durchsicht => durchsicht.Umfang == kennung)
            .Select(durchsicht => durchsicht.Ergebnis)
            .SingleOrDefaultAsync(cancellationToken);
        return ergebnis is null ? [] : PruefDurchsichtRegeln.Hinweise(grundlagen, PruefDurchsichtFormat.Laden(ergebnis));
    }
}
