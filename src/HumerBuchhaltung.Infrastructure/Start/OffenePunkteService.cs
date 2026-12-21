using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Sozialversicherung;
using HumerBuchhaltung.Application.Start;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Application.Vermittlung;
using HumerBuchhaltung.Application.Vorlagen;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Start;

/// <remarks>
/// Composes the answer from the services that own each figure and calculates none itself: the
/// Buchungen without Beleg are those of <see cref="IBuchungService.ListAsync"/> (the Buchungsliste) by
/// <see cref="BelegPflicht"/>, the waiting Belege those of the Belegprüfung, missing Buchungen and the
/// progress of the running period come from <see cref="IVorlagenService"/>, deadlines and the result so far
/// from <see cref="IUvaService.StandAsync"/>, which calculates only the running period, open invoices, drafts and the
/// Kleinunternehmer counter from <see cref="IRechnungService"/>, the cases waiting for an invoice from
/// <see cref="IVermittlungsfallService"/>. Only the Eingang
/// has no service of its own yet; it is read here in one query by its rule (status Vorschlag).
/// Everything runs one after the other on the context of the request, with a fixed number of queries
/// whatever the number of Buchungen.
/// </remarks>
internal sealed class OffenePunkteService(
    AppDbContext context,
    MandantScope scope,
    IBuchungService buchungen,
    IBelegService belege,
    IVorlagenService vorlagen,
    IUvaService uva,
    IRechnungService rechnungen,
    IVermittlungsfallService faelle,
    IGsvgAusnahmeService gsvgAusnahme,
    Application.Bank.IBankService bank,
    Application.Jahresabschluss.IJahresabschlussService jahresabschluss,
    Application.Veranlagung.IVeranlagungService veranlagungen,
    Application.Buchhaltung.IDoppelteService doppelte,
    Application.Postfach.IPostfachImportService postfach) : IOffenePunkteService
{
    public async Task<OffenePunkteView?> GetAsync(int jahr, CancellationToken cancellationToken)
    {
        if (scope.CurrentMandantId is null)
        {
            throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        }

        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var eingang = await EingangAsync(cancellationToken);

        // The queue of the Belegprüfung, oldest first, as that screen shows it.
        var offeneBelege = await belege.ListAsync(BelegFilter.Offen, null, IBelegService.MaxListSize, cancellationToken);
        var belegeWartend = new Wartend(offeneBelege.Count, offeneBelege.Count == 0 ? null : Tag(offeneBelege.Min(beleg => beleg.EingegangenAm)));

        var jahresliste = await buchungen.ListAsync(jahr, cancellationToken) ?? throw new InvalidOperationException("The year was checked above.");
        var ohneBelegListe = jahresliste.Buchungen.Where(BelegPflicht.FehltBeleg).ToList();
        var ohneBeleg = new OhneBeleg(ohneBelegListe.Count, ohneBelegListe.SelectMany(buchung => buchung.Positionen).Sum(position => position.Brutto));

        var fehlend = await vorlagen.ListFehlendeAsync(jahr, cancellationToken);

        var stand = await uva.StandAsync(cancellationToken);
        var heute = stand.Heute;
        List<Frist> fristen =
        [
            .. stand.Offen.Select(zeitraum => new Frist(
                FristArt.Uva,
                $"UVA {zeitraum.Bezeichnung}",
                zeitraum.FaelligAm,
                zeitraum.FaelligAm.DayNumber - heute.DayNumber,
                zeitraum.Von.Year,
                zeitraum.Kennung)),
        ];

        var laufend = heute.Year == jahr ? await LaufendAsync(stand, cancellationToken) : null;
        var offeneRechnungen = await OffeneRechnungenAsync(cancellationToken);
        var zahl = await rechnungen.EntwuerfeAsync(cancellationToken);
        var entwuerfe = new RechnungsentwuerfeStand(zahl.Anzahl, zahl.EinzigerId);
        var abrechnen = await AbrechnenAsync(cancellationToken);

        // The counter only speaks to a Kleinunternehmer: the Steuerprofil is read first, the turnovers only for one.
        var kleinunternehmer = await rechnungen.KleinunternehmerAsync(jahr, nurFuerKleinunternehmer: true, cancellationToken);

        // The GSVG exemption only for a Mandant with a period of it in the year; its figures only then.
        var gsvg = await gsvgAusnahme.GetAsync(jahr, cancellationToken) is { Ausgenommen: true } ausnahme ? ausnahme : null;

        // Bank lines to clear, from the service of the bank statements; only for a Mandant that imports statements.
        var bankzeilen = await bank.WartendAsync(cancellationToken);

        // The Arbeitnehmerveranlagung of the year before, only for a Privatperson and only while something is open.
        var veranlagung = await veranlagungen.OffenAsync(heute, cancellationToken);

        // The same business case booked twice in the year (docs/DOPPELTE.md), only while there is such a pair.
        var moeglicheDoppelte = await doppelte.AnzahlAsync(jahr, cancellationToken);

        // Payments around the turn of the year a person may assign to the other year (§ 19 EStG), only while one waits.
        var jahreswechsel = (await buchungen.JahreswechselOffenAsync(jahr, cancellationToken))?.Buchungen.Count ?? 0;

        // Attachments from a shared mailbox folder that wait for this person to name their Mandant (docs/POSTFACH.md).
        var postfachZuordnen = await postfach.ZuordnenAnzahlAsync(cancellationToken);

        return new OffenePunkteView(
            jahr,
            heute,
            eingang,
            belegeWartend,
            ohneBeleg,
            fehlend,
            fristen,
            laufend,
            offeneRechnungen,
            entwuerfe,
            abrechnen,
            kleinunternehmer,
            gsvg,
            NaechsterSchrittRegel.Bestimme(
                eingang.Anzahl,
                belegeWartend.Anzahl,
                fristen.FirstOrDefault(),
                fehlend.Count,
                ohneBeleg.Anzahl,
                offeneRechnungen.Ueberfaellig,
                abrechnen.Anzahl,
                entwuerfe.Anzahl,
                kleinunternehmer?.Stufe == KleinunternehmerStufe.Ueberschritten,
                gsvg?.Stufe,
                veranlagung),
            bankzeilen,
            await jahresabschluss.AbschliessbaresVorjahrAsync(cancellationToken),
            veranlagung,
            moeglicheDoppelte > 0 ? moeglicheDoppelte : null,
            jahreswechsel > 0 ? jahreswechsel : null,
            postfachZuordnen > 0 ? postfachZuordnen : null);
    }

    /// <summary>The open invoices as their list shows them, with the one overdue longest.</summary>
    private async Task<OffeneRechnungenStand> OffeneRechnungenAsync(CancellationToken cancellationToken)
    {
        var offen = await rechnungen.OffeneAsync(cancellationToken);
        var ueberfaellig = offen.Rechnungen.Where(rechnung => rechnung.UeberfaelligTage > 0).ToList();
        var aelteste = ueberfaellig.MaxBy(rechnung => rechnung.UeberfaelligTage);
        return new OffeneRechnungenStand(
            offen.Rechnungen.Count,
            offen.Summe,
            ueberfaellig.Count,
            offen.SummeUeberfaellig,
            aelteste is { FaelligAm: { } faellig, UeberfaelligTage: { } tage } ? new UeberfaelligeRechnung(aelteste.Id, aelteste.Nummer, faellig, tage) : null);
    }

    /// <summary>The cases with an order and a commission that nothing settles and no draft names yet.</summary>
    private async Task<AbzurechnendeFaelle> AbrechnenAsync(CancellationToken cancellationToken)
    {
        var warten = (await faelle.ListAsync(VermittlungsfallStatus.AuftragErteilt, null, ohneEntwurf: true, cancellationToken))
            .Where(fall => fall.Abrechenbar)
            .ToList();
        return new AbzurechnendeFaelle(warten.Count, warten.Sum(fall => fall.Provision!.Value), warten.Select(fall => fall.AuftraggeberId).Distinct().Count());
    }

    /// <summary>The Vorschläge waiting in the Eingang for a confirmation, whatever their year, in one query.</summary>
    private async Task<Wartend> EingangAsync(CancellationToken cancellationToken)
    {
        var wartend = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status == BuchungStatus.Vorschlag)
            .GroupBy(_ => 1)
            .Select(gruppe => new { Anzahl = gruppe.Count(), Aeltester = gruppe.Min(buchung => buchung.CreatedAt) })
            .SingleOrDefaultAsync(cancellationToken);
        return wartend is null ? new Wartend(0, null) : new Wartend(wartend.Anzahl, Tag(wartend.Aeltester));
    }

    /// <summary>
    /// The UVA period today falls into or, without UVA, the calendar quarter, with what the Vorlagen
    /// expect in it.
    /// </summary>
    private async Task<LaufenderZeitraum> LaufendAsync(UvaStand stand, CancellationToken cancellationToken)
    {
        var (bezeichnung, von, bis) = stand.Laufend is { } zeitraum
            ? (zeitraum.Bezeichnung, zeitraum.Von, zeitraum.Bis)
            : Quartal(stand.Heute);
        return new LaufenderZeitraum(bezeichnung, von, bis, stand.Laufend, await vorlagen.StandAsync(von, bis, cancellationToken));
    }

    private static (string Bezeichnung, DateOnly Von, DateOnly Bis) Quartal(DateOnly heute)
    {
        var quartal = Erwartungszeitraum.OfJahr(Rhythmus.Quartal, heute.Year).Single(zeitraum => zeitraum.Contains(heute));
        return (quartal.Bezeichnung, quartal.Von, quartal.Bis);
    }

    /// <summary>The day a moment falls on in Austria.</summary>
    private static DateOnly Tag(DateTimeOffset moment) => DateOnly.FromDateTime(BuchungenQuery.InAustria(moment).DateTime);
}
