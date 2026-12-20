using HumerBuchhaltung.Application.Bank;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>
/// What the bank pages read of a Buchung: enough to propose, show and check it, without its positions' details.
/// <see cref="StornoMitBankzeile"/>: its Storno is assigned to a bank line of its own (a real refund).
/// </summary>
internal sealed record BuchungKurz(
    Guid Id,
    BuchungArt Art,
    BuchungStatus Status,
    Guid PartnerId,
    string Belegnummer,
    DateOnly Belegdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    decimal Brutto,
    bool IstStorno,
    bool Storniert,
    int Version,
    Herkunft Herkunft = Herkunft.Manuell,
    int? EaJahr = null,
    bool StornoMitBankzeile = false)
{
    /// <summary>
    /// Cancelled by a Storno that no bank line pays: the pair is gone from the books, so a line assigned to it pays nothing
    /// any more (<see cref="BankStaende.Stand"/>). A Storno with a line of its own is a refund; then both lines stay.
    /// </summary>
    public bool Aufgehoben => Storniert && !StornoMitBankzeile;

    public BuchungLage Lage => new(Status, Aufgehoben);
}

/// <summary>The invoice of a Buchung, for its due day and for confirming its payment there.</summary>
internal sealed record RechnungKurz(Guid Id, Guid BuchungId, string? Nummer, RechnungStatus Status, DateOnly? FaelligAm, DateOnly? BezahltAm, int Version);

/// <summary>
/// One read of what the bank pages need of the open Mandant: lines (all of an account, or those asked for with the lines of
/// the 60 days before them, among which a returned payment finds its partner), their assignments and those of the Buchungen
/// read, the Buchungen the lines point to or could pay, the invoices of those, the partners and the learned rules. Read
/// without tracking; a step on several lines writes its changes into it (<see cref="Fortschreiben"/>) instead of reading again.
/// </summary>
internal sealed class BankDaten
{
    /// <summary>How far back a Buchung can still be paid by a line: a year and a bit.</summary>
    private const int TageZurueck = 430;

    /// <summary>How far back a returned payment finds the line it reverses (<see cref="Bankabgleich.Rueckbuchungen"/>).</summary>
    private const int TageUmfeld = 60;

    private readonly Dictionary<Guid, DateOnly> _zeilenTage;

    /// <summary>The bank that keeps each account, by the account, as the master data name it.</summary>
    private readonly Dictionary<Guid, string?> _banken;

    private BankDaten(
        List<Bankbewegung> zeilen,
        List<Bankzuordnung> zuordnungen,
        Dictionary<Guid, BuchungKurz> buchungen,
        Dictionary<Guid, RechnungKurz> rechnungen,
        List<Geschaeftspartner> partner,
        List<Bankregel> regeln,
        Dictionary<Guid, DateOnly> zeilenTage,
        IReadOnlySet<int> abgeschlossen,
        Dictionary<Guid, string?>? banken = null)
    {
        Zeilen = zeilen;
        Zuordnungen = zuordnungen;
        Buchungen = buchungen;
        Rechnungen = rechnungen;
        Partner = partner;
        Regeln = regeln;
        _zeilenTage = zeilenTage;
        _banken = banken ?? [];
        Abgeschlossen = abgeschlossen;
        ZuordnungenJeZeile = [];
        ZuordnungenJeBuchung = [];
        Ordnen();
    }

    /// <summary>The years a person closed (<see cref="Jahresabschluss.Jahresabschluesse"/>).</summary>
    public IReadOnlySet<int> Abgeschlossen { get; }

    public List<Bankbewegung> Zeilen { get; }

    public List<Bankzuordnung> Zuordnungen { get; }

    public Dictionary<Guid, BuchungKurz> Buchungen { get; }

    /// <summary>By the Buchung of the invoice.</summary>
    public Dictionary<Guid, RechnungKurz> Rechnungen { get; }

    public List<Geschaeftspartner> Partner { get; }

