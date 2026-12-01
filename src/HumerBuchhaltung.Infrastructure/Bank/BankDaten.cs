using HumerBuchhaltung.Application.Bank;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>What the bank pages read of a Buchung: enough to propose, show and check it, without its positions' details.</summary>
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
    int Version);

/// <summary>The invoice of a Buchung, for its due day and for confirming its payment there.</summary>
internal sealed record RechnungKurz(Guid Id, Guid BuchungId, string? Nummer, RechnungStatus Status, DateOnly? FaelligAm, DateOnly? BezahltAm, int Version);

/// <summary>
/// One read of what the bank pages need of the open Mandant: the lines (of one account or all), their assignments, the
/// Buchungen they point to or could pay, the invoices of those, the partners and the learned rules. Read without tracking;
/// steps load what they change again.
/// </summary>
internal sealed class BankDaten
{
    /// <summary>How far back a Buchung can still be paid by a line: a year and a bit.</summary>
    private const int TageZurueck = 430;

    private BankDaten(
        List<Bankbewegung> zeilen,
        List<Bankzuordnung> zuordnungen,
        Dictionary<Guid, BuchungKurz> buchungen,
        Dictionary<Guid, RechnungKurz> rechnungen,
        List<Geschaeftspartner> partner,
        List<Bankregel> regeln)
    {
        Zeilen = zeilen;
        Zuordnungen = zuordnungen;
        Buchungen = buchungen;
        Rechnungen = rechnungen;
        Partner = partner;
        Regeln = regeln;
        ZuordnungenJeZeile = zuordnungen.GroupBy(zuordnung => zuordnung.BankbewegungId).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.ToList());
        ZuordnungenJeBuchung = zuordnungen.GroupBy(zuordnung => zuordnung.BuchungId).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.ToList());
    }

    public List<Bankbewegung> Zeilen { get; }

    public List<Bankzuordnung> Zuordnungen { get; }

    public Dictionary<Guid, BuchungKurz> Buchungen { get; }

    /// <summary>By the Buchung of the invoice.</summary>
    public Dictionary<Guid, RechnungKurz> Rechnungen { get; }

    public List<Geschaeftspartner> Partner { get; }

    public List<Bankregel> Regeln { get; }

    public Dictionary<Guid, List<Bankzuordnung>> ZuordnungenJeZeile { get; }

    public Dictionary<Guid, List<Bankzuordnung>> ZuordnungenJeBuchung { get; }

    /// <summary>
    /// Reads everything for the lines of <paramref name="bankkontoId"/> (all accounts without it). The Buchungen are those the
    /// lines point to and every confirmed one from about a year before the oldest line on, which a line could pay.
    /// </summary>
    public static async Task<BankDaten> LesenAsync(AppDbContext context, Guid? bankkontoId, CancellationToken cancellationToken)
    {
        var zeilenAbfrage = context.Set<Bankbewegung>().AsNoTracking();
        if (bankkontoId is { } konto)
        {
            zeilenAbfrage = zeilenAbfrage.Where(zeile => zeile.BankkontoId == konto);
        }

        var zeilen = await zeilenAbfrage.OrderByDescending(zeile => zeile.Buchungsdatum).ThenByDescending(zeile => zeile.Id).ToListAsync(cancellationToken);

        // Assignments of every account: a Buchung paid by lines of two accounts counts as paid by both.
        var zuordnungen = await context.Set<Bankzuordnung>().AsNoTracking().ToListAsync(cancellationToken);
        var ab = zeilen.Count == 0 ? DateOnly.MaxValue : zeilen.Min(zeile => zeile.Buchungsdatum).AddDays(-TageZurueck);
        var genannt = zuordnungen.Select(zuordnung => zuordnung.BuchungId).Concat(zeilen.Where(zeile => zeile.VorschlagBuchungId is not null).Select(zeile => zeile.VorschlagBuchungId!.Value)).Distinct().ToList();
        var buchungen = await BuchungenAsync(context, ab, genannt, cancellationToken);
        var rechnungen = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(rechnung => rechnung.BuchungId != null)
            .Select(rechnung => new RechnungKurz(rechnung.Id, rechnung.BuchungId!.Value, rechnung.Nummer, rechnung.Status, rechnung.FaelligAm, rechnung.BezahltAm, rechnung.Version))
            .ToListAsync(cancellationToken);
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking().ToListAsync(cancellationToken);
        var regeln = await context.Set<Bankregel>().AsNoTracking().ToListAsync(cancellationToken);
        return new BankDaten(
            zeilen,
            zuordnungen,
            buchungen,
            rechnungen.GroupBy(rechnung => rechnung.BuchungId).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.First()),
            partner,
            regeln);
    }

    /// <summary>Confirmed Buchungen from <paramref name="ab"/> on (by Belegdatum or payment), and those named, with their gross amount.</summary>
    public static async Task<Dictionary<Guid, BuchungKurz>> BuchungenAsync(AppDbContext context, DateOnly ab, IReadOnlyCollection<Guid> genannt, CancellationToken cancellationToken)
    {
        var liste = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => genannt.Contains(buchung.Id)
                || (buchung.Status != BuchungStatus.Vorschlag && (buchung.Belegdatum >= ab || buchung.Zahlungsdatum >= ab || buchung.Zahlungsdatum == null)))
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
            })
            .ToListAsync(cancellationToken);
        var ids = liste.Select(buchung => buchung.Id).ToList();
        var storniert = (await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value))
                .Select(storno => storno.StornoVonId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();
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
                storniert.Contains(buchung.Id),
                buchung.Version));
    }

    /// <summary>
    /// Where a line stands now: a Vorschlag confirmed in the Eingang makes it assigned; one rejected there, or Buchungen that
    /// are all gone, make it open again.
    /// </summary>
    public BankbewegungStand Stand(Bankbewegung zeile)
    {
        switch (zeile.Stand)
        {
            case BankbewegungStand.ImEingang when zeile.VorschlagBuchungId is { } vorschlag:
                return Buchungen.TryGetValue(vorschlag, out var buchung)
                    ? buchung.Status == BuchungStatus.Vorschlag ? BankbewegungStand.ImEingang : BankbewegungStand.Zugeordnet
                    : BankbewegungStand.Offen;
            case BankbewegungStand.Zugeordnet:
                var eigene = ZuordnungenJeZeile.GetValueOrDefault(zeile.Id) ?? [];
                return eigene.Any(zuordnung => Buchungen.ContainsKey(zuordnung.BuchungId)) ? BankbewegungStand.Zugeordnet : BankbewegungStand.Offen;
            default:
                return zeile.Stand;
        }
    }

    /// <summary>A line stored as cleared that counts as open again, because what cleared it is gone.</summary>
    public bool Verwaist(Bankbewegung zeile) => zeile.Stand != BankbewegungStand.Offen && Stand(zeile) == BankbewegungStand.Offen;

    /// <summary>What lines brought to a Buchung so far, with the sign of the account; only lines whose assignment counts.</summary>
    public decimal Zugeordnet(Guid buchungId) =>
        (ZuordnungenJeBuchung.GetValueOrDefault(buchungId) ?? []).Sum(zuordnung => zuordnung.Betrag);

    /// <summary>The full amount of a Buchung as it shows on the account.</summary>
    public static decimal Erwartet(BuchungKurz buchung) => buchung.Art == BuchungArt.Einnahme ? buchung.Brutto : -buchung.Brutto;

    /// <summary>
    /// Whether a line could pay the Buchung: confirmed; paid through the bank already (whatever else happened to it since), or
    /// unpaid with a way of payment that can become the bank – then neither a Storno nor cancelled nor reported, and an
    /// invoice still open. A Buchung paid in cash, from private money or by withdrawal is never one (C-15).
    /// </summary>
    public bool KannBezahltWerden(BuchungKurz buchung)
    {
        if (buchung.Status == BuchungStatus.Vorschlag || buchung.Brutto == 0m)
        {
            return false;
        }

        if (buchung.Zahlungsdatum is not null)
        {
            return buchung.Zahlungsweg == Zahlungsweg.Bank;
        }

        if (buchung.Zahlungsweg == Zahlungsweg.Entnahme || buchung.IstStorno || buchung.Storniert || buchung.Status != BuchungStatus.Geprueft)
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

    public static AbgleichZeile Abgleichzeile(Bankbewegung zeile) => new(zeile.Id, zeile.Buchungsdatum, zeile.Betrag, zeile.Text, zeile.Teile);

    public BankVorschlagGrundlagen Grundlagen() =>
        new(
            Abgleichbuchungen(),
            Abgleichpartner(),
            Regeln,
            [.. Zeilen.Select(Abgleichzeile)],
            Zeilen.Where(zeile => zeile.Stand == BankbewegungStand.KeinGeschaeftsfall && zeile.RueckbuchungZuId is not null).Select(zeile => zeile.Id).ToHashSet());
}
