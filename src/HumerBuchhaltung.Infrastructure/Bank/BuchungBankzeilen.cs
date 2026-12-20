using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>The bank lines of Buchungen, as the Buchung shows them (<see cref="BuchungView.Bankzeilen"/>).</summary>
internal static class BuchungBankzeilen
{
    /// <summary>
    /// The lines of each of <paramref name="buchungIds"/>, by Buchung, oldest first: one per assignment with its part, and a
    /// line whose Vorschlag the Buchung is with the whole amount of the line; none that counts as ungeklärt again
    /// (<see cref="BankDaten.Verwaist"/>). Whether the bank page offers „Zurücknehmen“
    /// follows its own rule (<see cref="BankDaten.Ruecknahme"/>). Read for the whole list at once, within the open Mandant.
    /// </summary>
    public static async Task<ILookup<Guid, BuchungBankzeile>> FuerBuchungenAsync(AppDbContext context, IReadOnlyCollection<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var daten = await BankDaten.FuerBuchungenAsync(context, buchungIds, cancellationToken);
        if (daten.Zeilen.Count == 0)
        {
            return Array.Empty<(Guid BuchungId, BuchungBankzeile Zeile)>().ToLookup(entry => entry.BuchungId, entry => entry.Zeile);
        }

        var kontoIds = daten.Zeilen.Select(zeile => zeile.BankkontoId).Distinct().ToList();
        var konten = await context.Set<Bankkonto>().AsNoTracking()
            .Where(konto => kontoIds.Contains(konto.Id))
            .ToDictionaryAsync(konto => konto.Id, konto => konto.Label, cancellationToken);
        var gefragt = buchungIds.ToHashSet();
        var eintraege = new List<(Guid BuchungId, BuchungBankzeile Zeile)>();
        foreach (var zeile in daten.Zeilen)
        {
            // A line that counts as ungeklärt again (its Buchung cancelled by a Storno without a line) belongs to none.
            if (daten.Verwaist(zeile))
            {
                continue;
            }

            var zuruecknehmbar = daten.Ruecknahme(zeile).Zuruecknehmbar;
            BuchungBankzeile Ansicht(decimal betrag) =>
                new(zeile.Id, zeile.BankkontoId, konten.GetValueOrDefault(zeile.BankkontoId, string.Empty), zeile.Buchungsdatum, betrag, zeile.Text, zuruecknehmbar);

            var zuordnungen = daten.ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? [];
            foreach (var zuordnung in zuordnungen.Where(zuordnung => gefragt.Contains(zuordnung.BuchungId)))
            {
                eintraege.Add((zuordnung.BuchungId, Ansicht(zuordnung.Betrag)));
            }

            if (zeile.Stand == BankbewegungStand.ImEingang
                && zeile.VorschlagBuchungId is { } vorschlagId
                && gefragt.Contains(vorschlagId)
                && zuordnungen.All(zuordnung => zuordnung.BuchungId != vorschlagId))
            {
                eintraege.Add((vorschlagId, Ansicht(zeile.Betrag)));
            }
        }

        return eintraege
            .OrderBy(entry => entry.Zeile.Buchungsdatum)
            .ThenBy(entry => entry.Zeile.Id)
            .ToLookup(entry => entry.BuchungId, entry => entry.Zeile);
    }
}
