using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>What the Eingang shows beside a Vorschlag of the Belegerkennung, like the notes of a takeover row.</summary>
internal static class BelegerkennungHinweise
{
    /// <summary>The hints of the recognitions behind <paramref name="vorschlagIds"/>, for the Eingang: hints first, then what was not found.</summary>
    public static async Task<Dictionary<Guid, IReadOnlyList<string>>> HinweiseFuerVorschlaegeAsync(AppDbContext context, IReadOnlyCollection<Guid> vorschlagIds, CancellationToken cancellationToken)
    {
        var ids = vorschlagIds.Distinct().Select(id => (Guid?)id).ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await context.Set<BelegErkennung>().AsNoTracking()
            .Where(entry => ids.Contains(entry.VorschlagId))
            .Select(entry => new { entry.VorschlagId, entry.Ergebnis })
            .ToListAsync(cancellationToken);
        var result = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var row in rows)
        {
            var vorbereitung = JsonSerializer.Deserialize<BelegErkennungVorbereitung>(row.Ergebnis, BelegerkennungService.Json);
            if (vorbereitung is null)
            {
                continue;
            }

            var nichtGefunden = vorbereitung.NichtGefunden.Select(feld => feld.Label).Distinct().ToList();
            result[row.VorschlagId!.Value] =
            [
                .. vorbereitung.Hinweise,
                .. nichtGefunden.Count == 0 ? [] : new[] { $"Von der Belegerkennung nicht gefunden: {string.Join(", ", nichtGefunden)}." },
            ];
        }

        return result;
    }
}
