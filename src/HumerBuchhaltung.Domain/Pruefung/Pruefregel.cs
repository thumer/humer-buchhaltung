using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// One fixed rule of the Prüflauf: a small, pure function over the prepared data of a Mandant with a stable code. It reads
/// neither the database nor the clock (<see cref="PruefGrundlagen.Heute"/> is handed in). Each rule is tested on its own,
/// for what it finds and for what it must not find.
/// </summary>
public interface IPruefregel
{
    /// <summary>Stable code, part of the key of every hint; never renamed once decisions refer to it.</summary>
    string Code { get; }

    /// <summary>A few German words for the screen, for example „Mögliche Dublette“.</summary>
    string Titel { get; }

    IEnumerable<Pruefhinweis> Pruefe(PruefGrundlagen grundlagen);
}

/// <summary>What every rule shares: its code and title, and how it words a hint.</summary>
public abstract class Pruefregel(string code, string titel) : IPruefregel
{
    public string Code { get; } = code;

    public string Titel { get; } = titel;

    public IEnumerable<Pruefhinweis> Pruefe(PruefGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);

        // A pair found from both of its sides is one finding.
        return Finde(grundlagen).DistinctBy(hinweis => hinweis.Schluessel, StringComparer.Ordinal);
    }

    protected abstract IEnumerable<Pruefhinweis> Finde(PruefGrundlagen grundlagen);

    protected Pruefhinweis Hinweis(PruefSchwere schwere, string text, IReadOnlyList<PruefVerweis> verweise, string? zusatz = null, string? standZusatz = null) =>
        new(Code, schwere, text, verweise, zusatz, standZusatz);

    /// <summary>A text with numbers or days for a key or a stand, the same whatever the culture.</summary>
    protected static string Inv(FormattableString text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>„P2“: the part of the key that names one Position of a Buchung.</summary>
    protected static string PositionZusatz(PruefPosition position) => string.Create(CultureInfo.InvariantCulture, $"P{position.Nr}");

    /// <summary>The rule set of the year of a day, or null for a year without one.</summary>
    protected static Jahresregelwerk? RegelwerkVon(DateOnly tag) => Regelwerke.Exists(tag.Year) ? Regelwerke.ForJahr(tag.Year) : null;

    /// <summary>The label of a Steuerschlüssel in the rule set of the day; the code itself for one the rule set does not know.</summary>
    protected static string SchluesselLabel(string code, DateOnly tag) =>
        RegelwerkVon(tag) is { } regelwerk && regelwerk.TryGetSteuerschluessel(code, out var key) ? key.Label : code;

    /// <summary>„Position 2“ for a Buchung of several Positionen; nothing for one of a single Position.</summary>
    protected static string PositionText(PruefBuchung buchung, PruefPosition position) =>
        buchung.Positionen.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $", Position {position.Nr}") : string.Empty;
}
