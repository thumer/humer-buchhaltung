using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Jahresabschluss;

/// <remarks>
/// <para>
/// The checklist is composed from the services that own each figure, as the start page does: the Buchungsliste of the year
/// (<see cref="IBuchungService.ListAsync"/>, Buchungen without Beleg and unpaid ones), the UVA of the year
/// (<see cref="IUvaService.ListAsync"/>), the Belegprüfung (<see cref="IBelegService"/>), the asset register
/// (<see cref="IAnlagenverzeichnisService"/>); Vorschläge, trips and Eigenverbrauch are counted here by their rules.
/// </para>
/// <para>
/// Closing reads the state again, compares it with the one the person saw, festschreibt the Buchungen of the year
/// (<see cref="AbgeschlossenesJahr.FestgeschriebenMit"/>) and records the closing, in one save. A second closing at the same moment is refused by the unique index; a Buchung changed meanwhile by its version.
/// </para>
/// </remarks>
internal sealed class JahresabschlussService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    IBuchungService buchungen,
    IUvaService uva,
    IBelegService belege,
    IAnlagenverzeichnisService anlagen,
    Application.Pruefung.IPruefungService pruefung) : IJahresabschlussService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<JahresabschlussStand?> GetAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        return jahr is < 2000 or > 2100 ? null : (await LageAsync(jahr, tracked: false, cancellationToken)).Stand;
    }

    public Task<bool> IstAbgeschlossenAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        return Jahresabschluesse.IstAbgeschlossenAsync(context, jahr, cancellationToken);
    }

    public async Task<int?> AbschliessbaresVorjahrAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var vorjahr = BuchungenQuery.Today(time).Year - 1;
        if (await Jahresabschluesse.IstAbgeschlossenAsync(context, vorjahr, cancellationToken) || !await HatBuchungenAsync(vorjahr, cancellationToken))
        {
            return null;
        }

        return (await LageAsync(vorjahr, tracked: false, cancellationToken)).Stand is { Abschliessbar: true } ? vorjahr : null;
    }

    public async Task<JahresabschlussResult> AbschliessenAsync(int jahr, JahresabschlussEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var check = new Checker().Year("jahr", jahr).Optional("notiz", eingabe.Notiz, Limits.Note);
        if (eingabe.Bestaetigt != true)
        {
            check.Add("bestaetigt", FieldErrorCode.Required);
        }

        if (string.IsNullOrWhiteSpace(eingabe.Stand))
        {
            check.Add("stand", FieldErrorCode.Required);
        }

        if (check.Errors.Count > 0)
        {
            return JahresabschlussResult.Invalid(check.Errors);
        }

        var confirmation = Confirm();
        var refused = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => AbschliessenInTransaktionAsync(mandantId, jahr, eingabe, confirmation, cancellationToken));
        context.ChangeTracker.Clear();
        return refused ?? JahresabschlussResult.Ok((await GetAsync(jahr, cancellationToken))!);
    }

    /// <summary>
    /// Reads the state again, checks it, festschreibt and records the closing in one save (one transaction); returns the
    /// refusal, or null when it is stored. The Buchungen are read tracked with their version: one changed since makes the
    /// save fail as stale, a second closing fails on the unique index. No long locking transaction around the checklist,
    /// which reads half the books and would deadlock with other work.
    /// </summary>
    private async Task<JahresabschlussResult?> AbschliessenInTransaktionAsync(Guid mandantId, int jahr, JahresabschlussEingabe eingabe, Confirmation confirmation, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        var lage = await LageAsync(jahr, tracked: true, cancellationToken);
        var stand = lage.Stand;
        if (stand.Abschluss is not null)
        {
            return JahresabschlussResult.Failed(JahresabschlussFailure.Abgeschlossen);
        }

        if (!stand.Gewinnermittlung)
        {
            return JahresabschlussResult.Failed(JahresabschlussFailure.KeineGewinnermittlung);
        }

        if (stand.Punkte.Where(punkt => punkt.Stand == PruefpunktStand.Hindert).ToList() is { Count: > 0 } hindernisse)
        {
            return JahresabschlussResult.Hindert(hindernisse);
        }

        if (!string.Equals(stand.Stand, eingabe.Stand?.Trim(), StringComparison.Ordinal))
        {
            return JahresabschlussResult.Failed(JahresabschlussFailure.Stale);
        }

        foreach (var buchung in lage.Festzuschreiben)
        {
            buchung.Festschreiben();
        }

        context.Add(AbgeschlossenesJahr.Create(Guid.CreateVersion7(), mandantId, jahr, eingabe.Notiz, lage.Festzuschreiben.Count, confirmation, stand.Heute));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return JahresabschlussResult.Failed(JahresabschlussFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Closed at the same moment elsewhere.
            return JahresabschlussResult.Failed(JahresabschlussFailure.Abgeschlossen);
        }

        return null;
    }

    /// <summary>The state of the year and, while it is open, the Buchungen closing it now would festschreiben.</summary>
    private sealed record Lage(JahresabschlussStand Stand, IReadOnlyList<Buchung> Festzuschreiben);

    private async Task<Lage> LageAsync(int jahr, bool tracked, CancellationToken cancellationToken)
    {
        var heute = BuchungenQuery.Today(time);
        var fruehestens = AbgeschlossenesJahr.FruehestensAm(jahr);
        var aufbewahren = AbgeschlossenesJahr.AufbewahrenBis(jahr);
        var abschluss = await context.Set<AbgeschlossenesJahr>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Jahr == jahr, cancellationToken);
        var gewinnermittlung = await GewinnermittlungAsync(jahr, cancellationToken);
        if (abschluss is not null || !gewinnermittlung)
        {
            var view = abschluss is null ? null : new JahresabschlussView(abschluss.AbgeschlossenAm, await NameAsync(abschluss.AbgeschlossenVon, cancellationToken), abschluss.Notiz, abschluss.Festgeschrieben);
            return new Lage(new JahresabschlussStand(jahr, heute, gewinnermittlung, fruehestens, aufbewahren, view, false, 0, 0, [], StandVon(jahr, [], [], 0)), []);
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var festzuschreiben = await FestzuschreibenAsync(jahr, perioden, tracked, cancellationToken);
        var liste = (await buchungen.ListAsync(jahr, cancellationToken))!.Buchungen;
        var unbezahlt = liste.Where(buchung => buchung.Zahlungsdatum is null && buchung.StornoVonId is null && buchung.StorniertDurch is null).ToList();
        var ohneBeleg = liste.Where(BelegPflicht.FehltBeleg).ToList();
        var uvaLage = await UvaAsync(jahr, cancellationToken);

        List<Pruefpunkt> punkte =
        [
            JahresabschlussTexte.JahrVorbei(jahr, AbgeschlossenesJahr.IstVorbei(jahr, heute)),
            JahresabschlussTexte.Eingang(jahr, await VorschlaegeImJahrAsync(jahr, perioden, cancellationToken)),
            .. uvaLage.Punkte,
            JahresabschlussTexte.Belege(jahr, await OffeneBelegeAsync(jahr, cancellationToken)),
            .. await BankAsync(jahr, cancellationToken),
            JahresabschlussTexte.OhneBeleg(jahr, ohneBeleg.Count, Brutto(ohneBeleg)),
            JahresabschlussTexte.Unbezahlt(jahr, unbezahlt.Count, Brutto(unbezahlt)),
            .. await AnlagenAsync(jahr, cancellationToken),
            .. await EigenverbrauchAsync(jahr, cancellationToken),
            await FahrtenAsync(jahr, cancellationToken),
            .. await VorjahrAsync(jahr, cancellationToken),
            .. await PruefungAsync(jahr, cancellationToken),
            JahresabschlussTexte.Jahresmappe(jahr),
        ];

        var abschliessbar = punkte.TrueForAll(punkt => punkt.Stand != PruefpunktStand.Hindert);
        var stand = new JahresabschlussStand(
            jahr,
            heute,
            gewinnermittlung,
            fruehestens,
            aufbewahren,
            null,
            abschliessbar,
            festzuschreiben.Count,
            unbezahlt.Count,
            punkte,
            StandVon(jahr, punkte, festzuschreiben, unbezahlt.Count))
        {
            UvaDifferenzen = uvaLage.Differenzen,
            UvaVergleich = uvaLage.Vergleich,
        };
        return new Lage(stand, festzuschreiben);
    }

    /// <summary>
    /// The confirmed and reported Buchungen whose closing year is this one (<see cref="AbgeschlossenesJahr.FestgeschriebenMit"/>):
    /// paid, counting in the Einnahmen-Ausgaben-Rechnung of the year, or of the year before while their UVA lies in this one. A
    /// coarse filter in the database (paid, assigned or paid within the year or the two before), the exact rule here.
    /// </summary>
    private async Task<List<Buchung>> FestzuschreibenAsync(int jahr, BuchungPerioden perioden, bool tracked, CancellationToken cancellationToken)
    {
        var von = new DateOnly(jahr - 2, 1, 1);
        var bis = new DateOnly(jahr, 12, 31);
        var set = context.Set<Buchung>();
        var kandidaten = await (tracked ? set : set.AsNoTracking())
            .Where(buchung => (buchung.Status == BuchungStatus.Geprueft || buchung.Status == BuchungStatus.Gemeldet) && buchung.Zahlungsdatum != null)
            .Where(buchung => (buchung.EaJahr != null && buchung.EaJahr >= jahr - 2 && buchung.EaJahr <= jahr)
                || (buchung.EaJahr == null && buchung.Zahlungsdatum >= von && buchung.Zahlungsdatum <= bis))
            .ToListAsync(cancellationToken);
        return
        [
            .. kandidaten
                .Where(buchung => JahresabschlussRegel.FestgeschriebenMit(buchung, perioden) == jahr)
                .OrderBy(buchung => buchung.Id),
        ];
    }

    /// <summary>Vorschläge that would count in the year once confirmed, by their payment or their period.</summary>
    private async Task<int> VorschlaegeImJahrAsync(int jahr, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        var vorschlaege = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Status == BuchungStatus.Vorschlag)
            .ToListAsync(cancellationToken);
        return vorschlaege.Count(buchung => JahresabschlussRegel.Jahre(buchung, perioden).Contains(jahr));
    }

    /// <summary>
    /// The UVA of the year: each period reported (those before the books of the application were filed outside) hinders until
    /// done; a reported period whose books differ from the report is a note with the differences (never a hindrance – the
    /// Buchungen stay changeable until the year is closed, a Berichtigung or the annual declaration settles it). Nothing for a
    /// Mandant without UVA in the year.
    /// </summary>
    private async Task<UvaPruefung> UvaAsync(int jahr, CancellationToken cancellationToken)
    {
        var liste = await uva.ListAsync(jahr, cancellationToken);
        var zeitraeume = liste?.Zeitraeume ?? [];
        if (zeitraeume.Count == 0)
        {
            return new UvaPruefung([], [], null);
        }

        var offen = zeitraeume.Where(zeitraum => zeitraum.Status == UvaZeitraumStatus.Offen && !zeitraum.VorDerAnwendung).ToList();
        var abweichend = zeitraeume.Where(zeitraum => zeitraum.Status != UvaZeitraumStatus.Offen && zeitraum.Abweichung).ToList();
        List<JahresabschlussUvaDifferenz> differenzen =
        [
            .. abweichend
                .Where(zeitraum => zeitraum.Gemeldet is not null && zeitraum.Ergebnis is not null)
                .Select(zeitraum => new JahresabschlussUvaDifferenz(
                    zeitraum.Kennung,
                    zeitraum.Bezeichnung,
                    Signed(zeitraum.Gemeldet!.Ergebnis),
                    Signed(zeitraum.Ergebnis!),
                    zeitraum.Differenz ?? Signed(zeitraum.Ergebnis!) - Signed(zeitraum.Gemeldet!.Ergebnis))),
        ];
        List<Pruefpunkt> punkte = [];
        if (offen.Count > 0)
        {
            punkte.Add(JahresabschlussTexte.UvaNichtGemeldet(jahr, [.. offen.Select(zeitraum => zeitraum.Bezeichnung)], offen[0].Kennung));
        }

        if (abweichend.Count > 0)
        {
            punkte.Add(JahresabschlussTexte.UvaAbweichung([.. abweichend.Select(zeitraum => zeitraum.Bezeichnung)], abweichend[0].Kennung, differenzen.Sum(differenz => differenz.Differenz)));
        }

        return new UvaPruefung(punkte.Count > 0 ? punkte : [JahresabschlussTexte.UvaGemeldet(jahr)], differenzen, liste?.Vergleich);

        static decimal Signed(UvaErgebnisView ergebnis) => ergebnis.Art == UvaErgebnisArt.Guthaben ? -ergebnis.Betrag : ergebnis.Betrag;
    }

    /// <summary>The points of the UVA for the checklist, the reported periods that differ, and the year as reported against the books.</summary>
    private sealed record UvaPruefung(List<Pruefpunkt> Punkte, IReadOnlyList<JahresabschlussUvaDifferenz> Differenzen, UvaVergleichView? Vergleich);

    /// <summary>Belege waiting for the Belegprüfung that came in up to the end of the year (a day in Austria).</summary>
    private async Task<int> OffeneBelegeAsync(int jahr, CancellationToken cancellationToken)
    {
        var offen = await belege.ListAsync(BelegFilter.Offen, null, IBelegService.MaxListSize, cancellationToken);
        return offen.Count(beleg => BuchungenQuery.InAustria(beleg.EingegangenAm).Year <= jahr);
    }

    /// <summary>
    /// The bank lines dated in the year that are still open, by the rules of the bank statements (<c>BankStaende</c>, as
    /// <see cref="Application.Bank.IBankService.WartendAsync"/> counts them); nothing for a Mandant without imported lines.
    /// </summary>
    private async Task<List<Pruefpunkt>> BankAsync(int jahr, CancellationToken cancellationToken)
    {
        if (!await context.Set<Domain.Bank.Bankbewegung>().AnyAsync(cancellationToken))
        {
            return [];
        }

        var staende = await Bank.BankStaende.LesenAsync(context, null, cancellationToken);
        return [JahresabschlussTexte.Bank(jahr, staende.Count(zeile => zeile.Buchungsdatum.Year == jahr && zeile.Stand == Domain.Bank.BankbewegungStand.Offen))];
    }

    private async Task<List<Pruefpunkt>> AnlagenAsync(int jahr, CancellationToken cancellationToken)
    {
        if ((await anlagen.GetVerzeichnisAsync(jahr, cancellationToken)).Value is not { } verzeichnis)
        {
            return [];
        }

        return [JahresabschlussTexte.Anlagen(jahr, verzeichnis.Zeilen.Count, verzeichnis.Summen.Abschreibung, verzeichnis.Zeilen.Count(zeile => zeile.Abweichung))];
    }

    /// <summary>
    /// The Eigenverbrauch of each Standort taken over for the year; nothing for a Mandant without Standort (the same rule as
    /// the menu).
    /// </summary>
    private async Task<List<Pruefpunkt>> EigenverbrauchAsync(int jahr, CancellationToken cancellationToken)
    {
        var standorte = await context.Set<Standort>().AsNoTracking().Select(standort => standort.Id).ToListAsync(cancellationToken);
        if (standorte.Count == 0)
        {
            return [];
        }

        var uebernommen = await context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .Where(entry => entry.Jahr == jahr && entry.UebernommenAm != null)
            .Select(entry => entry.StandortId)
            .ToListAsync(cancellationToken);
        return [JahresabschlussTexte.Eigenverbrauch(jahr, standorte.Count(id => !uebernommen.Contains(id)), standorte.Count)];
    }

    private async Task<Pruefpunkt> FahrtenAsync(int jahr, CancellationToken cancellationToken)
    {
        var von = new DateOnly(jahr, 1, 1);
        var bis = new DateOnly(jahr, 12, 31);
        var fahrten = await context.Set<Fahrt>().AsNoTracking().CountAsync(fahrt => fahrt.Datum >= von && fahrt.Datum <= bis, cancellationToken);
        var uebernommen = await context.Set<FahrtenJahresuebernahme>().AsNoTracking().AnyAsync(entry => entry.Jahr == jahr, cancellationToken);
        return JahresabschlussTexte.Fahrten(jahr, fahrten, uebernommen);
    }

    /// <summary>
    /// The Prüflauf of the year (<see cref="Application.Pruefung.IPruefungService.StandAsync"/>), counted now: open errors and
    /// hints to look at are a hint, never a hindrance – the person decides whether they matter. Plain hints are left out.
    /// </summary>
    private async Task<List<Pruefpunkt>> PruefungAsync(int jahr, CancellationToken cancellationToken) =>
        (await pruefung.StandAsync(jahr, null, cancellationToken)).Value is { } stand
            ? [JahresabschlussTexte.Pruefung(jahr, stand.Zahlen.Fehler, stand.Zahlen.BitteAnsehen)]
            : [];

    /// <summary>The year before, when it has Buchungen and is not closed: a hint, never a hindrance (see docs/JAHRESABSCHLUSS.md).</summary>
    private async Task<List<Pruefpunkt>> VorjahrAsync(int jahr, CancellationToken cancellationToken) =>
        await HatBuchungenAsync(jahr - 1, cancellationToken) && !await Jahresabschluesse.IstAbgeschlossenAsync(context, jahr - 1, cancellationToken)
            ? [JahresabschlussTexte.VorjahrOffen(jahr - 1)]
            : [];

    /// <summary>Whether a confirmed Buchung counts in the Einnahmen-Ausgaben-Rechnung of the year.</summary>
    private Task<bool> HatBuchungenAsync(int jahr, CancellationToken cancellationToken)
    {
        var von = new DateOnly(jahr, 1, 1);
        var bis = new DateOnly(jahr, 12, 31);
        return context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
            .AnyAsync(buchung => buchung.EaJahr == jahr || (buchung.EaJahr == null && buchung.Zahlungsdatum >= von && buchung.Zahlungsdatum <= bis), cancellationToken);
    }

    /// <summary>
    /// The rule of the menu (<c>src/app/bereiche.ts</c>): a Steuerprofil in force during the year with a Gewinnermittlung;
    /// without any Steuerprofil every Mandant but a Privatperson.
    /// </summary>
    private async Task<bool> GewinnermittlungAsync(int jahr, CancellationToken cancellationToken)
    {
        var profile = await context.Set<Steuerprofil>().AsNoTracking().ToListAsync(cancellationToken);
        if (profile.Count == 0)
        {
            return await context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == MandantId).Select(mandant => mandant.Type).SingleAsync(cancellationToken) != MandantType.Privatperson;
        }

        var beginn = new DateOnly(jahr, 1, 1);
        var ende = new DateOnly(jahr, 12, 31);
        var bisher = profile.Where(profil => profil.ValidFrom <= beginn).MaxBy(profil => profil.ValidFrom);
        return profile.Where(profil => profil.ValidFrom > beginn && profil.ValidFrom <= ende).Append(bisher).OfType<Steuerprofil>()
            .Any(profil => profil.Gewinnermittlung != Gewinnermittlung.Keine);
    }

    /// <summary>The gross amounts of the Positionen added up, as the start page adds up the Buchungen without Beleg.</summary>
    private static decimal Brutto(IEnumerable<BuchungView> liste) =>
        liste.SelectMany(buchung => buchung.Positionen).Sum(position => position.Brutto);

    /// <summary>
    /// A short fingerprint of everything the person decides on: the checklist with its figures and exactly which Buchungen, in
    /// which version, would be festgeschrieben. Closing is refused when it differs from the one the person saw.
    /// </summary>
    private static string StandVon(int jahr, IEnumerable<Pruefpunkt> punkte, IEnumerable<Buchung> festzuschreiben, int bleibenOffen)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{jahr};{bleibenOffen}");
        foreach (var punkt in punkte)
        {
            text.Append(CultureInfo.InvariantCulture, $";{punkt.Art}:{punkt.Stand}:{punkt.Anzahl}:{punkt.Betrag}:{punkt.Zeitraum}");
        }

        foreach (var buchung in festzuschreiben)
        {
            text.Append(CultureInfo.InvariantCulture, $";{buchung.Id:N}:{buchung.Version}");
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }

    private Task<string?> NameAsync(Guid userId, CancellationToken cancellationToken) =>
        context.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => (string?)user.DisplayName).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The signed-in person closes the year: no closing without a person.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A year is closed by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }
}
