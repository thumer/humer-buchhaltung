using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>How urgent a Prüfhinweis is. The order is the order of the screen: errors first.</summary>
public enum PruefSchwere
{
    /// <summary>Something is wrong and changes a figure or a declaration: fix it before reporting.</summary>
    Fehler,

    /// <summary>Probably wrong; a person should look at it before reporting.</summary>
    BitteAnsehen,

    /// <summary>Worth knowing, often right as it is.</summary>
    Hinweis,
}

/// <summary>Where a Prüfhinweis comes from: the fixed rules of the Fachkern, or later the review of an assistant.</summary>
public enum PruefQuelle
{
    Regel,
    Assistent,
}

/// <summary>The kind of record a Prüfhinweis points to; the screen turns it into the address of that record.</summary>
public enum PruefVerweisArt
{
    Buchung,
    Beleg,
    Geschaeftspartner,
    Kategorie,
    Vorlage,

    /// <summary>A Voranmeldungszeitraum; the Kennung is its <c>Voranmeldungszeitraum.Kennung</c> („2026-Q3“).</summary>
    UvaZeitraum,
    Wirtschaftsgut,
    TechnischeAnlage,

    /// <summary>The Eigenverbrauch of a year at a Standort; the Kennung is the ID of the Standort.</summary>
    Eigenverbrauch,

    /// <summary>The Einnahmen-Ausgaben-Rechnung of a year; the Kennung is the year.</summary>
    EinnahmenAusgaben,

    /// <summary>The counter of the Kleinunternehmer limit (with the invoices); the Kennung is the year.</summary>
    Kleinunternehmer,

    /// <summary>The limits of the GSVG exemption (on the start page); the Kennung is the year.</summary>
    Sozialversicherung,
}

/// <summary>
/// A record a Prüfhinweis is about. <see cref="Kennung"/> identifies it (an ID, a period, a year) and, with
/// <see cref="Art"/>, is part of the key of the hint. <see cref="Bezeichnung"/> is what a person calls it and may change.
/// <see cref="Stand"/> describes what the record looks like now, as far as the hint depends on it: a decision taken on an
/// older stand does not hold any more. <see cref="Jahr"/> is the year to open it in, where that matters.
/// </summary>
public sealed record PruefVerweis(PruefVerweisArt Art, string Kennung, string Bezeichnung, string? Stand = null, int? Jahr = null)
{
    public static PruefVerweis Of(PruefVerweisArt art, Guid id, string bezeichnung, string? stand = null, int? jahr = null) =>
        new(art, id.ToString(), bezeichnung, stand, jahr);

    /// <summary>„Buchung:…“: the part of the key this record contributes.</summary>
    public string Schluesselteil => string.Create(CultureInfo.InvariantCulture, $"{Art}:{Kennung}");
}

/// <summary>
/// One finding of a Prüflauf: which rule found it (<see cref="Regel"/>, a stable code), how urgent it is, one German sentence
/// that says what is noticeable and what to do, and the records it is about.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Schluessel"/> is stable between runs: it is built from the rule and the records concerned (kind and ID), never
/// from texts or amounts that may change. Where one rule can say several things about the same records, it adds a
/// <c>zusatz</c> (the period of a missing Buchung, the number of a Position). A person's decision is stored under this key.
/// </para>
/// <para>
/// <see cref="Stand"/> sums up what the records looked like when the hint was found (their <see cref="PruefVerweis.Stand"/>)
/// and what else the rule says it depends on (a level reached, the differing figures): a decision taken on another stand
/// does not hold any more, and the hint is reported again as changed since.
/// </para>
/// </remarks>
public sealed record Pruefhinweis
{
    /// <summary>Keys longer than this are shortened to the rule and a hash of the rest.</summary>
    public const int SchluesselMaxLength = 300;

    public Pruefhinweis(string regel, PruefSchwere schwere, string text, IReadOnlyList<PruefVerweis> verweise, string? zusatz = null, string? standZusatz = null, PruefQuelle quelle = PruefQuelle.Regel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(regel);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(verweise);
        if (!Enum.IsDefined(schwere))
        {
            throw new ArgumentOutOfRangeException(nameof(schwere));
        }

        Regel = regel;
        Schwere = schwere;
        Text = text;
        Verweise = [.. verweise];
        Quelle = quelle;
        Schluessel = BuildSchluessel(regel, verweise, zusatz);
        Stand = BuildStand(verweise, standZusatz);
    }

    /// <summary>The stable code of the rule, for example „DubletteBelegnummer“.</summary>
    public string Regel { get; }

    public PruefSchwere Schwere { get; }

    /// <summary>What is noticeable and what to do, in German.</summary>
    public string Text { get; }

    /// <summary>The records concerned, the main one first.</summary>
    public IReadOnlyList<PruefVerweis> Verweise { get; }

    public PruefQuelle Quelle { get; }

    public string Schluessel { get; }

    /// <summary>A short fingerprint; equal exactly while nothing the hint depends on changed.</summary>
    public string Stand { get; }

    /// <summary>
    /// A conjecture of the review by the language model whose Buchungen changed since that review: it is about books that are no
    /// more, so it is shown apart and never waits for a person (<see cref="PruefhinweisZustand.GeaendertSeitDurchsicht"/>).
    /// </summary>
    public bool Ueberholt { get; init; }

    private static string BuildSchluessel(string regel, IEnumerable<PruefVerweis> verweise, string? zusatz)
    {
        var teile = verweise.Select(verweis => verweis.Schluesselteil).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (!string.IsNullOrWhiteSpace(zusatz))
        {
            teile.Add(zusatz.Trim());
        }

        var schluessel = teile.Count == 0 ? regel : $"{regel}|{string.Join('|', teile)}";
        return schluessel.Length <= SchluesselMaxLength ? schluessel : $"{regel}|#{Hash(schluessel, 64)}";
    }

    private static string BuildStand(IEnumerable<PruefVerweis> verweise, string? standZusatz)
    {
        var teile = verweise
            .Select(verweis => $"{verweis.Schluesselteil}={verweis.Stand}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Append(standZusatz ?? string.Empty);
        return Hash(string.Join('\n', teile), 16);
    }

    internal static string Hash(string text, int length) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..length];
}
