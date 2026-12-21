using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Application.Vorlagen;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Start;

/// <summary>Things that wait for a person: how many, and since when the oldest one waits (a day in Austria).</summary>
public sealed record Wartend(int Anzahl, DateOnly? Aeltester);

/// <summary>
/// Buchungen of the year that still lack their Beleg (<see cref="Buchhaltung.BelegPflicht"/>), exactly
/// those the Buchungsliste shows with „ohne Beleg“, and the gross amounts of their Positionen added up.
/// </summary>
public sealed record OhneBeleg(int Anzahl, decimal Summe);

public enum FristArt
{
    /// <summary>A Umsatzsteuervoranmeldung; <see cref="Frist.Zeitraum"/> names its period.</summary>
    Uva,
}

/// <summary>
/// Something due on a day. <see cref="TageBis"/> counts from today in Austria and is negative once the
/// day has passed. Where it leads: for a UVA the period <see cref="Zeitraum"/> („2026-Q4“) of
/// <see cref="Jahr"/>. Further kinds (Erklärungen) will join.
/// </summary>
public sealed record Frist(FristArt Art, string Titel, DateOnly FaelligAm, int TageBis, int Jahr, string? Zeitraum)
{
    public bool Ueberfaellig => TageBis < 0;
}

/// <summary>
/// The period today falls into: the Voranmeldungszeitraum when the Mandant has a UVA, otherwise the
/// calendar quarter. <see cref="Uva"/> is that period with the result of today's data (its result is
/// null for a year without rule set) and null without UVA. <see cref="Vorlagen"/> says how many of the
/// Buchungen the Vorlagen expect in it are there.
/// </summary>
public sealed record LaufenderZeitraum(string Bezeichnung, DateOnly Von, DateOnly Bis, UvaZeitraumView? Uva, VorlagenStand Vorlagen);

/// <summary>The invoice of those open that is overdue longest: where „ist seit 7 Tagen fällig“ leads.</summary>
public sealed record UeberfaelligeRechnung(Guid Id, string? Nummer, DateOnly FaelligAm, int UeberfaelligTage);

/// <summary>
/// The issued invoices not paid yet (<see cref="IRechnungService.OffeneAsync"/>): how many and their gross sum, how many of
/// them are overdue and their sum, and the one overdue longest.
/// </summary>
public sealed record OffeneRechnungenStand(int Anzahl, decimal Summe, int Ueberfaellig, decimal SummeUeberfaellig, UeberfaelligeRechnung? Aelteste);

/// <summary>Invoice drafts lying around, whatever their year; <see cref="EinzigerId"/> when there is exactly one, to open it.</summary>
public sealed record RechnungsentwuerfeStand(int Anzahl, Guid? EinzigerId);

/// <summary>
/// Vermittlungsfälle whose order came through and that wait for an invoice: neither settled nor named by a draft. Their
/// commission added up; <see cref="Auftraggeber"/> counts the installers they belong to (one invoice each).
/// </summary>
public sealed record AbzurechnendeFaelle(int Anzahl, decimal Provision, int Auftraggeber);

/// <summary>What the start page suggests first; see <see cref="NaechsterSchrittRegel"/>.</summary>
public enum NaechsterSchritt
{
    Eingang,
    Belege,
    Frist,

    /// <summary>The Kleinunternehmer limit of the year is exceeded: the exemption ends (see the counter).</summary>
    Kleinunternehmer,

    /// <summary>
    /// The income or turnover of the year is above a limit of the GSVG exemption (report to the SVS within a month), or – later
    /// in the order – near it.
    /// </summary>
    Sozialversicherung,

    /// <summary>An issued invoice is past its due day.</summary>
    Ueberfaellig,

    /// <summary>Orders came through and wait for their invoice.</summary>
    Abrechnen,

    /// <summary>An invoice draft waits to be issued.</summary>
    Entwurf,

    /// <summary>The Arbeitnehmerveranlagung of the year before is open, or its Lohnzettel are missing (a Privatperson).</summary>
    Veranlagung,
    Fehlend,
    OhneBeleg,
    Erledigt,
}

