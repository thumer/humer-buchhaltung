using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>One recognition at a time per Mandant: a second click while one runs is refused, not charged twice.</summary>
internal sealed class BelegerkennungSperre
{
    private readonly ConcurrentDictionary<Guid, byte> _laufend = new();

    public bool TryEnter(Guid mandantId) => _laufend.TryAdd(mandantId, 0);

    public void Exit(Guid mandantId) => _laufend.TryRemove(mandantId, out _);
}

/// <remarks>
/// The order is chosen so that nothing is charged for a request that would be refused anyway: the
/// Beleg and its Vorschlag are checked first, the service is called after, and only then an earlier
/// Vorschlag of the recognition is rejected (it returns its Beleg to the Belegprüfung) and the new one
/// handed in. Every query is limited to the open Mandant by the context itself.
/// </remarks>
internal sealed partial class BelegerkennungService(
    AppDbContext context,
    MandantScope scope,
    IBelegService belege,
    IVorschlagService vorschlaege,
    IBelegErkennung erkennung,
    BelegerkennungSperre sperre,
    TimeProvider time,
    ILogger<BelegerkennungService> logger) : IBelegerkennungService
{
    /// <summary>How the prepared result is kept as JSON.</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public BelegerkennungStatus Status => new(erkennung.IsAvailable, erkennung.IsAvailable ? erkennung.MaxSeiten : 0);

    public async Task<BelegErkennungView?> GetAsync(Guid belegId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var gespeichert = await context.Set<BelegErkennung>().AsNoTracking().SingleOrDefaultAsync(entry => entry.BelegId == belegId, cancellationToken);
        return gespeichert is null ? null : await ToViewAsync(gespeichert, cancellationToken);
    }

    public async Task<BelegErkennungResult> ErkennenAsync(Guid belegId, bool ersetzen, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var beleg = await context.Set<Beleg>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == belegId, cancellationToken);
        if (beleg is null)
        {
            return BelegErkennungResult.Failed(BelegErkennungFehler.NotFound);
        }

        if (beleg.VerworfenAm is not null)
        {
            return BelegErkennungResult.Failed(BelegErkennungFehler.Discarded);
        }

        // Reading is charged: not for a Beleg that is zugeordnet to a Lohnzettel and will never be booked.
        if (await BelegZuordnung.BeimLohnzettel(context).AnyAsync(id => id == belegId, cancellationToken))
        {
            return BelegErkennungResult.Failed(BelegErkennungFehler.BeimLohnzettel);
        }

        VorschlagVersion? frueher = null;
        if (beleg.BuchungId is { } buchungId)
        {
            var buchung = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(entry => entry.Id == buchungId)
                .Select(entry => new { entry.Status, entry.Herkunft, entry.Version })
                .SingleAsync(cancellationToken);
            if (buchung.Status != BuchungStatus.Vorschlag)
            {
                return BelegErkennungResult.Failed(BelegErkennungFehler.Gebucht);
            }

            if (buchung.Herkunft != Herkunft.Erkennung)
            {
                return BelegErkennungResult.Failed(BelegErkennungFehler.AndererVorschlag);
            }

            if (!ersetzen)
            {
                return BelegErkennungResult.Failed(BelegErkennungFehler.VorschlagVorhanden);
            }

            frueher = new VorschlagVersion(buchungId, buchung.Version);
        }

        if (!erkennung.IsAvailable)
        {
            return BelegErkennungResult.Failed(BelegErkennungProblem.NichtEingerichtet);
        }

        // Refused before anything is read or sent: kinds the service does not read, files too large for one request.
        if (!BelegerkennungRegeln.UnterstuetzteDateiarten.Contains(beleg.MediaType))
        {
            return BelegErkennungResult.Failed(BelegErkennungProblem.DateiartNichtUnterstuetzt);
        }

        if (beleg.Size > BelegerkennungRegeln.MaxBytes)
        {
            return BelegErkennungResult.Failed(BelegErkennungProblem.ZuGross);
        }

        // Reading again is charged again: only when asked for.
        if (!ersetzen && await context.Set<BelegErkennung>().AnyAsync(entry => entry.BelegId == belegId, cancellationToken))
        {
            return BelegErkennungResult.Failed(BelegErkennungFehler.SchonGelesen);
        }

        if (!sperre.TryEnter(mandantId))
        {
            return BelegErkennungResult.Failed(BelegErkennungFehler.Laeuft);
        }

        try
        {
            return await RunAsync(beleg, frueher, cancellationToken);
        }
        finally
        {
            sperre.Exit(mandantId);
        }
    }

    private async Task<BelegErkennungResult> RunAsync(Beleg beleg, VorschlagVersion? frueher, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        BelegErkennungAntwort antwort;
        var file = await belege.OpenFileAsync(beleg.Id, cancellationToken);
        if (file is null)
        {
            return BelegErkennungResult.Failed(BelegErkennungFehler.NotFound);
        }

        await using (file.Content)
        {
            antwort = await erkennung.ErkennenAsync(new BelegErkennungEingabe(beleg.Id, beleg.MediaType, beleg.Sha256, beleg.Size, file.Content), cancellationToken);
        }

        if (antwort.Beleg is not { } erkannt)
        {
            LogFailed(logger, beleg.Id, antwort.Problem!.Value.ToString(), watch.ElapsedMilliseconds);
            return BelegErkennungResult.Failed(antwort.Problem!.Value);
        }

        // From here the result is paid for: it is kept even when the person left the page meanwhile,
        // and shown when the Beleg is opened again. So the request's token no longer counts.
        var ct = CancellationToken.None;
        var vorbereitung = BelegerkennungRegeln.Vorbereiten(erkannt, await KontextAsync(beleg, ct));
        var gespeichert = await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(ct);
            var ergebnis = vorbereitung;
            Guid? vorschlagId = null;

            // Asked for: the earlier Vorschlag goes, its Beleg returns to the Belegprüfung, and what was read now counts.
            var vorschlagMoeglich = true;
            if (frueher is not null && !(await vorschlaege.RejectAsync([frueher], ct)).Succeeded)
            {
                // Confirmed or changed while the service read: that stays; this result is information only.
                vorschlagMoeglich = false;
                ergebnis = ergebnis with
                {
                    Hinweise = ["Der frühere Vorschlag zu diesem Beleg wurde inzwischen bestätigt oder geändert. Dieses Ergebnis bleibt nur zur Information; ein neuer Vorschlag entsteht nicht.", .. ergebnis.Hinweise],
                    FehltFuerVorschlag = [.. ergebnis.FehltFuerVorschlag, "kein Vorschlag: der frühere ist inzwischen bearbeitet"],
                };
                LogEarlierVorschlagChanged(logger, beleg.Id);
            }

            if (vorschlagMoeglich && ergebnis.Vollstaendig)
            {
                var eingereicht = await vorschlaege.ProposeAsync(
                    new VorschlaegeEinreichen(Herkunft.Erkennung, BelegerkennungRegeln.Urheber, [new VorschlagEingabe(ergebnis.Buchung, [beleg.Id])]),
                    ct);
                if (eingereicht.Succeeded)
                {
                    vorschlagId = eingereicht.Ids[0];
                }
                else
                {
                    // Checked like any hand-in: what it refused is named, and the values stay to be booked by hand.
                    ergebnis = ergebnis with { FehltFuerVorschlag = ["Prüfung der Angaben (siehe Formular)"] };
                    LogProposalRefused(logger, beleg.Id);
                }
            }

            var zeile = await context.Set<BelegErkennung>().SingleOrDefaultAsync(entry => entry.BelegId == beleg.Id, ct);
            if (zeile is null)
            {
                zeile = BelegErkennung.Create(Guid.CreateVersion7(), beleg.MandantId, beleg.Id);
                context.Add(zeile);
            }

            zeile.Record(time.GetUtcNow(), erkannt.Quelle, erkannt.Seiten, vorschlagId, JsonSerializer.Serialize(ergebnis, Json));
            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return zeile;
        });

        var view = await ToViewAsync(gespeichert, ct);
        LogRecognised(logger, beleg.Id, view.Felder.Count, view.NichtGefunden.Count, view.VorschlagId is not null, watch.ElapsedMilliseconds);
        return BelegErkennungResult.Ok(view);
    }

    private async Task<ErkennungsKontext> KontextAsync(Beleg beleg, CancellationToken cancellationToken)
    {
        var mandantName = await context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == beleg.MandantId).Select(mandant => mandant.Name).SingleAsync(cancellationToken);
        var stammdaten = await context.Set<MandantStammdaten>().AsNoTracking().Select(entry => new { entry.OfficialName, entry.Uid }).FirstOrDefaultAsync(cancellationToken);
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Select(entry => new ErkennungsPartner(entry.Id, entry.Name, entry.Uid, entry.DefaultKategorieId, entry.DefaultSteuerschluessel))
            .ToListAsync(cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking()
            .Select(entry => new ErkennungsKategorie(entry.Id, entry.Name, entry.Kind, entry.IsActive, entry.NichtAnsetzbar))
            .ToListAsync(cancellationToken);
        var standorte = await context.Set<Standort>().AsNoTracking().ToDictionaryAsync(entry => entry.Id, cancellationToken);
        var zaehlpunkte = await context.Set<Zaehlpunkt>().AsNoTracking()
            .Where(entry => entry.TechnischeAnlageId != null && entry.Number != null)
            .Select(entry => new { entry.TechnischeAnlageId, entry.Number })
            .ToListAsync(cancellationToken);
        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking().ToListAsync(cancellationToken);

        // The name on the documents is the official one where it is known; the short name is tried too.
        var name = stammdaten?.OfficialName is { Length: > 0 } official ? official : mandantName;
        return new ErkennungsKontext(
            name,
            stammdaten?.Uid,
            partner,
            kategorien,
            [
                .. anlagen.Select(anlage => new ErkennungsAnlage(
                    anlage.Id,
                    anlage.Name,
                    anlage.StandortId,
                    standorte.GetValueOrDefault(anlage.StandortId)?.Name ?? string.Empty,
                    standorte.GetValueOrDefault(anlage.StandortId)?.Street,
                    [.. zaehlpunkte.Where(entry => entry.TechnischeAnlageId == anlage.Id).Select(entry => entry.Number!)])),
            ],
            beleg.Herkunft);
    }

    private async Task<BelegErkennungView> ToViewAsync(BelegErkennung gespeichert, CancellationToken cancellationToken)
    {
        var vorbereitung = JsonSerializer.Deserialize<BelegErkennungVorbereitung>(gespeichert.Ergebnis, Json)
            ?? throw new InvalidOperationException("A stored recognition has no result.");
        var offen = gespeichert.VorschlagId is { } id
                    && await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(buchung => buchung.Id == id && buchung.Status == BuchungStatus.Vorschlag, cancellationToken);
        var frueherer = FruehererPartner(gespeichert.Ergebnis, vorbereitung);
        return new BelegErkennungView(
            gespeichert.BelegId,
            gespeichert.ErkanntAm,
            gespeichert.Quelle,
            gespeichert.Seiten,
            gespeichert.VorschlagId,
            offen,
            vorbereitung.Buchung,
            vorbereitung.Felder,
            vorbereitung.NichtGefunden,
            vorbereitung.Hinweise,
            vorbereitung.FehltFuerVorschlag,
            vorbereitung.NeuerPartner ?? frueherer,
            frueherer is not null);
    }

    /// <summary>
    /// The new partner of a result kept before one was prepared (its JSON does not know the field): the name and UID it names as
    /// read. Null for every newer result, and where several partners fit and one of them is to be chosen.
    /// </summary>
    private static PartnerVorschlag? FruehererPartner(string ergebnis, BelegErkennungVorbereitung vorbereitung)
    {
        using var json = JsonDocument.Parse(ergebnis);
        return json.RootElement.TryGetProperty("neuerPartner", out _) || vorbereitung.Hinweise.Any(hinweis => hinweis.StartsWith("Mehrere Geschäftspartner", StringComparison.Ordinal))
            ? null
            : PartnerVorschlagRegeln.AusGelesen(vorbereitung.NichtGefunden.FirstOrDefault(feld => feld.Feld == "partnerId")?.Gelesen);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Beleg {BelegId} recognised: {Fields} fields, {Missing} not found, Vorschlag {Proposed}, {ElapsedMs} ms.")]
    private static partial void LogRecognised(ILogger logger, Guid belegId, int fields, int missing, bool proposed, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition of Beleg {BelegId} delivered nothing: {Problem} after {ElapsedMs} ms.")]
    private static partial void LogFailed(ILogger logger, Guid belegId, string problem, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "The earlier Vorschlag of Beleg {BelegId} was confirmed or changed during the recognition; the result is kept without a new Vorschlag.")]
    private static partial void LogEarlierVorschlagChanged(ILogger logger, Guid belegId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Vorschlag prepared from Beleg {BelegId} was refused by the checks of the Eingang.")]
    private static partial void LogProposalRefused(ILogger logger, Guid belegId);
}