    public List<Bankregel> Regeln { get; }

    public Dictionary<Guid, List<Bankzuordnung>> ZuordnungenJeZeile { get; private set; }

    public Dictionary<Guid, List<Bankzuordnung>> ZuordnungenJeBuchung { get; private set; }

    /// <summary>
    /// Reads what the lines of <paramref name="bankkontoId"/> need (every account without it): all of its lines, or only
    /// <paramref name="nurZeilen"/> and the lines of the 60 days before them. The Buchungen are those the lines point to and
    /// every confirmed one from about a year before the oldest line still to be cleared on.
    /// </summary>
    public static async Task<BankDaten> LesenAsync(AppDbContext context, Guid? bankkontoId, IReadOnlyCollection<Guid>? nurZeilen, CancellationToken cancellationToken)
    {
        var abfrage = context.Set<Bankbewegung>().AsNoTracking();
        if (bankkontoId is { } konto)
        {
            abfrage = abfrage.Where(zeile => zeile.BankkontoId == konto);
        }

        List<Bankbewegung> zeilen;
        if (nurZeilen is null)
        {
            zeilen = await abfrage.ToListAsync(cancellationToken);
        }
        else
        {
            var ids = nurZeilen.Distinct().ToList();
            var gewaehlt = await abfrage.Where(zeile => ids.Contains(zeile.Id)).ToListAsync(cancellationToken);
            zeilen = gewaehlt;
            if (gewaehlt.Count > 0)
            {
                var konten = gewaehlt.Select(zeile => zeile.BankkontoId).Distinct().ToList();
                var von = gewaehlt.Min(zeile => zeile.Buchungsdatum).AddDays(-TageUmfeld);
                var bis = gewaehlt.Max(zeile => zeile.Buchungsdatum);
                var umfeld = await context.Set<Bankbewegung>().AsNoTracking()
                    .Where(zeile => konten.Contains(zeile.BankkontoId) && zeile.Buchungsdatum >= von && zeile.Buchungsdatum <= bis && !ids.Contains(zeile.Id))
                    .ToListAsync(cancellationToken);
                zeilen = [.. gewaehlt, .. umfeld];
            }
        }

        zeilen = [.. zeilen.OrderByDescending(zeile => zeile.Buchungsdatum).ThenByDescending(zeile => zeile.Id)];
        var zeilenIds = zeilen.Select(zeile => zeile.Id).ToList();
        var eigene = await context.Set<Bankzuordnung>().AsNoTracking().Where(zuordnung => zeilenIds.Contains(zuordnung.BankbewegungId)).ToListAsync(cancellationToken);

        var genannt = eigene.Select(zuordnung => zuordnung.BuchungId)
            .Concat(zeilen.Where(zeile => zeile.VorschlagBuchungId is not null).Select(zeile => zeile.VorschlagBuchungId!.Value))
            .Distinct()
            .ToList();
        var buchungen = await BuchungenAsync(context, DateOnly.MaxValue, genannt, cancellationToken);

        // Candidates from a year before the oldest line that may still be ungeklärt (a line cleared long ago needs none): stored
        // so, waiting in the Eingang, or cleared by Buchungen that are gone or cancelled since.
        var eigeneJeZeile = eigene.ToLookup(zuordnung => zuordnung.BankbewegungId, zuordnung => zuordnung.BuchungId);
        var offen = zeilen.Where(zeile => zeile.Stand == BankbewegungStand.ImEingang
                || BankStaende.Stand(zeile.Stand, zeile.VorschlagBuchungId, eigeneJeZeile[zeile.Id], id => buchungen.TryGetValue(id, out var buchung) ? buchung.Lage : null) == BankbewegungStand.Offen)
            .ToList();
        if (offen.Count > 0)
        {
            var ab = offen.Min(zeile => zeile.Buchungsdatum).AddDays(-TageZurueck);
            foreach (var (id, buchung) in await BuchungenAsync(context, ab, [], cancellationToken))
            {
                buchungen.TryAdd(id, buchung);
            }
        }

        // What lines of any account brought to these Buchungen: a Buchung paid by lines of two accounts counts as paid by both.
        var buchungIds = buchungen.Keys.ToList();
        var bekannt = eigene.Select(zuordnung => zuordnung.Id).ToHashSet();
        var weitere = await context.Set<Bankzuordnung>().AsNoTracking().Where(zuordnung => buchungIds.Contains(zuordnung.BuchungId)).ToListAsync(cancellationToken);
        var zuordnungen = eigene.Concat(weitere.Where(zuordnung => !bekannt.Contains(zuordnung.Id))).ToList();

        // The days of the lines those assignments come from, also of other accounts (a part paid from another account).
        var fehlend = zuordnungen.Select(zuordnung => zuordnung.BankbewegungId).Distinct().Where(id => !zeilenIds.Contains(id)).ToList();
        var zeilenTage = zeilen.ToDictionary(zeile => zeile.Id, zeile => zeile.Buchungsdatum);
        foreach (var tag in await context.Set<Bankbewegung>().AsNoTracking().Where(zeile => fehlend.Contains(zeile.Id)).Select(zeile => new { zeile.Id, zeile.Buchungsdatum }).ToListAsync(cancellationToken))
        {
            zeilenTage[tag.Id] = tag.Buchungsdatum;
        }

        var rechnungen = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(rechnung => rechnung.BuchungId != null && buchungIds.Contains(rechnung.BuchungId.Value))
            .Select(rechnung => new RechnungKurz(rechnung.Id, rechnung.BuchungId!.Value, rechnung.Nummer, rechnung.Status, rechnung.FaelligAm, rechnung.BezahltAm, rechnung.Version))
            .ToListAsync(cancellationToken);
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToListAsync(cancellationToken);
        var regeln = await context.Set<Bankregel>().AsNoTracking().ToListAsync(cancellationToken);
        var banken = await context.Set<Bankkonto>().AsNoTracking().ToDictionaryAsync(entry => entry.Id, entry => entry.BankName, cancellationToken);
        return new BankDaten(
            zeilen,
            zuordnungen,
            buchungen,
            rechnungen.GroupBy(rechnung => rechnung.BuchungId).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.First()),
            partner,
            regeln,
            zeilenTage,
            await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken),
            banken);
    }

    /// <summary>
    /// Reads the lines that belong to <paramref name="buchungIds"/> – assigned to one of them, or stored as gone to the Eingang
    /// as one of them – with what <see cref="Stand"/> and <see cref="Ruecknahme"/> need of them: every assignment of those
    /// lines, the Buchungen these name and every assignment of those Buchungen. No candidates, invoices, partners or rules:
    /// what is read here serves no proposal. A constant number of queries for any number of Buchungen; just one when no line
    /// belongs to them.
    /// </summary>
    public static async Task<BankDaten> FuerBuchungenAsync(AppDbContext context, IReadOnlyCollection<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var ids = buchungIds.Distinct().ToList();
        var zeilen = ids.Count == 0
            ? []
            : await context.Set<Bankbewegung>().AsNoTracking()
                .Where(zeile => context.Set<Bankzuordnung>().Any(zuordnung => zuordnung.BankbewegungId == zeile.Id && ids.Contains(zuordnung.BuchungId))
                    || (zeile.Stand == BankbewegungStand.ImEingang && zeile.VorschlagBuchungId != null && ids.Contains(zeile.VorschlagBuchungId.Value)))
                .OrderByDescending(zeile => zeile.Buchungsdatum).ThenByDescending(zeile => zeile.Id)
                .ToListAsync(cancellationToken);
        if (zeilen.Count == 0)
        {
            return new BankDaten([], [], [], [], [], [], [], new HashSet<int>());
        }

        // The assignments of these lines, and those other lines brought to the same Buchungen (a part paid by another line).
        var zeilenIds = zeilen.Select(zeile => zeile.Id).ToList();
        var zuordnungen = await context.Set<Bankzuordnung>().AsNoTracking()
            .Where(zuordnung => zeilenIds.Contains(zuordnung.BankbewegungId)
                || context.Set<Bankzuordnung>().Any(eigene => zeilenIds.Contains(eigene.BankbewegungId) && eigene.BuchungId == zuordnung.BuchungId))
            .ToListAsync(cancellationToken);
        var genannt = zuordnungen.Where(zuordnung => zeilenIds.Contains(zuordnung.BankbewegungId)).Select(zuordnung => zuordnung.BuchungId)
            .Concat(zeilen.Where(zeile => zeile.VorschlagBuchungId is not null).Select(zeile => zeile.VorschlagBuchungId!.Value))
            .Distinct()
            .ToList();
        var buchungen = await BuchungenAsync(context, DateOnly.MaxValue, genannt, cancellationToken);
        return new BankDaten(
            zeilen,
            zuordnungen,
            buchungen,
            [],
            [],
            [],
            zeilen.ToDictionary(zeile => zeile.Id, zeile => zeile.Buchungsdatum),
            await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken));
    }

    /// <summary>Confirmed Buchungen from <paramref name="ab"/> on (by Belegdatum or payment, or unpaid), and those named, with their gross amount.</summary>
    public static async Task<Dictionary<Guid, BuchungKurz>> BuchungenAsync(AppDbContext context, DateOnly ab, IReadOnlyCollection<Guid> genannt, CancellationToken cancellationToken)
    {
        var mitKandidaten = ab != DateOnly.MaxValue;
        var liste = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => genannt.Contains(buchung.Id)
                || (mitKandidaten && buchung.Status != BuchungStatus.Vorschlag && (buchung.Belegdatum >= ab || buchung.Zahlungsdatum >= ab || buchung.Zahlungsdatum == null)))
            .Select(buchung => new
            {
                buchung.Id,
                buchung.Art,
                buchung.Status,
                buchung.GeschaeftspartnerId,
                buchung.Belegnummer,
                buchung.Belegdatum,
                buchung.Zahlungsdatum,
                buchung.Zahlungsweg,
                Brutto = buchung.Positionen.Sum(position => position.Brutto),
                buchung.StornoVonId,
                buchung.Version,
                buchung.Herkunft,
                buchung.EaJahr,
            })
            .ToListAsync(cancellationToken);
        var storniert = await BankStaende.StornosAsync(context, [.. liste.Select(buchung => buchung.Id)], cancellationToken);
        return liste.ToDictionary(
            buchung => buchung.Id,
            buchung => new BuchungKurz(
                buchung.Id,
                buchung.Art,
                buchung.Status,
                buchung.GeschaeftspartnerId,
                buchung.Belegnummer,
                buchung.Belegdatum,
                buchung.Zahlungsdatum,
                buchung.Zahlungsweg,
                buchung.Brutto,
                buchung.StornoVonId is not null,
                storniert.ContainsKey(buchung.Id),
                buchung.Version,
                buchung.Herkunft,
                buchung.EaJahr,
                storniert.GetValueOrDefault(buchung.Id)));
    }

    /// <summary>
    /// Where a line stands now (<see cref="BankStaende.Stand"/>): a Vorschlag confirmed in the Eingang makes it assigned;
    /// one rejected there, or Buchungen that are all gone or cancelled by a Storno without a line, make it ungeklärt again.
    /// </summary>
    public BankbewegungStand Stand(Bankbewegung zeile) =>
        BankStaende.Stand(
            zeile.Stand,
            zeile.VorschlagBuchungId,
            (ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? []).Select(zuordnung => zuordnung.BuchungId),
            id => Buchungen.TryGetValue(id, out var buchung) ? buchung.Lage : null);

    /// <summary>A line stored as cleared that counts as ungeklärt again, because what cleared it is gone.</summary>
    public bool Verwaist(Bankbewegung zeile) => zeile.Stand != BankbewegungStand.Offen && Stand(zeile) == BankbewegungStand.Offen;

    /// <summary>
    /// Whether the bank page offers to take back the step that cleared the line now, and if not, why – in a sentence. The one
    /// rule for „Zurücknehmen“; it needs the line, its assignments, the Buchungen they name and every assignment of those.
    /// </summary>
    public (bool Zuruecknehmbar, string? Hinweis) Ruecknahme(Bankbewegung zeile)
    {
        ArgumentNullException.ThrowIfNull(zeile);
        var eigene = ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? [];
        var genannt = eigene.Select(zuordnung => zuordnung.BuchungId)
            .Concat(zeile.VorschlagBuchungId is { } vorschlag ? [vorschlag] : [])
            .Distinct()
            .Select(id => Buchungen.GetValueOrDefault(id))
            .OfType<BuchungKurz>()
            .ToList();
        if (Verwaist(zeile))
        {
            if (genannt.FirstOrDefault(buchung => buchung.Aufgehoben) is { } storniert)
            {
                return (false, $"Die zugeordnete Buchung {storniert.Belegnummer} wurde storniert; die Zeile ist wieder ungeklärt und kann neu zugeordnet werden.");
            }

            return (false, zeile.Stand == BankbewegungStand.ImEingang
                ? "Der Vorschlag aus dieser Zeile wurde im Eingang abgelehnt; die Zeile ist wieder ungeklärt."
                : "Die zugeordnete Buchung gibt es nicht mehr; die Zeile ist wieder ungeklärt.");
        }

        switch (Stand(zeile))
        {
            case BankbewegungStand.Offen:
                return (false, null);
            case BankbewegungStand.ImEingang:
                return (true, "Der Vorschlag wartet im Eingang. Zurücknehmen lehnt ihn ab.");
            case BankbewegungStand.KeinGeschaeftsfall:
                return (true, null);
        }

        // A Vorschlag of this line confirmed in the Eingang: taking back lets go of the line while the Buchung may still be
        // changed; the Buchung stays as it is, paid as entered.
        if (zeile.Stand == BankbewegungStand.ImEingang && zeile.VorschlagBuchungId is { } bestaetigtId && Buchungen.TryGetValue(bestaetigtId, out var bestaetigt))
        {
            return AenderungGesperrt(bestaetigt) is { } sperre
                ? (false, $"Der Vorschlag aus dieser Zeile ist im Eingang bestätigt worden. {sperre} Die Zeile bleibt deshalb zugeordnet.")
                : (true, $"Der Vorschlag aus dieser Zeile ist im Eingang bestätigt worden. Zurücknehmen löst nur die Zuordnung: Die Buchung {bestaetigt.Belegnummer} bleibt stehen und ist weiter bezahlt; geändert oder gelöscht wird sie in der Buchungsliste.");
        }

        foreach (var zuordnung in eigene)
        {
            // A cancelled Buchung is not touched by taking back: its payment stays as the Storno mirrors it.
            if (!Buchungen.TryGetValue(zuordnung.BuchungId, out var buchung) || buchung.Storniert)
            {
                continue;
            }

            // The payment this line set stays only where the closed year keeps the Buchung; a reported one changes like any.
            if (zuordnung.ZahlungGesetzt && AenderungGesperrt(buchung) is { } gesperrt)
            {
                return (false, $"Die Zahlung von {buchung.Belegnummer} bleibt stehen: {gesperrt}");
            }

            if ((ZuordnungenJeBuchung.GetValueOrDefault(buchung.Id) ?? []).Any(andere => andere.BankbewegungId != zeile.Id && andere.ZahlungGesetzt))
            {
                return (false, $"Eine andere Zeile hat die Zahlung von {buchung.Belegnummer} vervollständigt; zuerst jene zurücknehmen.");
            }
        }

        var hinweise = new List<string>();

        // Some of several Buchungen cancelled: the line still pays the others and stays assigned as a whole.
        var aufgehoben = genannt.Where(buchung => buchung.Aufgehoben).ToList();
        if (aufgehoben.Count > 0)
        {
            hinweise.Add($"{(aufgehoben.Count == 1 ? $"Die zugeordnete Buchung {aufgehoben[0].Belegnummer} wurde" : $"Die zugeordneten Buchungen {string.Join(", ", aufgehoben.Select(buchung => buchung.Belegnummer))} wurden")} storniert; die Zeile bleibt zugeordnet, weil sie auch {string.Join(", ", genannt.Where(buchung => !buchung.Aufgehoben).Select(buchung => buchung.Belegnummer))} bezahlt. Zum neu Verteilen zurücknehmen und neu zuordnen.");
        }

        // A Buchung entered for this very line: taking back lets go of the line, the Buchung stays.
        var erfasst = eigene.Select(zuordnung => Buchungen.GetValueOrDefault(zuordnung.BuchungId))
            .FirstOrDefault(buchung => buchung is { Herkunft: Herkunft.Bank } && buchung.Zahlungsdatum == zeile.Buchungsdatum && eigene.Any(zuordnung => zuordnung.BuchungId == buchung.Id && !zuordnung.ZahlungGesetzt));
        if (erfasst is not null)
        {
            hinweise.Add($"Zurücknehmen löst nur die Zuordnung. Die Buchung {erfasst.Belegnummer} bleibt stehen und ist weiter bezahlt; geändert oder gelöscht wird sie in der Buchungsliste.");
        }

        // A Buchung paid by this line alone that kept another day: the bank line is the proof, the books say otherwise.
        foreach (var zuordnung in eigene.Where(zuordnung => !zuordnung.ZahlungGesetzt))
        {
            if (Buchungen.GetValueOrDefault(zuordnung.BuchungId) is { Zahlungsdatum: { } tag, Zahlungsweg: Zahlungsweg.Bank, Aufgehoben: false } buchung
                && tag != zeile.Buchungsdatum
                && (ZuordnungenJeBuchung.GetValueOrDefault(buchung.Id) ?? []).All(andere => andere.BankbewegungId == zeile.Id))
            {
                hinweise.Add($"Laut Buchung ist {buchung.Belegnummer} am {BankTexte.Datum(tag)} bezahlt, laut Bank am {BankTexte.Datum(zeile.Buchungsdatum)}; der Tag der Buchung bleibt.{(ZahlungstagSperre(buchung, zeile.Buchungsdatum) is { } sperre ? $" {sperre}" : string.Empty)}");
            }
        }

        return (true, hinweise.Count == 0 ? null : string.Join(" ", hinweise));
    }

    /// <summary>
    /// Why the day of payment of a Buchung paid already cannot become <paramref name="tag"/> (the day of a bank line): an
    /// invoice confirmed as paid (changed there), festgeschrieben, cancelled, or a closed year on either day. Null when it may
    /// change – also once reported; the books still check everything when it does.
    /// </summary>
    public string? ZahlungstagSperre(BuchungKurz buchung, DateOnly tag)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        if (Rechnungen.TryGetValue(buchung.Id, out var rechnung) && rechnung.Status != RechnungStatus.Ausgestellt)
        {
            return $"Die Rechnung {rechnung.Nummer} ist als bezahlt bestätigt; ihr Zahlungstag wird bei der Rechnung geändert.";
        }

        if (buchung.IstStorno || buchung.Storniert)
        {
            return $"Die Buchung {buchung.Belegnummer} ist storniert.";
        }

        return AenderungGesperrt(buchung) ?? (Abgeschlossen.Contains(tag.Year) ? $"Das Jahr {tag.Year} ist abgeschlossen." : null);
    }

    /// <summary>
    /// Why a Buchung may no longer be changed: festgeschrieben, or the year it counts in closed – the one lock
    /// (docs/AENDERN-STATT-STORNO.md). Null when it may, also once reported.
    /// </summary>
    private string? AenderungGesperrt(BuchungKurz buchung) =>
        buchung.Status switch
        {
            BuchungStatus.Festgeschrieben => $"Die Buchung {buchung.Belegnummer} ist mit ihrem Jahr festgeschrieben.",
            _ when (buchung.EaJahr ?? buchung.Zahlungsdatum?.Year ?? buchung.Belegdatum.Year) is var jahr && Abgeschlossen.Contains(jahr) => $"Das Jahr {jahr} ist abgeschlossen; korrigiert wird im offenen Jahr.",
            _ => null,
        };

    /// <summary>
    /// Why a line that counts as assigned should be looked at: its Vorschlag was confirmed in the Eingang with another amount,
    /// day or way of payment than the line has. Null when it fits.
    /// </summary>
    public string? Abweichung(Bankbewegung zeile)
    {
        if (zeile.Stand != BankbewegungStand.ImEingang || zeile.VorschlagBuchungId is not { } id || !Buchungen.TryGetValue(id, out var buchung) || buchung.Status == BuchungStatus.Vorschlag)
        {
            return null;
        }

        var teile = new List<string>();
        if (Erwartet(buchung) != zeile.Betrag)
        {
            teile.Add($"Betrag {BankTexte.Betrag(Math.Abs(buchung.Brutto))} statt {BankTexte.Betrag(Math.Abs(zeile.Betrag))}");
        }

        if (buchung.Zahlungsweg != Zahlungsweg.Bank)
        {
            teile.Add("Zahlungsweg nicht Bank");
        }
        else if (buchung.Zahlungsdatum != zeile.Buchungsdatum)
        {
            teile.Add(buchung.Zahlungsdatum is { } tag ? $"bezahlt am {BankTexte.Datum(tag)}" : "nicht bezahlt");
        }

        return teile.Count == 0 ? null : $"Bitte ansehen: Der Vorschlag wurde im Eingang verändert bestätigt ({string.Join(", ", teile)}). Die Bankzeile passt so nicht zur Buchung.";
    }

    /// <summary>What lines brought to a Buchung so far, with the sign of the account.</summary>
    public decimal Zugeordnet(Guid buchungId) =>
        (ZuordnungenJeBuchung.GetValueOrDefault(buchungId) ?? []).Sum(zuordnung => zuordnung.Betrag);

    /// <summary>The day of a line an assignment comes from, of whatever account.</summary>
    public DateOnly? Tag(Guid bewegungId) => _zeilenTage.TryGetValue(bewegungId, out var tag) ? tag : null;

    /// <summary>The full amount of a Buchung as it shows on the account.</summary>
    public static decimal Erwartet(BuchungKurz buchung) => buchung.Art == BuchungArt.Einnahme ? buchung.Brutto : -buchung.Brutto;

    /// <summary>
    /// Whether a line could pay the Buchung: confirmed; paid through the bank already (whatever else happened to it since, unless
    /// it is <see cref="BuchungKurz.Aufgehoben"/>: cancelled by a Storno that no line pays), or
    /// unpaid with a way of payment that can become the bank – then neither a Storno nor cancelled nor festgeschrieben (reported is
    /// no reason; the books refuse a payment into a closed year), and an invoice still open. A Buchung paid in cash, from private money or by withdrawal is never one (C-15).
    /// </summary>
    public bool KannBezahltWerden(BuchungKurz buchung)
    {
        if (buchung.Status == BuchungStatus.Vorschlag || buchung.Brutto == 0m)
        {
            return false;
        }

        // Cancelled by a Storno no line pays, the pair is gone from the books: its line is free for what replaces it.
        if (buchung.Zahlungsdatum is not null)
        {
            return buchung.Zahlungsweg == Zahlungsweg.Bank && !buchung.Aufgehoben;
        }

        // Reported unpaid (an invoice under Sollbesteuerung) may get its payment like any while its year is open.
        if (buchung.Zahlungsweg == Zahlungsweg.Entnahme || buchung.IstStorno || buchung.Storniert
            || buchung.Status is not (BuchungStatus.Geprueft or BuchungStatus.Gemeldet))
        {
            return false;
        }

        return !Rechnungen.TryGetValue(buchung.Id, out var rechnung) || rechnung.Status == RechnungStatus.Ausgestellt;
    }

    /// <summary>The Buchungen a line could pay, for the rules, with what is assigned to them so far.</summary>
    public List<AbgleichBuchung> Abgleichbuchungen() =>
        [
            .. Buchungen.Values
                .Where(KannBezahltWerden)
                .Select(buchung => new AbgleichBuchung(
                    buchung.Id,
                    buchung.Art,
                    buchung.PartnerId,
                    buchung.Belegnummer,
                    buchung.Belegdatum,
                    Rechnungen.GetValueOrDefault(buchung.Id)?.FaelligAm,
                    buchung.Zahlungsdatum,
                    buchung.Zahlungsweg,
                    buchung.Brutto,
                    Zugeordnet(buchung.Id)))
                .Where(buchung => buchung.Offen != 0m && Math.Sign(buchung.Offen) == Math.Sign(buchung.Erwartet)),
        ];

    public List<AbgleichPartner> Abgleichpartner() => [.. Partner.Select(partner => new AbgleichPartner(partner.Id, partner.Name, partner.Ibans))];

    /// <summary>A line as the rules see it, with the bank that keeps its account.</summary>
    public AbgleichZeile Abgleichzeile(Bankbewegung zeile) => new(zeile.Id, zeile.Buchungsdatum, zeile.Betrag, zeile.Text, zeile.Teile, _banken.GetValueOrDefault(zeile.BankkontoId));

    public BankVorschlagGrundlagen Grundlagen() =>
        new(
            Abgleichbuchungen(),
            Abgleichpartner(),
            Regeln,
            [.. Zeilen.Select(Abgleichzeile)],
            Zeilen.Where(zeile => zeile.Stand == BankbewegungStand.KeinGeschaeftsfall && zeile.RueckbuchungZuId is not null).Select(zeile => zeile.Id).ToHashSet());

    /// <summary>
    /// Writes a step on one line into what was read, so that the next line of the same step sees it: the line as now stored,
    /// its new assignments, and the payments recorded (day through the bank) on Buchungen and invoices.
    /// </summary>
    public void Fortschreiben(Bankbewegung zeile, IEnumerable<Bankzuordnung> neu, IEnumerable<(Guid BuchungId, DateOnly Tag)> bezahlt)
    {
        var index = Zeilen.FindIndex(entry => entry.Id == zeile.Id);
        if (index >= 0)
        {
            Zeilen[index] = zeile;
        }

        Zuordnungen.RemoveAll(zuordnung => zuordnung.BankbewegungId == zeile.Id);
        Zuordnungen.AddRange(neu);
        foreach (var (buchungId, tag) in bezahlt)
        {
            if (Buchungen.TryGetValue(buchungId, out var buchung))
            {
                Buchungen[buchungId] = buchung with { Zahlungsdatum = tag, Zahlungsweg = Zahlungsweg.Bank, Version = buchung.Version + 1 };
            }

            if (Rechnungen.TryGetValue(buchungId, out var rechnung))
            {
                Rechnungen[buchungId] = rechnung with { Status = RechnungStatus.Bezahlt, BezahltAm = tag, Version = rechnung.Version + 1 };
            }
        }

        Ordnen();
    }

    private void Ordnen()
    {
        ZuordnungenJeZeile = Zuordnungen.GroupBy(zuordnung => zuordnung.BankbewegungId).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.ToList());
        ZuordnungenJeBuchung = Zuordnungen.GroupBy(zuordnung => zuordnung.BuchungId).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.ToList());
    }
}
