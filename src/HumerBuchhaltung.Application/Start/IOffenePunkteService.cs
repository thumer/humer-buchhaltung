using HumerBuchhaltung.Application.Uva;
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

/// <summary>What the start page suggests first; see <see cref="NaechsterSchrittRegel"/>.</summary>
public enum NaechsterSchritt
{
    Eingang,
    Belege,
    Frist,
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
/// lies in <see cref="Jahr"/>. <see cref="Heute"/> is today in Austria.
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
    NaechsterSchritt NaechsterSchritt);

/// <summary>What is open in the Mandant of the current request, for the start page. Reads only.</summary>
public interface IOffenePunkteService
{
    /// <summary>Null for a year outside 2000 to 2100.</summary>
    Task<OffenePunkteView?> GetAsync(int jahr, CancellationToken cancellationToken);
}