/// <summary>
/// „Was ist zu tun?“ for the open Mandant and a year. Every figure is taken from the service that owns
/// it, so that it is the length of the list it leads to: <see cref="Eingang"/> the Vorschläge waiting for
/// a confirmation, <see cref="Belege"/> the Belege waiting for the Belegprüfung (both whatever their
/// year), <see cref="OhneBeleg"/> and <see cref="Fehlend"/> for <see cref="Jahr"/>. <see cref="Fristen"/>
/// are what is due, earliest first, whatever year is chosen; <see cref="Laufend"/> is set only when today
/// lies in <see cref="Jahr"/>. <see cref="Heute"/> is today in Austria. The invoices (<see cref="Rechnungen"/>,
/// <see cref="Entwuerfe"/>) and the cases waiting for one (<see cref="Abrechnen"/>) are those of today, whatever year is
/// chosen; <see cref="Kleinunternehmer"/> is the counter of <see cref="Jahr"/>, set only for a Kleinunternehmer in a year
/// with rule set. <see cref="Gsvg"/> is the counter of the exemption from the GSVG pension and health insurance for
/// <see cref="Jahr"/>, set only when a period of that exemption touches the year. <see cref="AbschliessbaresJahr"/> is the
/// year before today's when nothing hinders closing it any more (<see cref="Jahresabschluss.IJahresabschlussService"/>): a
/// quiet hint, never the next step before a deadline. <see cref="Bankzeilen"/> are the imported bank lines nobody has cleared
/// yet, whatever their year (null for a Mandant without imported lines). <see cref="Veranlagung"/> is what is open about the
/// Arbeitnehmerveranlagung of the year before today's, for a Privatperson only (<see cref="IVeranlagungService.OffenAsync"/>).
/// <see cref="MoeglicheDoppelte"/> counts the pairs of Buchungen of <see cref="Jahr"/> that are likely the same business case
/// (<see cref="Buchhaltung.IDoppelteService.MoeglicheDoppelteAsync"/>), null when there is none: a quiet hint, never the next
/// step. <see cref="Jahreswechsel"/> counts the Buchungen of <see cref="Jahr"/> that may be assigned to the neighbouring year of
/// the Einnahmen-Ausgaben-Rechnung and nobody has decided about (<see cref="Buchhaltung.IBuchungService.JahreswechselOffenAsync"/>),
/// null when there is none: a quiet hint too. <see cref="PostfachZuordnen"/> counts the attachments from a shared mailbox folder
/// that wait for the person asking to say which Mandant they belong to (<see cref="Postfach.IPostfachImportService.ZuordnenAnzahlAsync"/>),
/// null when there is none or the person may not decide them: a quiet hint as well.
/// </summary>
public sealed record OffenePunkteView(
    int Jahr,
    DateOnly Heute,
    Wartend Eingang,
    Wartend Belege,
    OhneBeleg OhneBeleg,
    IReadOnlyList<FehlendeVorlageBuchung> Fehlend,
    IReadOnlyList<Frist> Fristen,
    LaufenderZeitraum? Laufend,
    OffeneRechnungenStand Rechnungen,
    RechnungsentwuerfeStand Entwuerfe,
    AbzurechnendeFaelle Abrechnen,
    KleinunternehmerView? Kleinunternehmer,
    Sozialversicherung.GsvgAusnahmeView? Gsvg,
    NaechsterSchritt NaechsterSchritt,
    Wartend? Bankzeilen = null,
    int? AbschliessbaresJahr = null,
    VeranlagungOffen? Veranlagung = null,
    int? MoeglicheDoppelte = null,
    int? Jahreswechsel = null,
    int? PostfachZuordnen = null);

/// <summary>What is open in the Mandant of the current request, for the start page. Reads only.</summary>
public interface IOffenePunkteService
{
    /// <summary>Null for a year outside 2000 to 2100.</summary>
    Task<OffenePunkteView?> GetAsync(int jahr, CancellationToken cancellationToken);
}
