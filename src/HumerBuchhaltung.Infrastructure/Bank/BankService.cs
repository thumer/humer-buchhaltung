using System.Globalization;
using System.Security.Cryptography;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Bank;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Start;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context. Payments are recorded and taken back only through the books'
/// own steps – <see cref="IBuchungService.UpdateAsync"/> for a Buchung, <see cref="IRechnungService.ZahlungAsync"/> for the
/// Buchung of an invoice – inside the transaction of the step, so that the rules of reported periods, Nachträge and the year
/// of the Einnahmen-Ausgaben-Rechnung apply exactly as when a person changes the Buchung, and a refusal changes nothing.
/// </para>
/// <para>
/// Every changing step on an account takes the same application lock as an import into it, so that two imports, or an
/// import and an assignment, never work on the same lines at once. Lines are read for checks without tracking; what a step
/// changes is loaded again after the books have done their part.
/// </para>
/// </remarks>
internal sealed class BankService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    IBuchungService buchungen,
    IRechnungService rechnungen,
    IVorschlagService vorschlaege,
    IEnumerable<IBankVorschlaggeber> vorschlaggeber) : IBankService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    /// <summary>How long a step waits for another one on the same account; below the command timeout.</summary>
    private const int SperreWartezeitMs = 15_000;

    /// <summary>The most lines one step assigns.</summary>
    private const int MaxJeSchritt = 500;

    private const int MaxSuchtreffer = 20;

    /// <summary>Cleared lines a list shows at first; more on request, at most <see cref="MaxAnzahl"/>.</summary>
    private const int StandardAnzahl = 100;

    private const int MaxAnzahl = 1000;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    // --- Reading --------------------------------------------------------------------------------------------------------------

    public async Task<BankUebersicht> UebersichtAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var konten = await context.Set<Bankkonto>().AsNoTracking().OrderBy(konto => konto.Label).ToListAsync(cancellationToken);
        var staende = await BankStaende.LesenAsync(context, null, cancellationToken);
        var importe = await context.Set<Bankimport>().AsNoTracking()
            .GroupBy(import => import.BankkontoId)
            .Select(gruppe => new { KontoId = gruppe.Key, Von = gruppe.Min(import => import.Von), Bis = gruppe.Max(import => import.Bis), Letzter = gruppe.Max(import => import.ImportiertAm) })
            .ToDictionaryAsync(entry => entry.KontoId, cancellationToken);
        var stand = konten.Select(konto =>
        {
            var zeilen = staende.Where(zeile => zeile.BankkontoId == konto.Id).ToList();
            var import = importe.GetValueOrDefault(konto.Id);
            return new BankkontoStand(
                konto.Id,
                konto.Label,
                konto.Iban,
                konto.IsActive,
                zeilen.Count(entry => entry.Stand == BankbewegungStand.Offen),
                zeilen.Count(entry => entry.Stand == BankbewegungStand.ImEingang),
                zeilen.Count(entry => BankStaende.Geklaert(entry.Stand)),
                import?.Von,
                import?.Bis,
                import?.Letzter);
        }).ToList();
        return new BankUebersicht(stand, stand.Sum(konto => konto.Offen));
    }

    public async Task<BankArbeitsliste?> ListeAsync(Guid bankkontoId, BankFilter filter, int? anzahl, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (!Enum.IsDefined(filter) || !await context.Set<Bankkonto>().AnyAsync(konto => konto.Id == bankkontoId, cancellationToken))
        {
            return null;
        }

        // Lean first: where every line stands. Then only the lines shown are read with their text and proposals; open lines
        // all (they wait for work), cleared ones newest first up to the number asked for.
        var staende = await BankStaende.LesenAsync(context, bankkontoId, cancellationToken);
        var grenze = Math.Clamp(anzahl ?? StandardAnzahl, 1, MaxAnzahl);
        var passend = staende.Where(zeile => filter switch
        {
            BankFilter.Offen => zeile.Stand is BankbewegungStand.Offen or BankbewegungStand.ImEingang,
            BankFilter.Geklaert => BankStaende.Geklaert(zeile.Stand),
            _ => true,
        }).ToList();
        var gezeigt = passend.Where(zeile => !BankStaende.Geklaert(zeile.Stand)).Take(MaxAnzahl)
            .Concat(passend.Where(zeile => BankStaende.Geklaert(zeile.Stand)).Take(grenze))
            .Select(zeile => zeile.Id)
            .ToHashSet();

        var daten = await BankDaten.LesenAsync(context, bankkontoId, gezeigt, cancellationToken);
        var zeilen = daten.Zeilen.Where(zeile => gezeigt.Contains(zeile.Id)).ToList();
        var offen = zeilen.Where(zeile => daten.Stand(zeile) == BankbewegungStand.Offen).ToList();
        var vorschlaegeJeZeile = await VorschlaegeAsync(offen, daten, cancellationToken);
        var ansichten = await AnsichtenAsync(zeilen, daten, vorschlaegeJeZeile, cancellationToken);
        var importe = await context.Set<Bankimport>().AsNoTracking().Where(import => import.BankkontoId == bankkontoId).Select(import => new { import.Von, import.Bis }).ToListAsync(cancellationToken);
        return new BankArbeitsliste(
            bankkontoId,
            filter,
            staende.Count(zeile => zeile.Stand == BankbewegungStand.Offen),
            staende.Count(zeile => zeile.Stand == BankbewegungStand.ImEingang),
            staende.Count(zeile => BankStaende.Geklaert(zeile.Stand)),
            vorschlaegeJeZeile.Values.Count(liste => liste.FirstOrDefault() is { Eindeutig: true }),
            importe.Count == 0 ? null : importe.Min(import => import.Von),
            importe.Count == 0 ? null : importe.Max(import => import.Bis),
            ansichten,
            passend.Count - ansichten.Count);
    }

    public async Task<BankbewegungView?> GetAsync(Guid bewegungId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var kontoId = await context.Set<Bankbewegung>().AsNoTracking().Where(zeile => zeile.Id == bewegungId).Select(zeile => (Guid?)zeile.BankkontoId).SingleOrDefaultAsync(cancellationToken);
        return kontoId is { } konto ? await AnsichtAsync(bewegungId, konto, cancellationToken) : null;
    }

    public async Task<IReadOnlyList<BankBuchungTreffer>?> SuchenAsync(Guid bewegungId, string? suche, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var kontoId = await context.Set<Bankbewegung>().AsNoTracking().Where(entry => entry.Id == bewegungId).Select(entry => (Guid?)entry.BankkontoId).SingleOrDefaultAsync(cancellationToken);
        if (kontoId is not { } konto)
        {
            return null;
        }

        var daten = await BankDaten.LesenAsync(context, konto, [bewegungId], cancellationToken);
        var zeile = daten.Zeilen.Single(entry => entry.Id == bewegungId);
        var partnerNamen = daten.Partner.ToDictionary(partner => partner.Id, partner => partner.Name);
        var text = Checker.Clean(suche);
        var vergleich = Buchungstext.Vergleichsform(text);
        var betrag = text is null ? null : ElbaCsv.Betrag(text.Replace("€", string.Empty, StringComparison.Ordinal).Trim()) ?? (decimal.TryParse(text, NumberStyles.Number, CultureInfo.GetCultureInfo("de-AT"), out var zahl) ? zahl : null);
        return
        [
            .. daten.Abgleichbuchungen()
                .Where(buchung => Math.Sign(buchung.Offen) == Math.Sign(zeile.Betrag))
                .Where(buchung => text is null
                    || Buchungstext.Vergleichsform(partnerNamen.GetValueOrDefault(buchung.PartnerId)).Contains(vergleich, StringComparison.Ordinal)
                    || Buchungstext.Vergleichsform(buchung.Belegnummer).Contains(vergleich, StringComparison.Ordinal)
                    || (betrag is { } gesucht && (Math.Abs(buchung.Offen) == Math.Abs(gesucht) || buchung.Brutto == Math.Abs(gesucht))))
                .OrderByDescending(buchung => buchung.Offen == zeile.Betrag)
                .ThenBy(buchung => Math.Abs(buchung.Belegdatum.DayNumber - zeile.Buchungsdatum.DayNumber))
                .Take(MaxSuchtreffer)
                .Select(buchung => new BankBuchungTreffer(Posten(daten, buchung.Id, buchung.Offen == zeile.Betrag ? zeile.Betrag : buchung.Offen, zeile, partnerNamen), buchung.Offen == zeile.Betrag)),
        ];
    }

    public async Task<BankOffenePosten?> OffenePostenAsync(Guid bankkontoId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (!await context.Set<Bankkonto>().AnyAsync(konto => konto.Id == bankkontoId, cancellationToken))
        {
            return null;
        }

        var staende = await BankStaende.LesenAsync(context, bankkontoId, cancellationToken);
        var offenIds = staende.Where(zeile => zeile.Stand == BankbewegungStand.Offen).Select(zeile => zeile.Id).Take(MaxAnzahl).ToHashSet();
        var daten = await BankDaten.LesenAsync(context, bankkontoId, offenIds, cancellationToken);
        var ansichten = await AnsichtenAsync([.. daten.Zeilen.Where(zeile => offenIds.Contains(zeile.Id))], daten, new Dictionary<Guid, IReadOnlyList<BankVorschlag>>(), cancellationToken);

        // The days the statements cover, piece by piece: a gap between two statements is no day „without bank line“.
        var abschnitte = Abschnitte(await context.Set<Bankimport>().AsNoTracking()
            .Where(import => import.BankkontoId == bankkontoId)
            .Select(import => new BankAbschnitt(import.Von, import.Bis))
            .ToListAsync(cancellationToken));
        if (abschnitte.Count == 0)
        {
            return new BankOffenePosten(bankkontoId, null, null, ansichten, [], []);
        }

        var von = abschnitte[0].Von;
        var bis = abschnitte[^1].Bis;

        // Paid through the bank in those days, and not (fully) found on a line of any account. Cash, private money and
        // withdrawals never need a bank line (C-15).
        var bezahlt = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag && buchung.Zahlungsweg == Zahlungsweg.Bank && buchung.Zahlungsdatum >= von && buchung.Zahlungsdatum <= bis)
            .Select(buchung => buchung.Id)
            .ToListAsync(cancellationToken);
        var buchungen = await BankDaten.BuchungenAsync(context, DateOnly.MaxValue, bezahlt, cancellationToken);
        var zugeordnet = await context.Set<Bankzuordnung>().AsNoTracking()
            .Where(zuordnung => bezahlt.Contains(zuordnung.BuchungId))
            .GroupBy(zuordnung => zuordnung.BuchungId)
            .Select(gruppe => new { BuchungId = gruppe.Key, Summe = gruppe.Sum(zuordnung => zuordnung.Betrag) })
            .ToDictionaryAsync(entry => entry.BuchungId, entry => entry.Summe, cancellationToken);
        var partnerNamen = daten.Partner.ToDictionary(partner => partner.Id, partner => partner.Name);
        var ohneZeile = buchungen.Values
            .Where(buchung => buchung.Brutto != 0m
                && buchung.Zahlungsdatum is { } tag && abschnitte.Any(abschnitt => abschnitt.Von <= tag && tag <= abschnitt.Bis)
                && zugeordnet.GetValueOrDefault(buchung.Id) != BankDaten.Erwartet(buchung))
            .OrderBy(buchung => buchung.Zahlungsdatum)
            .Select(buchung => new BankVorschlagPosten(
                buchung.Id,
                BankDaten.Erwartet(buchung) - zugeordnet.GetValueOrDefault(buchung.Id),
                buchung.Belegnummer,
                partnerNamen.GetValueOrDefault(buchung.PartnerId) ?? string.Empty,
                buchung.Art,
                buchung.Belegdatum,
                buchung.Zahlungsdatum,
                buchung.Zahlungsweg,
                buchung.Brutto,
                BankDaten.Erwartet(buchung) - zugeordnet.GetValueOrDefault(buchung.Id),
                null,
                null,
                null))
            .ToList();
        return new BankOffenePosten(bankkontoId, von, bis, ansichten, ohneZeile, abschnitte);
    }

    /// <summary>Overlapping or touching periods of statements joined, in order.</summary>
    private static List<BankAbschnitt> Abschnitte(IEnumerable<BankAbschnitt> einzelne)
    {
        var ergebnis = new List<BankAbschnitt>();
        foreach (var abschnitt in einzelne.OrderBy(entry => entry.Von))
        {
            if (ergebnis.Count > 0 && abschnitt.Von <= ergebnis[^1].Bis.AddDays(1))
            {
                ergebnis[^1] = ergebnis[^1] with { Bis = abschnitt.Bis > ergebnis[^1].Bis ? abschnitt.Bis : ergebnis[^1].Bis };
            }
            else
            {
                ergebnis.Add(abschnitt);
            }
        }

        return ergebnis;
    }

    public async Task<Wartend?> WartendAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (!await context.Set<Bankbewegung>().AnyAsync(cancellationToken))
        {
            return null;
        }

        var offen = (await BankStaende.LesenAsync(context, null, cancellationToken)).Where(zeile => zeile.Stand == BankbewegungStand.Offen).ToList();
        return new Wartend(offen.Count, offen.Count == 0 ? null : offen.Min(zeile => zeile.Buchungsdatum));
    }
    public async Task<IReadOnlyList<BankregelView>> RegelnAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var regeln = await context.Set<Bankregel>().AsNoTracking().OrderBy(regel => regel.Merkmal).ThenBy(regel => regel.Wert).ToListAsync(cancellationToken);
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(entry => entry.Id, entry => entry.Name, cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(entry => entry.Id, entry => entry.Name, cancellationToken);
        var namen = await NamenAsync([.. regeln.Select(regel => regel.GelerntVon)], cancellationToken);
        return [.. regeln.Select(regel => Regelansicht(regel, partner, kategorien, namen))];
    }

    // --- Import ---------------------------------------------------------------------------------------------------------------

    public async Task<BankResult<BankauszugVorschau>> VorschauAsync(Guid bankkontoId, BankDatei datei, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        _ = MandantId;
        var konto = await context.Set<Bankkonto>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == bankkontoId, cancellationToken);
        if (konto is null)
        {
            return BankResult<BankauszugVorschau>.Failed(BankFailure.NotFound);
        }

        var gelesen = await LesenAsync(datei, konto, cancellationToken);
        if (gelesen.Fehler is { } fehler)
        {
            return fehler.As<BankauszugVorschau>();
        }

        var auszug = gelesen.Auszug!;
        var gespeichert = await GespeichertAsync(konto.Id, auszug, cancellationToken);
        var befunde = Dublettenpruefung.Pruefen(auszug.Zeilen, gespeichert.Zeilen);
        var vorhanden = gespeichert.Zeilen.ToDictionary(zeile => zeile.Id);
        var zeilen = befunde.Select(befund =>
        {
            var zeile = auszug.Zeilen[befund.Index];
            var bekannt = befund.VorhandeneId is { } id && vorhanden.TryGetValue(id, out var gefunden)
                ? new BankVorhandeneZeile(gefunden.Id, gefunden.Buchungsdatum, gefunden.Betrag, gefunden.Text, gespeichert.Staende.GetValueOrDefault(gefunden.Id))
                : null;
            return new BankVorschauZeile(befund.Index, befund.Fingerabdruck, zeile.Buchungsdatum, zeile.Valuta, zeile.Betrag, zeile.Text, zeile.Teile.Gegenpartei, befund.Stand, bekannt);
        }).ToList();
        var schonImportiert = await context.Set<Bankimport>().AnyAsync(import => import.BankkontoId == konto.Id && import.DateiPruefsumme == gelesen.Pruefsumme, cancellationToken);
        return BankResult<BankauszugVorschau>.Ok(new BankauszugVorschau(
            auszug.Art,
            gelesen.Pruefsumme,
            auszug.Von!.Value,
            auszug.Bis!.Value,
            zeilen.Count,
            zeilen.Count(zeile => zeile.Stand == Dublettenstand.Neu),
            zeilen.Count(zeile => zeile.Stand == Dublettenstand.SchonVorhanden),
            zeilen.Count(zeile => zeile.Stand == Dublettenstand.Fraglich),
            auszug.Zeilen.Where(zeile => zeile.Betrag > 0).Sum(zeile => zeile.Betrag),
            auszug.Zeilen.Where(zeile => zeile.Betrag < 0).Sum(zeile => zeile.Betrag),
            auszug.Kontrolle,
            auszug.Art == BankauszugArt.Pdf,
            schonImportiert,
            zeilen,
            !gelesen.KontoGenannt,
            auszug.Art == BankauszugArt.Pdf && auszug.Kontrolle is null));
    }

    public async Task<BankResult<BankimportErgebnis>> ImportierenAsync(Guid bankkontoId, BankDatei datei, BankImportBestaetigung bestaetigung, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        ArgumentNullException.ThrowIfNull(bestaetigung);
        var mandantId = MandantId;
        var konto = await context.Set<Bankkonto>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == bankkontoId, cancellationToken);
        if (konto is null)
        {
            return BankResult<BankimportErgebnis>.Failed(BankFailure.NotFound);
        }

        if (Checker.Clean(bestaetigung.Pruefsumme) is not { } pruefsumme)
        {
            return BankResult<BankimportErgebnis>.Invalid([new FieldError("pruefsumme", FieldErrorCode.Required)]);
        }

        if (!konto.IsActive)
        {
            return BankResult<BankimportErgebnis>.Failed(BankFailure.KontoInaktiv);
        }

        var gelesen = await LesenAsync(datei, konto, cancellationToken);
        if (gelesen.Fehler is { } fehler)
        {
            return fehler.As<BankimportErgebnis>();
        }

        if (!string.Equals(gelesen.Pruefsumme, pruefsumme, StringComparison.OrdinalIgnoreCase))
        {
            return BankResult<BankimportErgebnis>.Failed(BankFailure.AndereDatei);
        }

        var auszug = gelesen.Auszug!;
        var fraglichGewaehlt = (bestaetigung.FraglichUebernehmen ?? []).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var durch = BuchungChecks.Confirm(actors, time);
        try
        {
            var ergebnis = await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                context.ChangeTracker.Clear();
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                if (!await SperrenAsync(mandantId, konto.Id, cancellationToken))
                {
                    return BankResult<BankimportErgebnis>.Failed(BankFailure.Stale);
                }

                // Checked again under the lock: an import that waited finds the lines of the one before it.
                var gespeichert = await GespeichertAsync(konto.Id, auszug, cancellationToken);
                var befunde = Dublettenpruefung.Pruefen(auszug.Zeilen, gespeichert.Zeilen);
                if (fraglichGewaehlt.Any(fingerabdruck => !befunde.Any(befund => befund.Stand == Dublettenstand.Fraglich && befund.Fingerabdruck == fingerabdruck)))
                {
                    return BankResult<BankimportErgebnis>.Invalid([new FieldError("fraglichUebernehmen", FieldErrorCode.InvalidValue)]);
                }

                var neu = befunde.Where(befund => befund.Stand == Dublettenstand.Neu || (befund.Stand == Dublettenstand.Fraglich && fraglichGewaehlt.Contains(befund.Fingerabdruck))).ToList();
                if (neu.Count == 0)
                {
                    return BankResult<BankimportErgebnis>.Failed(befunde.Any(befund => befund.Stand == Dublettenstand.Fraglich) ? BankFailure.NurFraglich : BankFailure.NichtsNeues);
                }

                var fraglich = befunde.Count(befund => befund.Stand == Dublettenstand.Fraglich);
                var import = Bankimport.Create(
                    Guid.CreateVersion7(),
                    mandantId,
                    konto.Id,
                    auszug.Art,
                    gelesen.Pruefsumme,

                    // The days the statement covers: the period a PDF names, else the days of its first and last line.
                    auszug.ZeitraumVon is { } von && von <= auszug.Von!.Value ? von : auszug.Von!.Value,
                    auszug.ZeitraumBis is { } bis && bis >= auszug.Bis!.Value ? bis : auszug.Bis!.Value,
                    auszug.Zeilen.Count,
                    neu.Count,
                    befunde.Count(befund => befund.Stand == Dublettenstand.SchonVorhanden),
                    fraglich,
                    neu.Count(befund => befund.Stand == Dublettenstand.Fraglich),
                    durch);
                context.Add(import);
                foreach (var befund in neu)
                {
                    context.Add(Bankbewegung.Erfassen(Guid.CreateVersion7(), mandantId, konto.Id, import.Id, auszug.Zeilen[befund.Index], befund.Fingerabdruck));
                }

                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return BankResult<BankimportErgebnis>.Ok(new BankimportErgebnis(import.Id, import.Neu, import.SchonVorhanden, import.Fraglich, import.FraglichUebernommen, import.Von, import.Bis));
            });
            return ergebnis;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return BankResult<BankimportErgebnis>.Failed(BankFailure.Stale);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    // --- Assigning ------------------------------------------------------------------------------------------------------------

    public async Task<BankResult<IReadOnlyList<BankbewegungView>>> ZuordnenAsync(IReadOnlyList<BankZuordnungEingabe> zuordnungen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(zuordnungen);
        var mandantId = MandantId;
        if (zuordnungen.Count == 0 || zuordnungen.Count > MaxJeSchritt || zuordnungen.Any(eingabe => eingabe is null))
        {
            return BankResult<IReadOnlyList<BankbewegungView>>.Invalid([new FieldError("zuordnungen", zuordnungen.Count == 0 ? FieldErrorCode.Required : FieldErrorCode.TooMany, MaxJeSchritt)]);
        }

        if (zuordnungen.Select(eingabe => eingabe.BewegungId).Distinct().Count() != zuordnungen.Count)
        {
            return BankResult<IReadOnlyList<BankbewegungView>>.Invalid([new FieldError("zuordnungen", FieldErrorCode.Duplicate)]);
        }

        var ids = zuordnungen.Select(eingabe => eingabe.BewegungId).ToList();
        var konten = await context.Set<Bankbewegung>().AsNoTracking().Where(zeile => ids.Contains(zeile.Id)).Select(zeile => new { zeile.Id, zeile.BankkontoId }).ToListAsync(cancellationToken);
        if (konten.Count != ids.Count)
        {
            return BankResult<IReadOnlyList<BankbewegungView>>.Failed(BankFailure.NotFound);
        }

        var durch = BuchungChecks.Confirm(actors, time);
        var kontoIds = konten.Select(entry => entry.BankkontoId).Distinct().OrderBy(id => id).ToList();
        var ergebnis = await InTransaktionAsync(mandantId, kontoIds, async () =>
        {
            // Read once; each line writes what it did into it, so that the next line sees the Buchungen as they are now.
            var daten = await BankDaten.LesenAsync(context, kontoIds.Count == 1 ? kontoIds[0] : null, ids, cancellationToken);
            var probleme = new List<BankProblem>();
            foreach (var eingabe in zuordnungen)
            {
                if (await ZuordnenEinzelnAsync(mandantId, eingabe, daten, durch, cancellationToken) is { } problem)
                {
                    probleme.Add(problem);

                    // The first refusal says enough; nothing of the step is kept anyway.
                    break;
                }
            }

            return probleme.Count == 0 ? null : new BankResult<IReadOnlyList<BankbewegungView>>(null, probleme[0].Failure, probleme[0].Errors, [], probleme[0].Buchung, probleme[0].Rechnung, probleme);
        }, cancellationToken);
        if (ergebnis is not null)
        {
            return ergebnis;
        }

        var ansichten = new List<BankbewegungView>();
        foreach (var konto in kontoIds)
        {
            var zeilenDesKontos = konten.Where(entry => entry.BankkontoId == konto).Select(entry => entry.Id).ToHashSet();
            ansichten.AddRange(await AnsichtenAsync(konto, zeilenDesKontos, cancellationToken));
        }

        return BankResult<IReadOnlyList<BankbewegungView>>.Ok([.. ids.Select(id => ansichten.Single(ansicht => ansicht.Id == id))]);
    }

    /// <summary>Assigns one line inside the transaction of the step; returns what refused it, or null.</summary>
    private async Task<BankProblem?> ZuordnenEinzelnAsync(Guid mandantId, BankZuordnungEingabe eingabe, BankDaten daten, Confirmation durch, CancellationToken cancellationToken)
    {
        BankProblem Problem(BankFailure failure, params FieldError[] errors) => new(eingabe.BewegungId, failure, errors, null, null);

        if (eingabe.Version is not { } version)
        {
            return Problem(BankFailure.Invalid, new FieldError("version", FieldErrorCode.Required));
        }

        var zeile = daten.Zeilen.Single(entry => entry.Id == eingabe.BewegungId);
        if (zeile.Version != version)
        {
            return Problem(BankFailure.Stale);
        }

        if (daten.Stand(zeile) != BankbewegungStand.Offen)
        {
            return Problem(BankFailure.FalscherStand);
        }

        // The Buchungen and parts exactly as the person saw and confirmed them; never what the rules would pick now.
        if (eingabe.Posten is not { Count: > 0 } posten)
        {
            return Problem(BankFailure.Invalid, new FieldError("posten", FieldErrorCode.Required));
        }

        List<(Guid BuchungId, decimal? Betrag)> gewaehlt = [.. posten.Select(entry => (entry.BuchungId, entry.Betrag))];

        if (gewaehlt.Count > Buchung.MaxPositionen || gewaehlt.Select(entry => entry.BuchungId).Distinct().Count() != gewaehlt.Count)
        {
            return Problem(BankFailure.Invalid, new FieldError("posten", FieldErrorCode.Duplicate));
        }

        var teile = new List<(BuchungKurz Buchung, decimal Betrag)>();
        for (var index = 0; index < gewaehlt.Count; index++)
        {
            var feld = string.Create(CultureInfo.InvariantCulture, $"posten.{index}");
            if (!daten.Buchungen.TryGetValue(gewaehlt[index].BuchungId, out var buchung) || !daten.KannBezahltWerden(buchung))
            {
                return Problem(BankFailure.Invalid, new FieldError($"{feld}.buchungId", FieldErrorCode.UnknownReference));
            }

            var offen = BankDaten.Erwartet(buchung) - daten.Zugeordnet(buchung.Id);
            var betrag = gewaehlt.Count == 1 ? zeile.Betrag : gewaehlt[index].Betrag ?? offen;
            if (betrag == 0m || betrag != decimal.Round(betrag, 2) || Math.Sign(betrag) != Math.Sign(zeile.Betrag) || Math.Sign(offen) != Math.Sign(betrag) || Math.Abs(betrag) > Math.Abs(offen))
            {
                return Problem(BankFailure.Betrag, new FieldError($"{feld}.betrag", FieldErrorCode.OutOfRange));
            }

            teile.Add((buchung, betrag));
        }

        if (teile.Sum(teil => teil.Betrag) != zeile.Betrag)
        {
            return Problem(BankFailure.Betrag, new FieldError("posten", FieldErrorCode.AmountsDoNotAddUp));
        }

        // Every Buchung: is it fully paid with this line, and on which day? A part payment leaves it unpaid.
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var schritte = new List<(BuchungKurz Buchung, decimal Betrag, DateOnly? Setzen)>();
        foreach (var (buchung, betrag) in teile)
        {
            var bisher = (daten.ZuordnungenJeBuchung.GetValueOrDefault(buchung.Id) ?? [])
                .Where(zuordnung => zuordnung.BankbewegungId != zeile.Id)
                .Select(zuordnung => (Tag: daten.Tag(zuordnung.BankbewegungId) ?? zeile.Buchungsdatum, zuordnung.Betrag))
                .Append((zeile.Buchungsdatum, betrag))
                .ToList();
            var bild = Teilzahlung.Bewerten(BankDaten.Erwartet(buchung), bisher, tag => perioden.ZeitraumOf(tag)?.Kennung ?? tag.Year.ToString(CultureInfo.InvariantCulture));
            switch (bild.Stand)
            {
                case Zahlungsstand.Ueberzahlt:
                    return Problem(BankFailure.Betrag, new FieldError("posten", FieldErrorCode.OutOfRange));
                case Zahlungsstand.Uneinheitlich:
                    return Problem(BankFailure.Uneinheitlich);
                case Zahlungsstand.Vollstaendig when buchung.Zahlungsdatum is null
                    || buchung.Zahlungsweg != Zahlungsweg.Bank
                    || (eingabe.ZahlungsdatumUebernehmen && buchung.Zahlungsdatum != bild.Zahlungstag):
                    schritte.Add((buchung, betrag, bild.Zahlungstag));
                    break;
                default:
                    schritte.Add((buchung, betrag, null));
                    break;
            }
        }

        // The payments, through the books' own steps; each saves itself inside the transaction.
        var gesetzt = new List<(BuchungKurz Buchung, decimal Betrag, bool Gesetzt, Guid? RechnungId)>();
        foreach (var (buchung, betrag, tagNeu) in schritte)
        {
            var rechnung = daten.Rechnungen.GetValueOrDefault(buchung.Id);

            // An invoice confirmed as paid keeps its day: it is taken back and confirmed anew on the invoice, not from here.
            var setzen = rechnung is { Status: not RechnungStatus.Ausgestellt } ? null : tagNeu;
            if (setzen is { } tag)
            {
                var fehler = rechnung is not null
                    ? await RechnungBezahlenAsync(rechnung, tag, cancellationToken)
                    : await BuchungBezahlenAsync(buchung.Id, tag, Zahlungsweg.Bank, cancellationToken);
                if (fehler is not null)
                {
                    return fehler with { BewegungId = zeile.Id };
                }
            }

            gesetzt.Add((buchung, betrag, setzen is not null, rechnung?.Id));
        }

        context.ChangeTracker.Clear();
        var bewegung = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == zeile.Id, cancellationToken);
        await AufraeumenAsync(bewegung, daten, cancellationToken);
        var neue = gesetzt
            .Select(entry => Bankzuordnung.Create(Guid.CreateVersion7(), mandantId, bewegung.Id, entry.Buchung.Id, entry.RechnungId, entry.Betrag, entry.Gesetzt, entry.Buchung.Zahlungsdatum, entry.Buchung.Zahlungsweg, durch))
            .ToList();
        context.AddRange(neue);

        bewegung.Zuordnen(durch);
        if (eingabe.Merken && gesetzt.Count > 0)
        {
            var erste = gesetzt[0].Buchung;
            var kategorie = await context.Set<Buchung>().AsNoTracking().Where(entry => entry.Id == erste.Id).SelectMany(entry => entry.Positionen).OrderBy(position => position.Nr).Select(position => (Guid?)position.KategorieId).FirstOrDefaultAsync(cancellationToken);
            await LernenAsync(mandantId, bewegung.Teile, regel => regel.LernePartner(erste.PartnerId, kategorie, erste.Art, durch), (merkmal, wert) => Bankregel.FuerPartner(Guid.CreateVersion7(), mandantId, merkmal, wert, erste.PartnerId, kategorie, erste.Art, durch), cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        daten.Fortschreiben(bewegung, neue, [.. schritte.Where(schritt => schritt.Setzen is not null && gesetzt.Any(entry => entry.Buchung.Id == schritt.Buchung.Id && entry.Gesetzt)).Select(schritt => (schritt.Buchung.Id, schritt.Setzen!.Value))]);
        return null;
    }

    public async Task<BankResult<BankbewegungView>> VorschlagAsync(Guid bewegungId, BankVorschlagEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var durch = BuchungChecks.Confirm(actors, time);
        return await SchrittAsync(bewegungId, eingabe.Version, async (zeile, daten) =>
        {
            var konto = await context.Set<Bankkonto>().AsNoTracking().SingleAsync(entry => entry.Id == zeile.BankkontoId, cancellationToken);
            var vorschlag = (await VorschlaegeAsync([zeile], daten, cancellationToken)).GetValueOrDefault(zeile.Id)?.FirstOrDefault(entry => entry.Art == BankVorschlagArt.NeueBuchung);
            var neu = NeueBuchungAusBank.Vorbereiten(
                zeile,
                vorschlag,
                new NeueBuchungWahl(eingabe.GeschaeftspartnerId, eingabe.KategorieId, eingabe.Steuerschluessel, eingabe.Belegnummer, null),
                daten.Partner,
                await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken),
                await context.Set<Vorlage>().AsNoTracking().ToListAsync(cancellationToken));
            if (!neu.Vollstaendig)
            {
                return new BankResult<BankbewegungView>(null, BankFailure.Invalid, [.. neu.Fehlt.Select(FehlendesFeld)], []);
            }

            var eingereicht = await vorschlaege.ProposeAsync(
                new VorschlaegeEinreichen(Herkunft.Bank, Kuerzen($"Bank {konto.Label}", Buchung.UrheberMaxLength), [new VorschlagEingabe(neu.Eingabe.ToData())]),
                cancellationToken);
            if (!eingereicht.Succeeded)
            {
                return BankResult<BankbewegungView>.Refused(eingereicht.Fehler.FirstOrDefault()?.Result ?? BuchungResult.Invalid(eingereicht.Errors, []));
            }

            var bewegung = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == zeile.Id, cancellationToken);
            await AufraeumenAsync(bewegung, daten, cancellationToken);
            var vorschlagId = eingereicht.Ids[0];
            context.Add(Bankzuordnung.Create(Guid.CreateVersion7(), mandantId, bewegung.Id, vorschlagId, null, zeile.Betrag, false, null, null, durch));
            bewegung.InDenEingang(vorschlagId, durch);
            if (eingabe.Merken && neu.Eingabe.GeschaeftspartnerId is { } partnerId)
            {
                var kategorie = neu.Eingabe.Positionen?.FirstOrDefault()?.KategorieId;
                await LernenAsync(mandantId, bewegung.Teile, regel => regel.LernePartner(partnerId, kategorie, neu.Eingabe.Art, durch), (merkmal, wert) => Bankregel.FuerPartner(Guid.CreateVersion7(), mandantId, merkmal, wert, partnerId, kategorie, neu.Eingabe.Art, durch), cancellationToken);
            }

            await context.SaveChangesAsync(cancellationToken);
            return null;
        }, cancellationToken);
    }

    public async Task<BankResult<BankbewegungView>> BuchungErfassenAsync(Guid bewegungId, BankBuchungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        if (eingabe.Buchung is not { } buchung)
        {
            return BankResult<BankbewegungView>.Invalid([new FieldError("buchung", FieldErrorCode.Required)]);
        }

        var durch = BuchungChecks.Confirm(actors, time);
        return await SchrittAsync(bewegungId, eingabe.Version, async (zeile, daten) =>
        {
            // Paid with this line: its day, through the bank, its amount.
            var data = buchung with { Zahlungsdatum = zeile.Buchungsdatum, Zahlungsweg = Zahlungsweg.Bank, Herkunft = Herkunft.Bank };
            var brutto = (data.Positionen ?? []).Sum(position => position?.Brutto ?? 0m);
            var erwartet = data.Art == BuchungArt.Einnahme ? zeile.Betrag : -zeile.Betrag;
            if (data.Art is not null && (data.Positionen ?? []).Count > 0 && brutto != erwartet)
            {
                return BankResult<BankbewegungView>.Invalid([new FieldError("positionen", FieldErrorCode.Inconsistent)]);
            }

            var erfasst = await buchungen.CreateAsync(data, cancellationToken);
            if (erfasst.Value is not { } neu)
            {
                return BankResult<BankbewegungView>.Refused(erfasst);
            }

            context.ChangeTracker.Clear();
            var bewegung = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == zeile.Id, cancellationToken);
            await AufraeumenAsync(bewegung, daten, cancellationToken);
            context.Add(Bankzuordnung.Create(Guid.CreateVersion7(), mandantId, bewegung.Id, neu.Id, null, zeile.Betrag, false, null, null, durch));
            bewegung.Zuordnen(durch);
            if (eingabe.Merken)
            {
                var kategorie = neu.Positionen.FirstOrDefault()?.KategorieId;
                await LernenAsync(mandantId, bewegung.Teile, regel => regel.LernePartner(neu.GeschaeftspartnerId, kategorie, neu.Art, durch), (merkmal, wert) => Bankregel.FuerPartner(Guid.CreateVersion7(), mandantId, merkmal, wert, neu.GeschaeftspartnerId, kategorie, neu.Art, durch), cancellationToken);
            }

            await context.SaveChangesAsync(cancellationToken);
            return null;
        }, cancellationToken);
    }

    public async Task<BankResult<BankbewegungView>> KeinGeschaeftsfallAsync(Guid bewegungId, KeinGeschaeftsfallEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var check = new Checker().Defined("grund", eingabe.Grund).Optional("notiz", eingabe.Notiz, Bankbewegung.NotizMaxLength);
        if (eingabe.Grund == KeinGeschaeftsfallGrund.Rueckbuchung)
        {
            check.Add("grund", FieldErrorCode.InvalidValue);
        }

        if (check.Errors.Count > 0)
        {
            return BankResult<BankbewegungView>.Invalid(check.Errors);
        }

        var durch = BuchungChecks.Confirm(actors, time);
        return await SchrittAsync(bewegungId, eingabe.Version, async (zeile, daten) =>
        {
            var grund = eingabe.Grund!.Value;
            if (eingabe.Merken && Bankregel.MerkmalVon(zeile.Teile) is null)
            {
                return BankResult<BankbewegungView>.Invalid([new FieldError("merken", FieldErrorCode.InvalidValue)]);
            }

            var bewegung = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == zeile.Id, cancellationToken);
            await AufraeumenAsync(bewegung, daten, cancellationToken);
            bewegung.KeinGeschaeftsfall(grund, eingabe.Notiz, durch);
            if (eingabe.Merken)
            {
                await LernenAsync(mandantId, bewegung.Teile, regel => regel.LerneKeinenGeschaeftsfall(grund, durch), (merkmal, wert) => Bankregel.FuerKeinenGeschaeftsfall(Guid.CreateVersion7(), mandantId, merkmal, wert, grund, durch), cancellationToken);
            }

            await context.SaveChangesAsync(cancellationToken);
            return null;
        }, cancellationToken);
    }

    public async Task<BankResult<BankbewegungView>> RueckbuchungAsync(Guid bewegungId, RueckbuchungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        if (eingabe.GegenzeileId is not { } gegenId)
        {
            return BankResult<BankbewegungView>.Invalid([new FieldError("gegenzeileId", FieldErrorCode.Required)]);
        }

        var durch = BuchungChecks.Confirm(actors, time);
        return await SchrittAsync(bewegungId, eingabe.Version, async (zeile, daten) =>
        {
            var gegen = daten.Zeilen.FirstOrDefault(entry => entry.Id == gegenId);
            if (gegen is null || gegen.Id == zeile.Id || gegen.Betrag != -zeile.Betrag)
            {
                return BankResult<BankbewegungView>.Invalid([new FieldError("gegenzeileId", FieldErrorCode.UnknownReference)]);
            }

            if (gegen.RueckbuchungZuId is not null)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.FalscherStand);
            }

            // What cleared the earlier line goes first – its payment through the books, its Vorschlag from the Eingang.
            if (daten.Stand(gegen) != BankbewegungStand.Offen && await ZuruecknehmenInnenAsync(gegen, daten, cancellationToken) is { } fehler)
            {
                return fehler;
            }

            context.ChangeTracker.Clear();
            var bewegung = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == zeile.Id, cancellationToken);
            var gegenzeile = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == gegen.Id, cancellationToken);
            await AufraeumenAsync(bewegung, daten, cancellationToken);
            if (gegenzeile.Stand != BankbewegungStand.Offen)
            {
                await AufraeumenAsync(gegenzeile, daten, cancellationToken);
                if (gegenzeile.Stand != BankbewegungStand.Offen)
                {
                    gegenzeile.Oeffnen();
                }
            }

            bewegung.AlsRueckbuchung(gegenzeile, durch);
            gegenzeile.AlsRueckbuchung(bewegung, durch);
            await context.SaveChangesAsync(cancellationToken);
            return null;
        }, cancellationToken, gegenId);
    }

    public async Task<BankResult<BankbewegungView>> ZuruecknehmenAsync(Guid bewegungId, int? version, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        if (version is not { } expected)
        {
            return BankResult<BankbewegungView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        var kontoId = await context.Set<Bankbewegung>().AsNoTracking().Where(zeile => zeile.Id == bewegungId).Select(zeile => (Guid?)zeile.BankkontoId).SingleOrDefaultAsync(cancellationToken);
        if (kontoId is not { } konto)
        {
            return BankResult<BankbewegungView>.Failed(BankFailure.NotFound);
        }

        var fehler = await InTransaktionAsync(mandantId, [konto], async () =>
        {
            var daten = await BankDaten.LesenAsync(context, konto, [bewegungId], cancellationToken);
            var zeile = daten.Zeilen.Single(entry => entry.Id == bewegungId);
            if (zeile.Version != expected)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.Stale);
            }

            if (zeile.Stand == BankbewegungStand.Offen)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.FalscherStand);
            }

            if (await ZuruecknehmenInnenAsync(zeile, daten, cancellationToken) is { } problem)
            {
                return problem;
            }

            context.ChangeTracker.Clear();
            var bewegung = await context.Set<Bankbewegung>().SingleAsync(entry => entry.Id == zeile.Id, cancellationToken);
            var gegenId = bewegung.RueckbuchungZuId;
            await AufraeumenAsync(bewegung, daten, cancellationToken);
            if (gegenId is { } id && await context.Set<Bankbewegung>().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken) is { } gegen && gegen.RueckbuchungZuId == bewegung.Id)
            {
                // A returned payment is two lines that name each other: both open again.
                gegen.Oeffnen();
            }

            if (bewegung.Stand != BankbewegungStand.Offen)
            {
                bewegung.Oeffnen();
            }

            await context.SaveChangesAsync(cancellationToken);
            return null;
        }, cancellationToken);
        return fehler ?? BankResult<BankbewegungView>.Ok((await AnsichtAsync(bewegungId, konto, cancellationToken))!);
    }

    public async Task<BankResult<BankregelView>> RegelLoeschenAsync(Guid regelId, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var regel = await context.Set<Bankregel>().SingleOrDefaultAsync(entry => entry.Id == regelId, cancellationToken);
        if (regel is null)
        {
            return BankResult<BankregelView>.Failed(BankFailure.NotFound);
        }

        if (version is not { } expected)
        {
            return BankResult<BankregelView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        if (expected != regel.Version)
        {
            return BankResult<BankregelView>.Failed(BankFailure.Stale);
        }

        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(entry => entry.Id, entry => entry.Name, cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(entry => entry.Id, entry => entry.Name, cancellationToken);
        var ansicht = Regelansicht(regel, partner, kategorien, await NamenAsync([regel.GelerntVon], cancellationToken));
        context.Entry(regel).Property(entry => entry.Version).OriginalValue = expected;
        context.Remove(regel);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BankResult<BankregelView>.Failed(BankFailure.Stale);
        }

        return BankResult<BankregelView>.Ok(ansicht);
    }

    // --- Steps: the frame -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The frame of a step on one line: under the lock of its account, in one transaction, only on an open line of the version
    /// read. <paramref name="schritt"/> returns what refused it, or null; the answer is then the line as it is now.
    /// </summary>
    private async Task<BankResult<BankbewegungView>> SchrittAsync(Guid bewegungId, int? version, Func<Bankbewegung, BankDaten, Task<BankResult<BankbewegungView>?>> schritt, CancellationToken cancellationToken, Guid? auch = null)
    {
        var mandantId = MandantId;
        if (version is not { } expected)
        {
            return BankResult<BankbewegungView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        var kontoId = await context.Set<Bankbewegung>().AsNoTracking().Where(zeile => zeile.Id == bewegungId).Select(zeile => (Guid?)zeile.BankkontoId).SingleOrDefaultAsync(cancellationToken);
        if (kontoId is not { } konto)
        {
            return BankResult<BankbewegungView>.Failed(BankFailure.NotFound);
        }

        var fehler = await InTransaktionAsync(mandantId, [konto], async () =>
        {
            var daten = await BankDaten.LesenAsync(context, konto, auch is { } weitere ? [bewegungId, weitere] : [bewegungId], cancellationToken);
            var zeile = daten.Zeilen.Single(entry => entry.Id == bewegungId);
            if (zeile.Version != expected)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.Stale);
            }

            return daten.Stand(zeile) != BankbewegungStand.Offen
                ? BankResult<BankbewegungView>.Failed(BankFailure.FalscherStand)
                : await schritt(zeile, daten);
        }, cancellationToken);
        return fehler ?? BankResult<BankbewegungView>.Ok((await AnsichtAsync(bewegungId, konto, cancellationToken))!);
    }

    /// <summary>
    /// Runs <paramref name="schritt"/> in one transaction under the locks of <paramref name="kontoIds"/> (in a fixed order),
    /// committing only when it returns null. A line changed meanwhile, or a lock not granted in time, is a stale step.
    /// </summary>
    private async Task<BankResult<T>?> InTransaktionAsync<T>(Guid mandantId, IReadOnlyList<Guid> kontoIds, Func<Task<BankResult<T>?>> schritt, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                context.ChangeTracker.Clear();
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                foreach (var kontoId in kontoIds)
                {
                    if (!await SperrenAsync(mandantId, kontoId, cancellationToken))
                    {
                        return BankResult<T>.Failed(BankFailure.Stale);
                    }
                }

                var ergebnis = await schritt();
                if (ergebnis is null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return ergebnis;
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            return BankResult<T>.Failed(BankFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return BankResult<T>.Failed(BankFailure.Stale);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Takes back what cleared a line: each payment an assignment recorded, through the books (refused while reported or
    /// festgeschrieben), a Vorschlag still waiting in the Eingang. Assignments and the line's state are left to the caller.
    /// Refused when a later line completed the payment of one of its Buchungen: that one goes back first.
    /// </summary>
    private async Task<BankResult<BankbewegungView>?> ZuruecknehmenInnenAsync(Bankbewegung zeile, BankDaten daten, CancellationToken cancellationToken)
    {
        var stand = daten.Stand(zeile);
        if (zeile.Stand == BankbewegungStand.ImEingang && zeile.VorschlagBuchungId is { } vorschlagId)
        {
            if (stand == BankbewegungStand.Zugeordnet)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.Bestaetigt);
            }

            if (stand == BankbewegungStand.ImEingang && daten.Buchungen.TryGetValue(vorschlagId, out var vorschlag))
            {
                var abgelehnt = await vorschlaege.RejectAsync([new VorschlagVersion(vorschlagId, vorschlag.Version)], cancellationToken);
                if (!abgelehnt.Succeeded)
                {
                    return BankResult<BankbewegungView>.Refused(abgelehnt.Problems[0].Result);
                }
            }

            return null;
        }

        var eigene = daten.ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? [];
        foreach (var zuordnung in eigene.Where(entry => daten.Buchungen.ContainsKey(entry.BuchungId)))
        {
            var spaeter = (daten.ZuordnungenJeBuchung.GetValueOrDefault(zuordnung.BuchungId) ?? [])
                .Any(andere => andere.BankbewegungId != zeile.Id && andere.ZahlungGesetzt);
            if (spaeter)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.FalscherStand);
            }
        }

        foreach (var zuordnung in eigene.Where(entry => entry.ZahlungGesetzt && daten.Buchungen.ContainsKey(entry.BuchungId)))
        {
            var buchung = daten.Buchungen[zuordnung.BuchungId];
            if (buchung.Status is BuchungStatus.Gemeldet or BuchungStatus.Festgeschrieben)
            {
                return BankResult<BankbewegungView>.Failed(BankFailure.Gemeldet);
            }

            BankProblem? fehler;
            if (zuordnung.RechnungId is { } rechnungId)
            {
                var rechnung = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking().Where(entry => entry.Id == rechnungId).Select(entry => new { entry.Version }).SingleOrDefaultAsync(cancellationToken);
                var antwort = rechnung is null ? null : await rechnungen.ZahlungZuruecknehmenAsync(rechnungId, rechnung.Version, cancellationToken);
                fehler = antwort is { Value: null } ? RechnungProblem(antwort) : null;
            }
            else
            {
                fehler = await BuchungBezahlenAsync(zuordnung.BuchungId, zuordnung.VorherZahlungsdatum, zuordnung.VorherZahlungsweg ?? Zahlungsweg.Bank, cancellationToken);
            }

            if (fehler is not null)
            {
                return new BankResult<BankbewegungView>(null, fehler.Failure, fehler.Errors, [], fehler.Buchung, fehler.Rechnung);
            }
        }

        return null;
    }

    /// <summary>
    /// Removes what still hangs on a line whose clearing is gone (its Vorschlag rejected, its Buchungen deleted) or is taken
    /// back now: its assignments, and its state back to open.
    /// </summary>
    private async Task AufraeumenAsync(Bankbewegung bewegung, BankDaten daten, CancellationToken cancellationToken)
    {
        var alte = await context.Set<Bankzuordnung>().Where(zuordnung => zuordnung.BankbewegungId == bewegung.Id).ToListAsync(cancellationToken);
        context.RemoveRange(alte);
        if (bewegung.Stand != BankbewegungStand.Offen && (daten.Verwaist(bewegung) || alte.Count > 0 || bewegung.Stand == BankbewegungStand.KeinGeschaeftsfall))
        {
            bewegung.Oeffnen();
        }
    }

    /// <summary>
    /// Records or takes back the payment of a Buchung through <see cref="IBuchungService.UpdateAsync"/>: the Buchung as it is,
    /// with the new day and way of payment, based on the version read now.
    /// </summary>
    private async Task<BankProblem?> BuchungBezahlenAsync(Guid buchungId, DateOnly? tag, Zahlungsweg weg, CancellationToken cancellationToken)
    {
        var stored = await context.Set<Buchung>().AsNoTracking().SingleOrDefaultAsync(buchung => buchung.Id == buchungId, cancellationToken);
        if (stored is null)
        {
            return new BankProblem(Guid.Empty, BankFailure.NotFound, [], null, null);
        }

        var data = stored.ToData();
        var eingabe = new BuchungEingabe(data.Art, data.GeschaeftspartnerId, data.Belegnummer, data.Belegdatum, data.Leistungsdatum, tag, weg, data.TechnischeAnlageId, data.Begruendung, data.Positionen, Version: stored.Version);
        var ergebnis = await buchungen.UpdateAsync(buchungId, eingabe, cancellationToken);
        return ergebnis.Value is null ? new BankProblem(Guid.Empty, BankFailure.Buchung, [], ergebnis, null) : null;
    }

    /// <summary>Confirms the payment of an invoice on the day of the line, through the invoices (which record it on their Buchung).</summary>
    private async Task<BankProblem?> RechnungBezahlenAsync(RechnungKurz rechnung, DateOnly tag, CancellationToken cancellationToken)
    {
        var antwort = await rechnungen.ZahlungAsync(rechnung.Id, new ZahlungEingabe(tag, Zahlungsweg.Bank, rechnung.Version), cancellationToken);
        return antwort.Value is null ? RechnungProblem(antwort) : null;
    }

    private static BankProblem RechnungProblem(RechnungResult<RechnungView> antwort) =>
        antwort.Failure == RechnungFailure.Buchung && antwort.Buchung is { } buchung
            ? new BankProblem(Guid.Empty, BankFailure.Buchung, [], buchung, null)
            : new BankProblem(Guid.Empty, BankFailure.Rechnung, antwort.Errors, null, antwort.Failure?.ToString());

    /// <summary>Learns from a step: the rule for the line's feature is created or replaced. A line without feature teaches nothing.</summary>
    private async Task LernenAsync(Guid mandantId, BankzeileTeile teile, Action<Bankregel> aendern, Func<BankregelMerkmal, string, Bankregel> neu, CancellationToken cancellationToken)
    {
        _ = mandantId;
        if (Bankregel.MerkmalVon(teile) is not { } merkmal)
        {
            return;
        }

        var bestehend = await context.Set<Bankregel>().SingleOrDefaultAsync(regel => regel.Merkmal == merkmal.Merkmal && regel.Wert == merkmal.Wert, cancellationToken);
        if (bestehend is not null)
        {
            aendern(bestehend);
        }
        else
        {
            context.Add(neu(merkmal.Merkmal, merkmal.Wert));
        }
    }

    /// <summary>Takes the lock on the lines of one account, held until the transaction ends.</summary>
    private async Task<bool> SperrenAsync(Guid mandantId, Guid kontoId, CancellationToken cancellationToken)
    {
        var resource = string.Create(CultureInfo.InvariantCulture, $"bank/{mandantId:N}/{kontoId:N}");
        var granted = await context.Database.SqlQuery<int>($"""
            DECLARE @granted int;
            EXEC @granted = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {SperreWartezeitMs};
            SELECT @granted AS Value;
            """).ToListAsync(cancellationToken);
        return granted.Single() >= 0;
    }

    // --- Reading a file -------------------------------------------------------------------------------------------------------

    /// <summary>The file as read; <see cref="KontoGenannt"/>: it names its account (the PDF in its head, the CSV in its name).</summary>
    private sealed record Gelesen(Bankauszug? Auszug, string Pruefsumme, BankResult<BankauszugVorschau>? Fehler, bool KontoGenannt = false);

    /// <summary>
    /// Reads the file once, at most <see cref="BankauszugDatei.MaxBytes"/>: its kind by content, its lines by the reader of
    /// that kind, and the IBAN it names (the PDF in its head, the CSV only in the name the bank gives it) against the account.
    /// </summary>
    private static async Task<Gelesen> LesenAsync(BankDatei datei, Bankkonto konto, CancellationToken cancellationToken)
    {
        using var puffer = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await datei.Inhalt.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (puffer.Length + read > BankauszugDatei.MaxBytes)
            {
                return new Gelesen(null, string.Empty, BankResult<BankauszugVorschau>.Failed(BankFailure.ZuGross));
            }

            puffer.Write(buffer, 0, read);
        }

        var inhalt = puffer.ToArray();
        var pruefsumme = Convert.ToHexStringLower(SHA256.HashData(inhalt));
        var art = BankauszugDatei.Art(inhalt.AsSpan(0, Math.Min(inhalt.Length, 16)));
        if (art is null)
        {
            return new Gelesen(null, pruefsumme, BankResult<BankauszugVorschau>.Unlesbar([new BankauszugFehler(inhalt.Length == 0 ? LesefehlerGrund.Leer : LesefehlerGrund.KeinText)]));
        }

        Bankauszug auszug;
        if (art == BankauszugArt.Pdf)
        {
            var seiten = PdfTextschicht.Lesen(inhalt, cancellationToken, out var zuGross);
            auszug = seiten is null
                ? Bankauszug.Abgelehnt(BankauszugArt.Pdf, [new BankauszugFehler(zuGross ? LesefehlerGrund.PdfZuGross : LesefehlerGrund.KeineTextschicht)])
                : ElbaPdf.Lesen(seiten);
        }
        else
        {
            auszug = ElbaCsv.Lesen(inhalt);
        }

        if (!auszug.Gelesen)
        {
            return new Gelesen(null, pruefsumme, BankResult<BankauszugVorschau>.Unlesbar(auszug.Fehler));
        }

        var dateiIban = auszug.Iban ?? BankauszugDatei.IbanAusDateiname(datei.Dateiname);
        if (!BankauszugDatei.PasstZumKonto(dateiIban, konto.Iban))
        {
            return new Gelesen(null, pruefsumme, new BankResult<BankauszugVorschau>(null, BankFailure.AnderesKonto, [], [], DateiIbanEnde: BankauszugDatei.Ende(dateiIban!)));
        }

        return new Gelesen(auszug, pruefsumme, null, dateiIban is not null);
    }

    private sealed record Gespeichert(List<GespeicherteBankzeile> Zeilen, Dictionary<Guid, BankbewegungStand> Staende);

    /// <summary>The stored lines of the account on the days of the file: only they can be a line of it, exactly or possibly.</summary>
    private async Task<Gespeichert> GespeichertAsync(Guid kontoId, Bankauszug auszug, CancellationToken cancellationToken)
    {
        var von = auszug.Von!.Value;
        var bis = auszug.Bis!.Value;
        var zeilen = await context.Set<Bankbewegung>().AsNoTracking()
            .Where(zeile => zeile.BankkontoId == kontoId && zeile.Buchungsdatum >= von && zeile.Buchungsdatum <= bis)
            .Select(zeile => new { zeile.Id, zeile.Fingerabdruck, zeile.Buchungsdatum, zeile.Betrag, zeile.Text, zeile.Stand })
            .ToListAsync(cancellationToken);
        return new Gespeichert(
            [.. zeilen.Select(zeile => new GespeicherteBankzeile(zeile.Id, zeile.Fingerabdruck, zeile.Buchungsdatum, zeile.Betrag, zeile.Text))],
            zeilen.ToDictionary(zeile => zeile.Id, zeile => zeile.Stand));
    }

    // --- Views ----------------------------------------------------------------------------------------------------------------

    private async Task<BankbewegungView?> AnsichtAsync(Guid bewegungId, Guid kontoId, CancellationToken cancellationToken) =>
        (await AnsichtenAsync(kontoId, new HashSet<Guid> { bewegungId }, cancellationToken)).SingleOrDefault();

    private async Task<List<BankbewegungView>> AnsichtenAsync(Guid kontoId, IReadOnlySet<Guid> ids, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        var daten = await BankDaten.LesenAsync(context, kontoId, ids, cancellationToken);
        var zeilen = daten.Zeilen.Where(zeile => ids.Contains(zeile.Id)).ToList();
        var offen = zeilen.Where(zeile => daten.Stand(zeile) == BankbewegungStand.Offen).ToList();
        return await AnsichtenAsync(zeilen, daten, await VorschlaegeAsync(offen, daten, cancellationToken), cancellationToken);
    }

    /// <summary>The proposals of every proposer for the open lines, merged per line, best first.</summary>
    private async Task<Dictionary<Guid, IReadOnlyList<BankVorschlag>>> VorschlaegeAsync(IReadOnlyList<Bankbewegung> offen, BankDaten daten, CancellationToken cancellationToken)
    {
        var ergebnis = new Dictionary<Guid, IReadOnlyList<BankVorschlag>>();
        if (offen.Count == 0)
        {
            return ergebnis;
        }

        var grundlagen = daten.Grundlagen();
        var zeilen = offen.Select(BankDaten.Abgleichzeile).ToList();
        var gesammelt = new Dictionary<Guid, List<BankVorschlag>>();
        foreach (var geber in vorschlaggeber)
        {
            foreach (var (id, liste) in await geber.VorschlagenAsync(zeilen, grundlagen, cancellationToken))
            {
                if (!gesammelt.TryGetValue(id, out var bisher))
                {
                    gesammelt[id] = bisher = [];
                }

                bisher.AddRange(liste);
            }
        }

        foreach (var (id, liste) in gesammelt)
        {
            ergebnis[id] = [.. liste.OrderByDescending(vorschlag => vorschlag.Punkte)];
        }

        return ergebnis;
    }

    private async Task<List<BankbewegungView>> AnsichtenAsync(IReadOnlyList<Bankbewegung> zeilen, BankDaten daten, IReadOnlyDictionary<Guid, IReadOnlyList<BankVorschlag>> vorschlaegeJeZeile, CancellationToken cancellationToken)
    {
        var partnerNamen = daten.Partner.ToDictionary(partner => partner.Id, partner => partner.Name);
        var namen = await NamenAsync([.. zeilen.Where(zeile => zeile.GeklaertVon is not null).Select(zeile => zeile.GeklaertVon!.Value).Distinct()], cancellationToken);
        var brauchtStamm = vorschlaegeJeZeile.Values.Any(liste => liste.Any(vorschlag => vorschlag.Art == BankVorschlagArt.NeueBuchung));
        var kategorien = brauchtStamm ? await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken) : [];
        var vorlagen = brauchtStamm ? await context.Set<Vorlage>().AsNoTracking().ToListAsync(cancellationToken) : [];
        var zeilenNachId = daten.Zeilen.ToDictionary(zeile => zeile.Id);
        var quelle = vorschlaggeber.FirstOrDefault()?.Quelle ?? RegelVorschlaggeber.Name;

        return
        [
            .. zeilen.Select(zeile =>
            {
                var stand = daten.Stand(zeile);
                var zuordnungen = (daten.ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? [])
                    .Select(zuordnung =>
                    {
                        var buchung = daten.Buchungen.GetValueOrDefault(zuordnung.BuchungId);
                        return new BankZuordnungView(
                            zuordnung.BuchungId,
                            zuordnung.Betrag,
                            buchung?.Belegnummer,
                            buchung is null ? null : partnerNamen.GetValueOrDefault(buchung.PartnerId),
                            buchung?.Belegdatum,
                            buchung?.Art,
                            buchung?.Status,
                            buchung is null,
                            zuordnung.RechnungId,
                            zuordnung.ZahlungGesetzt);
                    })
                    .ToList();
                var vorschlaegeView = stand == BankbewegungStand.Offen
                    ? (vorschlaegeJeZeile.GetValueOrDefault(zeile.Id) ?? [])
                        .Select(vorschlag => Vorschlagsansicht(vorschlag, zeile, daten, partnerNamen, zeilenNachId, kategorien, vorlagen, quelle))
                        .ToList()
                    : [];
                var (zuruecknehmbar, hinweis) = Ruecknahme(zeile, stand, daten);
                var abweichung = daten.Abweichung(zeile);
                return new BankbewegungView(
                    zeile.Id,
                    zeile.BankkontoId,
                    zeile.Buchungsdatum,
                    zeile.Valuta,
                    zeile.Betrag,
                    zeile.Text,
                    new BankzeileTeileView(zeile.Gegenpartei, zeile.GegenIban, zeile.GegenBic, zeile.Zahlungsreferenz, zeile.Verwendungszweck, zeile.Auftraggeberreferenz, zeile.Mandat, zeile.CreditorId, zeile.Vorspann),
                    stand,
                    zeile.Grund,
                    zeile.Notiz,
                    zuordnungen,
                    zeile.VorschlagBuchungId,
                    zeile.RueckbuchungZuId,
                    vorschlaegeView,
                    zuruecknehmbar,
                    abweichung ?? hinweis,
                    stand == BankbewegungStand.Offen ? null : zeile.GeklaertAm,
                    stand == BankbewegungStand.Offen || zeile.GeklaertVon is null ? null : namen.GetValueOrDefault(zeile.GeklaertVon.Value),
                    zeile.Version,
                    abweichung is not null);
            }),
        ];
    }

    /// <summary>Whether the step that cleared the line can be taken back now, and if not, why – in a sentence.</summary>
    private static (bool Zuruecknehmbar, string? Hinweis) Ruecknahme(Bankbewegung zeile, BankbewegungStand stand, BankDaten daten)
    {
        if (daten.Verwaist(zeile))
        {
            return (false, zeile.Stand == BankbewegungStand.ImEingang
                ? "Der Vorschlag aus dieser Zeile wurde im Eingang abgelehnt; die Zeile ist wieder offen."
                : "Die zugeordnete Buchung gibt es nicht mehr; die Zeile ist wieder offen.");
        }

        switch (stand)
        {
            case BankbewegungStand.Offen:
                return (false, null);
            case BankbewegungStand.ImEingang:
                return (true, "Der Vorschlag wartet im Eingang. Zurücknehmen lehnt ihn ab.");
            case BankbewegungStand.KeinGeschaeftsfall:
                return (true, null);
        }

        if (zeile.Stand == BankbewegungStand.ImEingang)
        {
            return (false, "Der Vorschlag aus dieser Zeile ist im Eingang bestätigt worden. Die Buchung wird in der Buchungsliste geändert oder gelöscht.");
        }

        var eigene = daten.ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? [];
        foreach (var zuordnung in eigene)
        {
            if (!daten.Buchungen.TryGetValue(zuordnung.BuchungId, out var buchung))
            {
                continue;
            }

            if (zuordnung.ZahlungGesetzt && buchung.Status is BuchungStatus.Gemeldet or BuchungStatus.Festgeschrieben)
            {
                return (false, buchung.Status == BuchungStatus.Festgeschrieben
                    ? $"Die Zahlung von {buchung.Belegnummer} ist festgeschrieben und bleibt stehen."
                    : $"Die Zahlung von {buchung.Belegnummer} ist gemeldet und bleibt stehen. Korrigiert wird mit einem Storno.");
            }

            if ((daten.ZuordnungenJeBuchung.GetValueOrDefault(buchung.Id) ?? []).Any(andere => andere.BankbewegungId != zeile.Id && andere.ZahlungGesetzt))
            {
                return (false, $"Eine andere Zeile hat die Zahlung von {buchung.Belegnummer} vervollständigt; zuerst jene zurücknehmen.");
            }
        }

        // A Buchung entered for this very line: taking back lets go of the line, the Buchung stays.
        var erfasst = eigene.Select(zuordnung => daten.Buchungen.GetValueOrDefault(zuordnung.BuchungId))
            .FirstOrDefault(buchung => buchung is { Herkunft: Herkunft.Bank } && buchung.Zahlungsdatum == zeile.Buchungsdatum && eigene.Any(zuordnung => zuordnung.BuchungId == buchung.Id && !zuordnung.ZahlungGesetzt));
        return erfasst is null
            ? (true, null)
            : (true, $"Zurücknehmen löst nur die Zuordnung. Die Buchung {erfasst.Belegnummer} bleibt stehen und ist weiter bezahlt; gelöscht oder storniert wird sie in der Buchungsliste.");
    }

    private BankVorschlagView Vorschlagsansicht(
        BankVorschlag vorschlag,
        Bankbewegung zeile,
        BankDaten daten,
        Dictionary<Guid, string> partnerNamen,
        Dictionary<Guid, Bankbewegung> zeilen,
        IReadOnlyList<Kategorie> kategorien,
        IReadOnlyList<Vorlage> vorlagen,
        string quelle)
    {
        var posten = vorschlag.Posten.Where(entry => daten.Buchungen.ContainsKey(entry.BuchungId)).Select(entry => Posten(daten, entry.BuchungId, entry.Betrag, zeile, partnerNamen)).ToList();
        var gegen = vorschlag.RueckbuchungZuId is { } gegenId && zeilen.TryGetValue(gegenId, out var gegenzeile)
            ? new BankVorhandeneZeile(gegenzeile.Id, gegenzeile.Buchungsdatum, gegenzeile.Betrag, gegenzeile.Text, daten.Stand(gegenzeile))
            : null;
        var neu = vorschlag.Art == BankVorschlagArt.NeueBuchung
            ? NeueBuchungAusBank.Vorbereiten(zeile, vorschlag, NeueBuchungWahl.Keine, daten.Partner, kategorien, vorlagen)
            : null;
        return new BankVorschlagView(
            vorschlag.Art,
            quelle,
            vorschlag.Punkte,
            vorschlag.Eindeutig,
            posten,
            [.. vorschlag.Gruende.Select(BankTexte.Begruendung)],
            vorschlag.RueckbuchungZuId,
            gegen,
            vorschlag.Grund,
            neu);
    }

    /// <summary>A Buchung of a proposal or a search, with the sentence of what assigning would do to its payment.</summary>
    private static BankVorschlagPosten Posten(BankDaten daten, Guid buchungId, decimal betrag, Bankbewegung? zeile, Dictionary<Guid, string> partnerNamen)
    {
        var buchung = daten.Buchungen[buchungId];
        var rechnung = daten.Rechnungen.GetValueOrDefault(buchungId);
        var offen = BankDaten.Erwartet(buchung) - daten.Zugeordnet(buchungId);
        string? hinweis = null;
        if (zeile is not null)
        {
            hinweis = Math.Abs(betrag) < Math.Abs(offen)
                ? $"Teilzahlung: {BankTexte.Betrag(Math.Abs(betrag))} von offen {BankTexte.Betrag(Math.Abs(offen))}; bezahlt ist die Buchung erst, wenn alles da ist."
                : buchung.Zahlungsdatum is null
                    ? $"Wird bezahlt am {BankTexte.Datum(zeile.Buchungsdatum)} über die Bank{(rechnung is null ? string.Empty : $" (bei der Rechnung {rechnung.Nummer})")}."
                    : buchung.Zahlungsdatum == zeile.Buchungsdatum
                        ? "Schon mit diesem Tag bezahlt; nur die Bankzeile kommt dazu."
                        : $"Laut Buchung bezahlt am {BankTexte.Datum(buchung.Zahlungsdatum.Value)}; der Tag bleibt, außer er wird ausdrücklich übernommen.";
        }

        return new BankVorschlagPosten(
            buchung.Id,
            betrag,
            buchung.Belegnummer,
            partnerNamen.GetValueOrDefault(buchung.PartnerId) ?? string.Empty,
            buchung.Art,
            buchung.Belegdatum,
            buchung.Zahlungsdatum,
            buchung.Zahlungsweg,
            buchung.Brutto,
            offen,
            rechnung?.Id,
            rechnung?.Nummer,
            hinweis);
    }

    private static BankregelView Regelansicht(Bankregel regel, Dictionary<Guid, string> partner, Dictionary<Guid, string> kategorien, Dictionary<Guid, string> namen) =>
        new(
            regel.Id,
            regel.Merkmal,
            regel.Wert,
            regel.Ergebnis,
            regel.GeschaeftspartnerId,
            regel.GeschaeftspartnerId is { } partnerId ? partner.GetValueOrDefault(partnerId) : null,
            regel.KategorieId,
            regel.KategorieId is { } kategorieId ? kategorien.GetValueOrDefault(kategorieId) : null,
            regel.Art,
            regel.Grund,
            regel.GelerntAm,
            namen.GetValueOrDefault(regel.GelerntVon),
            regel.Version);

    private static FieldError FehlendesFeld(string fehlt) => fehlt switch
    {
        "Geschäftspartner" => new FieldError("geschaeftspartnerId", FieldErrorCode.Required),
        "Kategorie" => new FieldError("kategorieId", FieldErrorCode.Required),
        "Steuerschlüssel" => new FieldError("steuerschluessel", FieldErrorCode.Required),
        _ => new FieldError("steuerschluessel", FieldErrorCode.NoRegelwerk),
    };

    private static string Kuerzen(string text, int maxLength) => text.Length <= maxLength ? text : text[..maxLength];

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);
}
