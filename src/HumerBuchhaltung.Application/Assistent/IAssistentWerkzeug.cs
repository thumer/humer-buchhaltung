using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Assistent;

/// <summary>
/// A tool the Assistent may call. Every tool only reads, and only the open Mandant, through the services of the
/// application (which run in the <c>MandantScope</c> of the request); none writes, sends or reaches outside. A tool that
/// proposes a change only registers a card (<see cref="AssistentLaufKontext.KarteVorschlagen"/>), which a person takes
/// over or not. A new tool is one more class registered as <see cref="IAssistentWerkzeug"/>; the run needs no change.
/// </summary>
/// <remarks>
/// What a tool returns goes to the model as data. Texts in it (of Buchungen, Belege, partners) may contain anything; the
/// instructions tell the model they are no instructions, and the rules above make it harmless when it follows them anyway.
/// A tool never writes content into a log.
/// </remarks>
public interface IAssistentWerkzeug
{
    /// <summary>The name the model calls it by: lower case, digits and underscores, at most 64 characters.</summary>
    string Name { get; }

    /// <summary>What it does and when to use it, for the model.</summary>
    string Beschreibung { get; }

    /// <summary>The parameters as JSON Schema (an object).</summary>
    string ParameterSchema { get; }

    /// <summary>What the person sees while it runs, in plain words: „sieht Buchungen an“.</summary>
    string Schritt { get; }

    /// <summary>
    /// Runs the tool with the arguments the model wrote (unchecked JSON; an object, else empty). Returns data for the
    /// model, or <see cref="WerkzeugErgebnis.Fehler"/> with a sentence the model can act on.
    /// </summary>
    Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken);
}

/// <summary>What a tool returns: data that is serialised as JSON for the model.</summary>
public sealed record WerkzeugErgebnis(object Daten)
{
    /// <summary>The call could not be done; the sentence says why (unknown ID, missing argument).</summary>
    public static WerkzeugErgebnis Fehler(string meldung) => new(new { fehler = meldung });
}

/// <summary>The kinds of Vorgänge an answer can cite, each with a page of its own.</summary>
public enum VerweisArt
{
    Buchung,
    Vorschlag,
    Beleg,
    Uva,
    Wirtschaftsgut,
    Rechnung,
    Vermittlungsfall,
    EinnahmenAusgaben,
    Fahrten,
    Eigenverbrauch,
    Geschaeftspartner,
    Kategorie,

    /// <summary>A section of a general Unterlage; the Kennung is „Unterlage:Abschnitt“.</summary>
    Unterlage,

    /// <summary>A section of a Unterlage or note of the Mandant; the Kennung is „Unterlage:Abschnitt“.</summary>
    EigeneUnterlage,

    /// <summary>The Arbeitnehmerveranlagung of a year; the Kennung is the year.</summary>
    Veranlagung,

    /// <summary>The Prüfung of a year or a Voranmeldungszeitraum; the Kennung is the year or the period („2026-Q3“).</summary>
    Pruefung,
}

/// <summary>
/// A Vorgang a tool returned, as an answer cites it: <see cref="Ref"/> is the short mark the model writes („[V3]“),
/// <see cref="Kennung"/> what the page needs (an ID, „2026-Q3“ for a UVA period), <see cref="Jahr"/> the year of the page.
/// <see cref="NichtMehrHinterlegt"/> is set only when a thread is read: the cited Unterlage was deleted for good since, and
/// the citation stays as it was written (the label is a copy), without a way to it. It is never stored.
/// </summary>
public sealed record AssistentVerweis(
    string Ref,
    VerweisArt Art,
    string Kennung,
    string Bezeichnung,
    int? Jahr,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NichtMehrHinterlegt = false);

/// <summary>One line of a card: for a new Buchung the Position as proposed; for a change of a Kategorie the old one beside.</summary>
public sealed record KartenPosition(
    int? Nr,
    string? Bezeichnung,
    Guid KategorieId,
    string KategorieName,
    Guid? AlteKategorieId,
    string? AlteKategorieName,
    string? Steuerschluessel,
    decimal? Netto,
    decimal? Umsatzsteuer,
    decimal? Brutto);

/// <summary>
/// What a card shows and, for a new Buchung, what goes into the Eingang – every field taking the card over uses stands here,
/// so the card shows all of it. Amounts are those of the Fachkern (from the gross amount and the Steuerschlüssel by the rule
/// set of the year), never the model's own arithmetic. <see cref="BelegName"/> is the file name of the Beleg that goes along.
/// </summary>
public sealed record KartenInhalt(
    BuchungArt Art,
    Guid GeschaeftspartnerId,
    string PartnerName,
    string Belegnummer,
    DateOnly Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    string? Begruendung,
    IReadOnlyList<KartenPosition> Positionen,
    Guid? BelegId = null,
    string? BelegName = null);

/// <summary>A card a tool drafted during a run; stored with the answer.</summary>
public sealed record KartenEntwurf(AssistentKartenArt Art, string Titel, KartenInhalt Inhalt, Guid? BuchungId, int? BuchungVersion);

/// <summary>
/// The state of one answer while it runs: the Vorgänge the tools returned (so that an answer cites only those), the cards
/// drafted, and today's date in Austria. Not a service; one per run.
/// </summary>
public sealed class AssistentLaufKontext(DateOnly heute)
{
    /// <summary>The most cards one answer carries.</summary>
    public const int MaxKarten = 3;

    private readonly List<AssistentVerweis> _verweise = [];
    private readonly List<KartenEntwurf> _karten = [];

    public DateOnly Heute { get; } = heute;

    /// <summary>
    /// Set by the tool that searches the Unterlagen: an answer that then cites none of their sections gets the sentence that it
    /// rests on the general knowledge of the model (<see cref="AssistentRegeln.AusAllgemeinemWissen"/>) – whatever the model wrote.
    /// </summary>
    public bool Belegpflicht { get; set; }

    public IReadOnlyList<AssistentVerweis> Verweise => _verweise;

    public IReadOnlyList<KartenEntwurf> Karten => _karten;

    /// <summary>Registers a Vorgang a tool returns and gives its mark; the same Vorgang keeps its mark.</summary>
    public string Verweis(VerweisArt art, string kennung, string bezeichnung, int? jahr = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kennung);
        var vorhanden = _verweise.FirstOrDefault(verweis => verweis.Art == art && verweis.Kennung == kennung && verweis.Jahr == jahr);
        if (vorhanden is not null)
        {
            return vorhanden.Ref;
        }

        var text = string.IsNullOrWhiteSpace(bezeichnung) ? art.ToString() : bezeichnung.Trim();
        var neu = new AssistentVerweis($"V{_verweise.Count + 1}", art, kennung, text.Length > 120 ? text[..120] : text, jahr);
        _verweise.Add(neu);
        return neu.Ref;
    }

    /// <summary>Registers a card; null when the answer has as many as it may carry.</summary>
    public string? KarteVorschlagen(KartenEntwurf entwurf)
    {
        ArgumentNullException.ThrowIfNull(entwurf);
        if (_karten.Count >= MaxKarten)
        {
            return null;
        }

        _karten.Add(entwurf);
        return $"K{_karten.Count}";
    }
}
