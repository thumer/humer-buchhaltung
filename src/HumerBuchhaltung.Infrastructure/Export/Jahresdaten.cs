using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Export;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>What heads every exported file: whose books, which year, when, by whom, from which version.</summary>
/// <param name="Mandant">The name towards the tax office (official name from the Stammdaten, else the Mandant's name), printed on every page.</param>
/// <param name="ExportiertAm">The moment of the export on the clock in Austria.</param>
/// <param name="Dateiname">The Mandant as the application names it, for names of files and folders.</param>
internal sealed record ExportKopf(string Mandant, string? Steuernummer, int Jahr, DateTimeOffset ExportiertAm, string ExportiertVon, string Version, string Dateiname);

/// <summary>
/// A stored position of a Buchung beside an item of the UVA: its net amount, its Umsatzsteuer as on
/// the Beleg and the rate of its Steuerschlüssel, all as stored or as the rule set names them.
/// </summary>
internal sealed record PositionAngaben(decimal Netto, decimal Umsatzsteuer, decimal? SatzProzent, decimal? PrivatanteilProzent, bool Erwerb = false);

/// <summary>A line of the Anlagenverzeichnis with what the register shows beside it: the plan and the supplier with address.</summary>
internal sealed record AnlageExport(AnlagenverzeichnisEintrag Eintrag, WirtschaftsgutDetail? Detail, string? Lieferant);

/// <summary>Everything an export of a year is made from, read from the services that own the figures.</summary>
internal sealed record Jahresdaten(
    ExportKopf Kopf,
    bool MitBegruendungen,
    EinnahmenAusgabenView Rechnung,
    IReadOnlyDictionary<Guid, string> Begruendungen,
    IReadOnlyList<UvaAuswertungView> Uva,
    IReadOnlyDictionary<(Guid BuchungId, int Nr), PositionAngaben> Positionen,
    AnlagenverzeichnisJahr Verzeichnis,
    IReadOnlyList<AnlageExport> Anlagen)
{
    /// <summary>The justification of the Buchung or Wirtschaftsgut behind an item; empty without one.</summary>
    public string Begruendung(EinnahmenAusgabenPostenView posten) =>
        (posten.BuchungId ?? posten.WirtschaftsgutId) is { } id && Begruendungen.TryGetValue(id, out var text) ? text : string.Empty;
}

