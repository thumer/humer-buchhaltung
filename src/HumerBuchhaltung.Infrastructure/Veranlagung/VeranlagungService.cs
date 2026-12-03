using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Veranlagung;

/// <remarks>
/// <para>
/// Reads the data of the open Mandant once per request (<see cref="VeranlagungDaten"/>), lets the Fachkern calculate each
/// year needed once and only arranges the result: no amount is calculated here. The context limits every query to the open
/// Mandant.
/// </para>
/// <para>
/// An Einreichung is a snapshot of the figures calculated at the moment it is marked; it is never changed, only taken back
/// once (the change log and a rule on saving keep it that way). Two filtered unique indexes keep a year from having two valid
/// Einreichungen when two people mark it at the same moment.
/// </para>
/// </remarks>
internal sealed partial class VeranlagungService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    ILogger<VeranlagungService> logger) : IVeranlagungService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<VeranlagungView?> GetAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var daten = await VeranlagungDaten.LoadAsync(context, jahr, cancellationToken);
        var einstellungen = EinstellungenView(jahr, daten.Einstellungen(jahr));
        var einreichungen = daten.EinreichungenIn(jahr);
        var namen = await NamenAsync(einreichungen, cancellationToken);
        if (!VeranlagungDaten.HatRegeln(jahr))
        {
            return new VeranlagungView(
                jahr,
                RegelnVorhanden: false,
                VeranlagungDaten.JahreMitRegeln,
                einstellungen,
                [],
                [],
                null,
                null,
                null,
                null,
                null,
                null,
                [],
                null,
                [.. einreichungen.Select(einreichung => EinreichungView(einreichung, null, namen, gueltig: false))],
                null,
                daten.OhneZeileIn(jahr),
                [],
                daten.NichtBezahltIn(jahr));
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var regeln = regelwerk.Veranlagung!;
        var berechnung = daten.Berechnen(jahr);
        var vortrag = daten.Vortrag(jahr);
        var gueltige = VeranlagungEinreichung.Gueltige(einreichungen);
        return new VeranlagungView(
            jahr,
            RegelnVorhanden: true,
            VeranlagungDaten.JahreMitRegeln,
            einstellungen,
            [.. berechnung.Zeilen.Select(zeile => ZeileView(zeile, daten))],
            berechnung.Gruppen,
            berechnung.Werbungskosten,
            berechnung.Telearbeit,
            MobiliarView(berechnung.Mobiliar, vortrag),
            berechnung.Nebeneinkuenfte,
            PflichtView(berechnung.Pflichtveranlagung, regeln.Telearbeit?.Begriffe),
            berechnung.Lohnzettel,
            [.. berechnung.Hinweise.Select(hinweis => HinweisView(hinweis, regeln, daten))],
            gueltige is null ? null : new VeranlagungEingereicht(EinreichungView(gueltige, regeln, namen, gueltig: true), Abweichungen(gueltige, berechnung, regeln)),
            [.. einreichungen.Select(einreichung => EinreichungView(einreichung, regeln, namen, gueltig: einreichung == gueltige))],
            Vorjahr(jahr, daten, berechnung, regeln),
            daten.OhneZeileIn(jahr),
            [.. regelwerk.VorlaeufigFuer(RegelwerkBereich.Veranlagung).Select(punkt => punkt.Text)],
            daten.NichtBezahltIn(jahr));
    }

    public async Task<VeranlagungResult<VeranlagungEinstellungen>> SetEinstellungenAsync(int jahr, VeranlagungEinstellungenEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var data = new VeranlagungJahrData(eingabe.MobiliarVortragStart, eingabe.TelearbeitVereinbart ?? false, eingabe.Notiz);
        var errors = VeranlagungJahr.Validate(jahr, data).ToList();
        if (eingabe.Version is not { } version)
        {
            errors.Add(new FieldError("version", FieldErrorCode.Required));
        }

        if (errors.Count > 0)
        {
            return VeranlagungResult<VeranlagungEinstellungen>.Invalid(errors);
        }

        var gespeichert = await context.Set<VeranlagungJahr>().SingleOrDefaultAsync(entry => entry.Jahr == jahr, cancellationToken);
        if ((gespeichert?.Version ?? 0) != eingabe.Version)
        {
            return VeranlagungResult<VeranlagungEinstellungen>.Failed(VeranlagungFailure.Conflict);
        }

        if (gespeichert is null)
        {
            gespeichert = VeranlagungJahr.Create(Guid.CreateVersion7(), mandantId, jahr, data);
            context.Add(gespeichert);
        }
        else
        {
            context.Entry(gespeichert).Property(entry => entry.Version).OriginalValue = gespeichert.Version;
            gespeichert.Change(data);
        }

        if (!await SaveAsync(cancellationToken))
        {
            return VeranlagungResult<VeranlagungEinstellungen>.Failed(VeranlagungFailure.Conflict);
        }

        return VeranlagungResult<VeranlagungEinstellungen>.Ok(EinstellungenView(jahr, gespeichert));
    }

    public async Task<VeranlagungResult<VeranlagungEinreichungView>> EinreichenAsync(VeranlagungEinreichungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        if (eingabe.Jahr is not { } jahr)
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Invalid([new FieldError("jahr", FieldErrorCode.Required)]);
        }

        var errors = VeranlagungEinreichung.Validate(jahr, eingabe.Datum, BuchungenQuery.Today(time));
        if (errors.Count > 0)
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Invalid(errors);
        }

        if (!VeranlagungDaten.HatRegeln(jahr))
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Failed(VeranlagungFailure.KeinRegelwerk);
        }

        var daten = await VeranlagungDaten.LoadAsync(context, jahr, cancellationToken);
        var gueltige = daten.Gueltige(jahr);
        if (gueltige?.Id != eingabe.BerichtigtEinreichungId)
        {
            // A second Einreichung corrects the valid one and says so; anything else would leave two that count.
            return VeranlagungResult<VeranlagungEinreichungView>.Failed(VeranlagungFailure.Conflict);
        }

        var berechnung = daten.Berechnen(jahr);
        var einreichung = VeranlagungEinreichung.Create(
            Guid.CreateVersion7(),
            mandantId,
            jahr,
            eingabe.Datum!.Value,
            [.. berechnung.Zeilen.Select(zeile => new VeranlagungEinreichungZeile(zeile.Zeile.ToString(), zeile.Kennzahl, zeile.Einzutragen, zeile.Anzusetzen))],
            berechnung.Lohnzettel,
            berechnung.Mobiliar.VortragInsFolgejahr,
            gueltige,
            Confirm());
        context.Add(einreichung);
        if (!await SaveAsync(cancellationToken))
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Failed(VeranlagungFailure.Conflict);
        }

        LogEingereicht(logger, einreichung.Id, jahr, mandantId);
        var namen = await NamenAsync([einreichung], cancellationToken);
        return VeranlagungResult<VeranlagungEinreichungView>.Ok(EinreichungView(einreichung, Regelwerke.ForJahr(jahr).Veranlagung, namen, gueltig: true));
    }

    public async Task<VeranlagungResult<VeranlagungEinreichungView>> ZuruecknehmenAsync(Guid id, VeranlagungZuruecknahmeEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var einreichung = await context.Set<VeranlagungEinreichung>().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (einreichung is null)
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Failed(VeranlagungFailure.NotFound);
        }

        var errors = VeranlagungEinreichung.ValidateZuruecknahme(eingabe.Grund);
        if (errors.Count > 0)
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Invalid(errors);
        }

        // Only the one that counts is taken back: the chain of corrections stays readable, and taking back a correction lets
        // the Einreichung it corrected count again.
        var jahr = await context.Set<VeranlagungEinreichung>().AsNoTracking().Where(entry => entry.Jahr == einreichung.Jahr).ToListAsync(cancellationToken);
        if (VeranlagungEinreichung.Gueltige(jahr)?.Id != einreichung.Id)
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Failed(VeranlagungFailure.Conflict);
        }

        einreichung.Zuruecknehmen(eingabe.Grund!, Confirm());
        if (!await SaveAsync(cancellationToken))
        {
            return VeranlagungResult<VeranlagungEinreichungView>.Failed(VeranlagungFailure.Conflict);
        }

        LogZurueckgenommen(logger, einreichung.Id, einreichung.Jahr, mandantId);
        var namen = await NamenAsync([einreichung], cancellationToken);
        var regeln = VeranlagungDaten.HatRegeln(einreichung.Jahr) ? Regelwerke.ForJahr(einreichung.Jahr).Veranlagung : null;
        return VeranlagungResult<VeranlagungEinreichungView>.Ok(EinreichungView(einreichung, regeln, namen, gueltig: false));
    }

    public async Task<StandardkategorienErgebnis> StandardkategorienAsync(CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var vorhanden = await context.Set<Kategorie>().ToListAsync(cancellationToken);
        var angelegt = new List<Kategorie>();
        var gefunden = new List<Kategorie>();
        var sortOrder = vorhanden.Count == 0 ? 0 : vorhanden.Max(kategorie => kategorie.SortOrder);
        foreach (var standard in VeranlagungStandardkategorien.Alle)
        {
            if (VeranlagungStandardkategorien.Finden(standard, vorhanden.Concat(angelegt)) is { } da)
            {
                gefunden.Add(da);
                continue;
            }

            sortOrder = Math.Min(sortOrder + 10, 100_000);
            var data = standard with { SortOrder = sortOrder };
            if (Kategorie.Validate(data).Count > 0)
            {
                throw new InvalidOperationException("A standard Kategorie of the Veranlagung is not valid; check VeranlagungStandardkategorien.");
            }

            var kategorie = Kategorie.Create(Guid.CreateVersion7(), mandantId, data);
            context.Add(kategorie);
            angelegt.Add(kategorie);
        }

        if (angelegt.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
            LogStandardkategorien(logger, angelegt.Count, mandantId);
        }

        return new StandardkategorienErgebnis([.. angelegt.Select(StandardView)], [.. gefunden.Distinct().Select(StandardView)]);
    }

    public async Task<VeranlagungOffen?> OffenAsync(DateOnly heute, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var typ = await context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == mandantId).Select(mandant => mandant.Type).SingleAsync(cancellationToken);
        var jahr = heute.Year - 1;
        if (typ != MandantType.Privatperson || !VeranlagungDaten.HatRegeln(jahr))
        {
            return null;
        }

        var daten = await VeranlagungDaten.LoadAsync(context, jahr, cancellationToken);
        if (daten.Gueltige(jahr) is not null)
        {
            return null;
        }

        var lohnzettel = daten.LohnzettelIn(jahr).Count > 0;
        var positionen = daten.PositionenIn(jahr).Count > 0;
        if (!lohnzettel && !positionen && daten.ArbeitsmittelFuer(jahr).Count == 0)
        {
            return null;
        }

        var berechnung = daten.Berechnen(jahr);
        var arbeitsmittel = berechnung.Zeilen.Any(zeile => zeile.Herleitung.Any(schritt =>
            schritt.Art is VeranlagungSchrittArt.Abschreibung or VeranlagungSchrittArt.Sofortabzug or VeranlagungSchrittArt.Mobiliar));

        // The paying offices send the Lohnzettel by the end of February; asking for them earlier would only be noise.
        if (!lohnzettel && (positionen || arbeitsmittel) && heute >= new DateOnly(heute.Year, 3, 1))
        {
            return new VeranlagungOffen(VeranlagungOffenArt.LohnzettelFehlt, jahr, VeranlagungTexte.Offen(VeranlagungOffenArt.LohnzettelFehlt, jahr), null, null);
        }

        if (!lohnzettel && !positionen)
        {
            return null;
        }

        var frist = berechnung.Pflichtveranlagung.Frist;
        return new VeranlagungOffen(VeranlagungOffenArt.Offen, jahr, VeranlagungTexte.Offen(VeranlagungOffenArt.Offen, jahr), frist, frist.DayNumber - heute.DayNumber);
    }

    private static StandardkategorieView StandardView(Kategorie kategorie) => new(kategorie.Id, kategorie.Name, kategorie.Kind, kategorie.VeranlagungZeile);

    private static VeranlagungEinstellungen EinstellungenView(int jahr, VeranlagungJahr? einstellungen) =>
        einstellungen is null
            ? new VeranlagungEinstellungen(jahr, null, false, null, 0)
            : new VeranlagungEinstellungen(jahr, einstellungen.MobiliarVortragStart, einstellungen.TelearbeitVereinbart, einstellungen.Notiz, einstellungen.Version);

    private static VeranlagungVerweis? Verweis(VeranlagungReferenz? referenz, VeranlagungDaten daten) =>
        referenz is null ? null : new VeranlagungVerweis(daten.Herkunft(referenz.Id)?.Art ?? VeranlagungQuelle.Buchung, referenz.Id, referenz.Bezeichnung);

    private static VeranlagungZeileView ZeileView(VeranlagungZeileErgebnis zeile, VeranlagungDaten daten) =>
        new(
            zeile.Zeile,
            zeile.Kennzahl,
            zeile.Name,
            zeile.Gruppe,
            zeile.Regel.Erfassung,
            zeile.Summe,
            zeile.Anzusetzen,
            zeile.Einzutragen,
            [
                .. zeile.Herleitung.Select(schritt =>
                {
                    var herkunft = schritt.Referenz is { } referenz ? daten.Herkunft(referenz.Id) : null;
                    return new VeranlagungSchrittView(
                        schritt.Art,
                        schritt.Betrag,
                        schritt.Ausgangsbetrag,
                        schritt.PrivatanteilProzent,
                        schritt.Rundung,
                        schritt.Tage,
                        schritt.Abschreibung,
                        Verweis(schritt.Referenz, daten),
                        herkunft?.Datum,
                        herkunft?.MitBeleg);
                }),
            ]);

    private static VeranlagungHinweisView HinweisView(VeranlagungHinweis hinweis, Veranlagungsregeln regeln, VeranlagungDaten daten) =>
        new(
            hinweis.Code,
            hinweis.Schwere,
            VeranlagungTexte.Hinweis(hinweis, hinweis.Zeile is { } zeile ? regeln.Zeile(zeile).Name : null, hinweis.Referenz?.Bezeichnung, regeln.Telearbeit?.Begriffe),
            hinweis.Zeile,
            Verweis(hinweis.Referenz, daten),
            hinweis.Betrag);

    private static MobiliarView MobiliarView(MobiliarErgebnis mobiliar, MobiliarVortrag vortrag) =>
        new(
            mobiliar.AufwandDesJahres,
            mobiliar.VortragAusVorjahren,
            mobiliar.Voraussetzung,
            mobiliar.VortragVerwendet,
            mobiliar.AufwandVerwendet,
            mobiliar.Anzusetzen,
            mobiliar.VortragInsFolgejahr,
            vortrag.Quelle,
            vortrag.AusJahr,
            vortrag.AusEinreichung);

    private static PflichtveranlagungView PflichtView(PflichtveranlagungErgebnis pflicht, TelearbeitBegriffe? begriffe) =>
        new(
            pflicht.Pflicht,
            [.. pflicht.Gruende.Select(grund => new PflichtgrundView(grund.Grund, grund.Fundstelle, grund.ErklaerungspflichtUeberGrenze, VeranlagungTexte.Pflichtgrund(grund.Grund, begriffe)))],
            pflicht.Erklaerungsgrenze,
            pflicht.AbgabePapier,
            pflicht.AbgabeElektronisch,
            pflicht.AntragBis,
            pflicht.Frist,
            VeranlagungTexte.Pflichtveranlagung(pflicht));

    private static VeranlagungEinreichungView EinreichungView(VeranlagungEinreichung einreichung, Veranlagungsregeln? regeln, IReadOnlyDictionary<Guid, string> namen, bool gueltig) =>
        new(
            einreichung.Id,
            einreichung.Jahr,
            einreichung.EingereichtAm,
            namen.GetValueOrDefault(einreichung.RecordedBy, string.Empty),
            einreichung.RecordedAt,
            [
                .. einreichung.Zeilen
                    .Select(zeile => (Zeile: zeile, Ok: VeranlagungZeilen.TryParse(zeile.Zeile, out var code), Code: code))
                    .Where(entry => entry.Ok)
                    .Select(entry => new VeranlagungEinreichungZeileView(entry.Code, entry.Zeile.Kennzahl, regeln?.Zeile(entry.Code).Name ?? entry.Code.ToString(), entry.Zeile.Einzutragen, entry.Zeile.Anzusetzen)),
            ],
            einreichung.LohnzettelAnzahl,
            einreichung.SteuerpflichtigeBezuege,
            einreichung.AnrechenbareLohnsteuer,
            einreichung.MobiliarVortragInsFolgejahr,
            einreichung.BerichtigtEinreichungId,
            einreichung.ZurueckgenommenAm,
            einreichung.ZurueckgenommenVon is { } von ? namen.GetValueOrDefault(von, string.Empty) : null,
            einreichung.ZuruecknahmeGrund,
            gueltig);

    /// <summary>
    /// What differs between the Einreichung and today's calculation: per line what is to be entered (or, where that is equal,
    /// what counts), the Lohnzettel and the furniture carried forward. Lines in the order of the form.
    /// </summary>
    private static List<VeranlagungAbweichung> Abweichungen(VeranlagungEinreichung einreichung, VeranlagungBerechnung berechnung, Veranlagungsregeln regeln)
    {
        var damals = einreichung.Zeilen
            .Select(zeile => (Zeile: zeile, Ok: VeranlagungZeilen.TryParse(zeile.Zeile, out var code), Code: code))
            .Where(entry => entry.Ok)
            .ToDictionary(entry => entry.Code, entry => entry.Zeile);
        var jetzt = berechnung.Zeilen.ToDictionary(zeile => zeile.Zeile);
        var abweichungen = new List<VeranlagungAbweichung>();
        foreach (var regel in regeln.Zeilen.Where(regel => damals.ContainsKey(regel.Zeile) || jetzt.ContainsKey(regel.Zeile)))
        {
            var vorher = damals.GetValueOrDefault(regel.Zeile);
            var nachher = jetzt.GetValueOrDefault(regel.Zeile);
            if ((vorher?.Einzutragen ?? 0m) != (nachher?.Einzutragen ?? 0m))
            {
                abweichungen.Add(new VeranlagungAbweichung(VeranlagungAbweichungArt.Zeile, regel.Zeile, regel.Kennzahl, regel.Name, vorher?.Einzutragen ?? 0m, nachher?.Einzutragen ?? 0m));
            }
            else if ((vorher?.Anzusetzen ?? 0m) != (nachher?.Anzusetzen ?? 0m))
            {
                abweichungen.Add(new VeranlagungAbweichung(VeranlagungAbweichungArt.Zeile, regel.Zeile, regel.Kennzahl, $"{regel.Name} (angesetzt)", vorher?.Anzusetzen ?? 0m, nachher?.Anzusetzen ?? 0m));
            }
        }

        void Vergleich(VeranlagungAbweichungArt art, string bezeichnung, decimal vorher, decimal nachher)
        {
            if (vorher != nachher)
            {
                abweichungen.Add(new VeranlagungAbweichung(art, null, null, bezeichnung, vorher, nachher));
            }
        }

        Vergleich(VeranlagungAbweichungArt.LohnzettelAnzahl, "Anzahl der Lohnzettel", einreichung.LohnzettelAnzahl, berechnung.Lohnzettel.Anzahl);
        Vergleich(VeranlagungAbweichungArt.SteuerpflichtigeBezuege, "Steuerpflichtige Bezüge (Kennzahl 245)", einreichung.SteuerpflichtigeBezuege, berechnung.Lohnzettel.SteuerpflichtigeBezuege);
        Vergleich(VeranlagungAbweichungArt.AnrechenbareLohnsteuer, "Anrechenbare Lohnsteuer (Kennzahl 260)", einreichung.AnrechenbareLohnsteuer, berechnung.Lohnzettel.AnrechenbareLohnsteuer);
        Vergleich(VeranlagungAbweichungArt.MobiliarVortrag, "Mobiliar-Vortrag ins Folgejahr", einreichung.MobiliarVortragInsFolgejahr, berechnung.Mobiliar.VortragInsFolgejahr);
        return abweichungen;
    }

    /// <summary>What is to be entered per line this year and the year before, when the year before has rules and data.</summary>
    private static VeranlagungVorjahr? Vorjahr(int jahr, VeranlagungDaten daten, VeranlagungBerechnung berechnung, Veranlagungsregeln regeln)
    {
        var vorjahr = jahr - 1;
        if (!VeranlagungDaten.HatRegeln(vorjahr) || !daten.HatDaten(vorjahr))
        {
            return null;
        }

        var vorher = daten.Berechnen(vorjahr);
        return new VeranlagungVorjahr(
            vorjahr,
            [
                .. regeln.Zeilen
                    .Where(regel => vorher.Zeile(regel.Zeile) is not null || berechnung.Zeile(regel.Zeile) is not null)
                    .Select(regel => new VeranlagungVergleichZeile(regel.Zeile, regel.Kennzahl, regel.Name, vorher.Zeile(regel.Zeile)?.Einzutragen ?? 0m, berechnung.Zeile(regel.Zeile)?.Einzutragen ?? 0m)),
            ]);
    }

    /// <summary>The names of the people who marked or took back the Einreichungen, as they are now.</summary>
    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<VeranlagungEinreichung> einreichungen, CancellationToken cancellationToken)
    {
        var ids = einreichungen.SelectMany(entry => new[] { entry.RecordedBy, entry.ZurueckgenommenVon ?? Guid.Empty }).Where(id => id != Guid.Empty).Distinct().ToList();
        return ids.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking().Where(user => ids.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);
    }

    /// <summary>The signed-in person marks the year or takes it back.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A Veranlagung is marked as submitted by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }

    /// <summary>Saves; false when someone else changed the same record or the database refuses a second valid one.</summary>
    private async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return false;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            context.ChangeTracker.Clear();
            return false;
        }
    }

    // Log lines carry IDs and the year; never a name or a figure.
    [LoggerMessage(Level = LogLevel.Information, Message = "Veranlagung {Jahr} marked as submitted ({EinreichungId}) in Mandant {MandantId}.")]
    private static partial void LogEingereicht(ILogger logger, Guid einreichungId, int jahr, Guid mandantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Einreichung {EinreichungId} of {Jahr} taken back in Mandant {MandantId}.")]
    private static partial void LogZurueckgenommen(ILogger logger, Guid einreichungId, int jahr, Guid mandantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Anzahl} standard Kategorien of the Veranlagung created in Mandant {MandantId}.")]
    private static partial void LogStandardkategorien(ILogger logger, int anzahl, Guid mandantId);
}
