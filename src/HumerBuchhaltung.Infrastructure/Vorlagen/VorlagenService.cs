using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Vorlagen;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Vorlagen;

/// <remarks>
/// Reads the Buchungen directly, limited to the open Mandant by the context like every query; it
/// changes none. The rule which of them cover which period is <see cref="VorlagenAbgleich"/>.
/// </remarks>
internal sealed class VorlagenService(AppDbContext context, MandantScope scope, TimeProvider time) : IVorlagenService
{
    public async Task<IReadOnlyList<FehlendeVorlageBuchung>> ListFehlendeAsync(int jahr, CancellationToken cancellationToken)
    {
        EnsureMandant();
        var vorlagen = await AktiveVorlagenAsync(cancellationToken);
        if (vorlagen.Count == 0)
        {
            return [];
        }

        var vorhanden = await VorhandenAsync(new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31), cancellationToken);
        return
        [
            .. VorlagenAbgleich.Fehlende(vorlagen, vorhanden, jahr, Heute()).Select(fehlend => new FehlendeVorlageBuchung(
                fehlend.Vorlage.Id,
                fehlend.Vorlage.Bezeichnung,
                fehlend.Vorlage.Art,
                fehlend.Vorlage.GeschaeftspartnerId,
                fehlend.Vorlage.Rhythmus,
                fehlend.Zeitraum.Bezeichnung,
                fehlend.Zeitraum.Von,
                fehlend.Zeitraum.Bis,
                fehlend.Vorlage.ErwartetBrutto,
                fehlend.Zeitraum.Bis)),
        ];
    }

    public async Task<VorlagenStand> StandAsync(DateOnly von, DateOnly bis, CancellationToken cancellationToken)
    {
        EnsureMandant();
        if (bis < von || von.Year < 2000 || bis.Year > 2100)
        {
            return new VorlagenStand(0, 0);
        }

        var vorlagen = await AktiveVorlagenAsync(cancellationToken);
        return vorlagen.Count == 0
            ? new VorlagenStand(0, 0)
            : VorlagenAbgleich.Stand(vorlagen, await VorhandenAsync(von, bis, cancellationToken), von, bis);
    }

    private Task<List<Vorlage>> AktiveVorlagenAsync(CancellationToken cancellationToken) =>
        context.Set<Vorlage>().AsNoTracking().Where(vorlage => vorlage.IsActive).ToListAsync(cancellationToken);

    /// <summary>
    /// The Buchungen that count for the Vorlagen, with a Stichtag between the two days: every one that is
    /// no Storno and is not cancelled by one, also a Vorschlag waiting in the Eingang. Its Stichtag is the
    /// Leistungsdatum, else the Belegdatum (<see cref="VorlagenAbgleich.Stichtag"/>). Read in one query,
    /// only the fields the comparison needs.
    /// </summary>
    private async Task<List<VorhandeneBuchung>> VorhandenAsync(DateOnly von, DateOnly bis, CancellationToken cancellationToken)
    {
        var buchungen = context.Set<Buchung>();
        var rows = await buchungen.AsNoTracking()
            .Where(buchung => buchung.StornoVonId == null)
            .Where(buchung => !buchungen.Any(storno => storno.StornoVonId == buchung.Id))
            .Where(buchung => (buchung.Leistungsdatum ?? buchung.Belegdatum) >= von && (buchung.Leistungsdatum ?? buchung.Belegdatum) <= bis)
            .Select(buchung => new
            {
                buchung.GeschaeftspartnerId,
                buchung.TechnischeAnlageId,
                buchung.Belegdatum,
                buchung.Leistungsdatum,
                Kategorien = buchung.Positionen.Select(position => position.KategorieId).ToList(),
            })
            .ToListAsync(cancellationToken);
        return
        [
            .. rows.Select(row => new VorhandeneBuchung(
                row.GeschaeftspartnerId,
                row.TechnischeAnlageId,
                row.Kategorien,
                VorlagenAbgleich.Stichtag(row.Belegdatum, row.Leistungsdatum))),
        ];
    }

    public async Task<StammdatenResult<BuchungAusVorlageData>> BuchungAusVorlageAsync(
        Guid vorlageId,
        DateOnly? leistungsdatum,
        decimal? brutto,
        CancellationToken cancellationToken)
    {
        EnsureMandant();
        var errors = new Checker()
            .Day("leistungsdatum", leistungsdatum, required: false)
            .Money("brutto", brutto, required: false)
            .Errors;
        if (errors.Count > 0)
        {
            return StammdatenResult<BuchungAusVorlageData>.Invalid(errors);
        }

        var vorlage = await context.Set<Vorlage>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == vorlageId, cancellationToken);
        if (vorlage is null)
        {
            return StammdatenResult<BuchungAusVorlageData>.Failed(StammdatenFailure.NotFound);
        }

        var vorschlag = BuchungAusVorlage.Erstellen(vorlage, Heute(), leistungsdatum, brutto);
        return StammdatenResult<BuchungAusVorlageData>.Ok(
            vorlage.Id,
            new BuchungAusVorlageData(vorlage.Bezeichnung, vorschlag.Buchung, vorschlag.Jahr, vorschlag.SteuerschluesselBekannt));
    }

    private void EnsureMandant()
    {
        if (scope.CurrentMandantId is null)
        {
            throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        }
    }

    /// <summary>Today as people in Austria see it: a period ends at their midnight, not at UTC's.</summary>
    private DateOnly Heute() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Austria).DateTime);

    private static readonly TimeZoneInfo Austria =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Vienna", out var vienna) ? vienna
        : TimeZoneInfo.TryFindSystemTimeZoneById("W. Europe Standard Time", out var westEurope) ? westEurope
        : TimeZoneInfo.Utc;
}