/// <summary>
/// Reads what an export needs from the services that own the figures (Einnahmen-Ausgaben-Rechnung,
/// UVA, Anlagenverzeichnis, Buchungen) and the names beside them from the Stammdaten. Calculates
/// nothing; every query is limited to the open Mandant by the context itself.
/// </summary>
internal sealed class JahresdatenLeser(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    IEinnahmenAusgabenService einnahmenAusgaben,
    IUvaService uva,
    IAnlagenverzeichnisService anlagenverzeichnis,
    IBuchungService buchungen)
{
    public async Task<ExportKopf> KopfAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        var mandantId = scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        var name = await context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == mandantId).Select(mandant => mandant.Name).SingleAsync(cancellationToken);
        var stammdaten = await context.Set<MandantStammdaten>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return new ExportKopf(
            string.IsNullOrWhiteSpace(stammdaten?.OfficialName) ? name : stammdaten.OfficialName,
            stammdaten?.Steuernummer,
            anfrage.Jahr,
            BuchungenQuery.InAustria(time.GetUtcNow()),
            actors.Current.Name,
            Kurz(anfrage.Anwendungsversion),
            name);
    }

    /// <summary>„0.1.0+d8a318c“: the version with the commit shortened, as people quote it.</summary>
    internal static string Kurz(string version)
    {
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 && version.Length > plus + 8 ? version[..(plus + 8)] : version;
    }

    /// <summary>Everything of the year; null when the year has no rule set.</summary>
    public async Task<Jahresdaten?> LoadAsync(ExportAnfrage anfrage, CancellationToken cancellationToken)
    {
        var jahr = anfrage.Jahr;
        if (await RechnungAsync(anfrage, cancellationToken) is not { } teil)
        {
            return null;
        }

        var register = await anlagenverzeichnis.GetVerzeichnisAsync(jahr, cancellationToken);
        if (register.Value is not { } verzeichnis)
        {
            return null;
        }

        var kopf = await KopfAsync(anfrage, cancellationToken);
        var anlagen = await AnlagenAsync(verzeichnis, jahr, cancellationToken);
        var perioden = await UvaAsync(jahr, cancellationToken);
        return new Jahresdaten(kopf, anfrage.Begruendungen, teil.Rechnung, teil.Begruendungen, perioden, Positionen(teil.Buchungen, jahr), verzeichnis, anlagen);
    }

    /// <summary>
    /// The statement of the year with, when asked, the justification of every Buchung behind it and of
    /// every Wirtschaftsgut depreciated in it; null when the year has no rule set.
    /// </summary>
    public async Task<(EinnahmenAusgabenView Rechnung, IReadOnlyDictionary<Guid, string> Begruendungen, IReadOnlyList<BuchungView> Buchungen)?> RechnungAsync(
        ExportAnfrage anfrage,
        CancellationToken cancellationToken)
    {
        if (await einnahmenAusgaben.GetAsync(anfrage.Jahr, cancellationToken) is not { } rechnung)
        {
            return null;
        }

        var liste = (await buchungen.ListAsync(anfrage.Jahr, cancellationToken))?.Buchungen ?? [];
        var begruendungen = new Dictionary<Guid, string>();
        if (anfrage.Begruendungen)
        {
            await BuchungsbegruendungenAsync(rechnung, liste.ToDictionary(buchung => buchung.Id), begruendungen, cancellationToken);
            foreach (var gutId in rechnung.Zeilen.SelectMany(zeile => zeile.Posten).Select(posten => posten.WirtschaftsgutId).OfType<Guid>().Distinct())
            {
                if ((await anlagenverzeichnis.GetAsync(gutId, anfrage.Jahr, cancellationToken)).Value?.Stand.Data.Note is { Length: > 0 } note)
                {
                    begruendungen[gutId] = note;
                }
            }
        }

        return (rechnung, begruendungen, liste);
    }

    /// <summary>The UVA of every period of the year that has begun, in order.</summary>
    public async Task<IReadOnlyList<UvaAuswertungView>> UvaAsync(int jahr, CancellationToken cancellationToken)
    {
        var liste = await uva.ListAsync(jahr, cancellationToken);
        var perioden = new List<UvaAuswertungView>();
        foreach (var zeitraum in liste?.Zeitraeume ?? [])
        {
            if (zeitraum.Lage != UvaLage.Kommend && await uva.GetAsync(zeitraum.Kennung, cancellationToken) is { } auswertung)
            {
                perioden.Add(auswertung);
            }
        }

        return perioden;
    }

    /// <summary>The stored positions of the Buchungen of a year, to show beside the items of its UVA.</summary>
    public async Task<IReadOnlyDictionary<(Guid BuchungId, int Nr), PositionAngaben>> PositionenAsync(int jahr, CancellationToken cancellationToken) =>
        Positionen((await buchungen.ListAsync(jahr, cancellationToken))?.Buchungen ?? [], jahr);

    public async Task<IReadOnlyList<AnlageExport>> AnlagenAsync(AnlagenverzeichnisJahr verzeichnis, int jahr, CancellationToken cancellationToken)
    {
        var anlagen = new List<(AnlagenverzeichnisEintrag Eintrag, WirtschaftsgutDetail? Detail)>();
        foreach (var eintrag in verzeichnis.Zeilen)
        {
            var detail = await anlagenverzeichnis.GetAsync(eintrag.Id, jahr, cancellationToken);
            anlagen.Add((eintrag, detail.Value));
        }

        var lieferantIds = anlagen.Select(anlage => anlage.Detail?.Lieferant?.Id).OfType<Guid>().Distinct().ToList();
        var lieferanten = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Where(partner => lieferantIds.Contains(partner.Id))
            .ToDictionaryAsync(partner => partner.Id, cancellationToken);
        return
        [
            .. anlagen.Select(anlage => new AnlageExport(
                anlage.Eintrag,
                anlage.Detail,
                anlage.Detail?.Lieferant is { } verweis && lieferanten.TryGetValue(verweis.Id, out var partner) ? MitAnschrift(partner) : anlage.Eintrag.Lieferant)),
        ];
    }

    /// <summary>„Name, Straße, PLZ Ort“ as the chamber's form of the register asks for it.</summary>
    private static string MitAnschrift(Geschaeftspartner partner)
    {
        var ort = string.Join(' ', new[] { partner.PostalCode, partner.City }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return string.Join(", ", new[] { partner.DisplayLabel, partner.Street, ort }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    /// <summary>The justification of every Buchung behind an item of the statement, also those whose Stichtag lies in another year (15-day rule).</summary>
    private async Task BuchungsbegruendungenAsync(
        EinnahmenAusgabenView rechnung,
        Dictionary<Guid, BuchungView> bekannt,
        Dictionary<Guid, string> begruendungen,
        CancellationToken cancellationToken)
    {
        var ids = rechnung.Zeilen.SelectMany(zeile => zeile.Posten).Select(posten => posten.BuchungId).OfType<Guid>().Distinct();
        foreach (var id in ids)
        {
            var buchung = bekannt.GetValueOrDefault(id) ?? await buchungen.GetAsync(id, cancellationToken);
            if (buchung?.Begruendung is { Length: > 0 } text)
            {
                begruendungen[id] = text;
            }
        }
    }

    /// <summary>Per position its amounts and the rate that applies: for an innergemeinschaftlicher Erwerb the rate of the Erwerbsteuer.</summary>
    private static Dictionary<(Guid BuchungId, int Nr), PositionAngaben> Positionen(IEnumerable<BuchungView> liste, int jahr)
    {
        var schluessel = RegelwerkAuskunft.Alle.FirstOrDefault(regelwerk => regelwerk.Jahr == jahr)?.Steuerschluessel.ToDictionary(key => key.Code, StringComparer.Ordinal) ?? [];
        var positionen = new Dictionary<(Guid BuchungId, int Nr), PositionAngaben>();
        foreach (var buchung in liste)
        {
            foreach (var position in buchung.Positionen)
            {
                positionen[(buchung.Id, position.Nr)] = new PositionAngaben(
                    position.Netto,
                    position.Umsatzsteuer,
                    schluessel.TryGetValue(position.Steuerschluessel, out var key) ? (key.ErwerbsteuerProzent > 0m ? key.ErwerbsteuerProzent : key.SatzProzent) : null,
                    position.PrivatanteilProzent,
                    key?.ErwerbsteuerProzent > 0m);
            }
        }

        return positionen;
    }
}
