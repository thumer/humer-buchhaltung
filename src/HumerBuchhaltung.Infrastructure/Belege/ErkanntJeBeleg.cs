using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>The gist of the stored recognitions of Belege (<see cref="BelegInfo.Erkannt"/>), read for a whole list at once.</summary>
internal static class ErkanntJeBeleg
{
    private const string PartnerFeld = "partnerId";

    /// <summary>
    /// What the kept recognition of each of <paramref name="belegIds"/> read, by Beleg; a Beleg never read is missing. One
    /// query, within the open Mandant; nothing is read anew.
    /// </summary>
    public static async Task<Dictionary<Guid, BelegErkannt>> LesenAsync(AppDbContext context, IReadOnlyCollection<Guid> belegIds, CancellationToken cancellationToken)
    {
        if (belegIds.Count == 0)
        {
            return [];
        }

        var ids = belegIds.Distinct().ToList();
        var gespeichert = await context.Set<BelegErkennung>().AsNoTracking()
            .Where(erkennung => ids.Contains(erkennung.BelegId))
            .Select(erkennung => new { erkennung.BelegId, erkennung.ErkanntAm, erkennung.Ergebnis })
            .ToListAsync(cancellationToken);
        var result = new Dictionary<Guid, BelegErkannt>();
        foreach (var gruppe in gespeichert.GroupBy(erkennung => erkennung.BelegId))
        {
            // A result of an older shape says nothing a list could show; the Beleg then counts as not read.
            if (Kurz(gruppe.MaxBy(erkennung => erkennung.ErkanntAm)!.Ergebnis) is { } erkannt)
            {
                result[gruppe.Key] = erkannt;
            }
        }

        return result;
    }

    private static BelegErkannt? Kurz(string ergebnis)
    {
        BelegErkennungVorbereitung? vorbereitung;
        try
        {
            vorbereitung = JsonSerializer.Deserialize<BelegErkennungVorbereitung>(ergebnis, BelegerkennungService.Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (vorbereitung?.Buchung is not { } buchung)
        {
            return null;
        }

        var partner = (vorbereitung.Felder ?? []).FirstOrDefault(feld => feld.Feld == PartnerFeld)?.Text
            ?? (vorbereitung.NichtGefunden ?? []).FirstOrDefault(feld => feld.Feld == PartnerFeld)?.Gelesen;
        var positionen = buchung.Positionen ?? [];
        decimal? brutto = positionen.Count > 0 && positionen.All(position => position.Brutto is not null)
            ? positionen.Sum(position => position.Brutto!.Value)
            : null;
        return new BelegErkannt(
            string.IsNullOrWhiteSpace(partner) ? null : partner.Trim(),
            string.IsNullOrWhiteSpace(buchung.Belegnummer) ? null : buchung.Belegnummer,
            buchung.Belegdatum,
            brutto,
            buchung.Art,
            buchung.GeschaeftspartnerId);
    }
}
