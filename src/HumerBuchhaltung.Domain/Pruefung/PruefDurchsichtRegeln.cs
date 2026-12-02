using System.Text;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>One Position as the language model sees it: its text, Kategorie, tax key and amounts.</summary>
public sealed record PruefDurchsichtPosten(string? Text, string Kategorie, string Steuerschluessel, decimal Netto, decimal Umsatzsteuer, decimal? PrivatanteilProzent);

/// <summary>
/// One Buchung as the language model sees it: a short marker („B12“) instead of its ID, the date, Einnahme or Ausgabe, the
/// partner's name, whether it is a Vorschlag still, the reason a person wrote, and the Positionen. Texts are shortened.
/// </summary>
public sealed record PruefDurchsichtZeile(string Marke, DateOnly Belegdatum, BuchungArt Art, string Partner, bool Vorschlag, string? Begruendung, IReadOnlyList<PruefDurchsichtPosten> Positionen);

/// <summary>A hint the fixed rules found already, by its title and the markers of its Buchungen, so the model does not repeat it.</summary>
public sealed record PruefDurchsichtBekannt(string Titel, IReadOnlyList<string> Marken);

/// <summary>
/// What goes to the model for one review: the Buchungen of the scope (at most <see cref="PruefDurchsichtRegeln.MaxBuchungen"/>,
/// the earliest first), the hints of the fixed rules about them, and how many there are in all. <see cref="Marken"/> leads
/// from a marker back to the Buchung; nothing else the model writes can name one.
/// </summary>
public sealed record PruefDurchsichtAuswahl(
    PruefUmfang Umfang,
    IReadOnlyList<PruefDurchsichtZeile> Zeilen,
    IReadOnlyList<PruefDurchsichtBekannt> Bekannt,
    int Gesamt,
    IReadOnlyDictionary<string, Guid> Marken)
{
    public int Durchgesehen => Zeilen.Count;

    /// <summary>Only the first part of the scope was sent; the screen says so.</summary>
    public bool Gekuerzt => Durchgesehen < Gesamt;
}

/// <summary>One conjecture as the model wrote it, unchecked: markers, kind and weight as text, the reason.</summary>
public sealed record PruefVermutungRoh(IReadOnlyList<string>? Marken, string? Art, string? Gewicht, string? Begruendung);

/// <summary>The conjectures the server took over, and how many it dropped (no known marker, beyond the limit, twice).</summary>
public sealed record PruefDurchsichtUebernahme(IReadOnlyList<PruefVermutung> Vermutungen, int Verworfen);

/// <summary>
/// The rules of the review by the language model (I-04, second part): what it is shown, what of its answer is taken over, and
/// how its conjectures become Prüfhinweise. The model only reads and names Buchungen by marker; it computes and changes nothing.
/// </summary>
/// <remarks>
/// Its conjectures are never errors: at most „bitte ansehen“. They carry the source <see cref="PruefQuelle.Assistent"/>, a rule
/// code of their own per kind („KiVermutlichPrivat“) and a key from that code and their Buchungen, so a decision „bewusst so“
/// works on them as on any hint and survives a new review that suspects the same again.
/// </remarks>
public static class PruefDurchsichtRegeln
{
    /// <summary>
    /// At most this many Buchungen go to the model in one review: the earliest by Belegdatum, then Belegnummer, then ID (see
    /// <see cref="Auswaehlen"/>). A larger scope is reviewed in part and says so. Bounded so that one call stays well within its
    /// time and tokens: as a rule some 60 000 characters (about 20 000 tokens) of input.
    /// </summary>
    public const int MaxBuchungen = 150;

    /// <summary>At most this many conjectures are taken over from one review.</summary>
    public const int MaxVermutungen = 25;

    /// <summary>At most this many Buchungen per conjecture.</summary>
    public const int MaxBuchungenJeVermutung = 6;

    public const int BegruendungMaxLength = 300;

    /// <summary>Texts and reasons of Buchungen are shortened to this many characters before they go out.</summary>
    public const int TextMaxLength = 120;

    /// <summary>At most this many hints of the fixed rules are named to the model.</summary>
    public const int MaxBekannt = 200;

    private const string Prefix = "Ki";

    /// <summary>The kinds as the model names them (the enum of the schema), with their kind here.</summary>
    public static IReadOnlyDictionary<string, PruefVermutungArt> Arten { get; } = new Dictionary<string, PruefVermutungArt>(StringComparer.Ordinal)
    {
        ["ungewoehnlicher_betrag"] = PruefVermutungArt.UngewoehnlicherBetrag,
        ["unpassende_kategorie"] = PruefVermutungArt.UnpassendeKategorie,
        ["text_passt_nicht_zum_partner"] = PruefVermutungArt.TextPasstNichtZumPartner,
        ["vermutlich_privat"] = PruefVermutungArt.VermutlichPrivat,
        ["vermutlich_anlage_statt_ausgabe"] = PruefVermutungArt.VermutlichAnlage,
        ["fehlende_gegenbuchung"] = PruefVermutungArt.FehlendeGegenbuchung,
        ["sonstiges"] = PruefVermutungArt.Sonstiges,
    };

    /// <summary>The weights the model may give: a plain hint, or „bitte ansehen“. There is no third.</summary>
    public static IReadOnlyList<string> Gewichte { get; } = ["hinweis", "bitte_ansehen"];

    /// <summary>The rule code of a kind of conjecture („KiVermutlichPrivat“).</summary>
    public static string Regel(PruefVermutungArt art) => Prefix + art;

    /// <summary>Whether a rule code is one of the review by the language model.</summary>
    public static bool IstVermutung(string regel) => ArtVon(regel) is not null;

    /// <summary>The title of a kind for the screen.</summary>
    public static string? Titel(string regel) => ArtVon(regel) switch
    {
        PruefVermutungArt.UngewoehnlicherBetrag => "Von der KI vermutet: ungewöhnlicher Betrag",
        PruefVermutungArt.UnpassendeKategorie => "Von der KI vermutet: Kategorie passt nicht",
        PruefVermutungArt.TextPasstNichtZumPartner => "Von der KI vermutet: Text passt nicht zum Partner",
        PruefVermutungArt.VermutlichPrivat => "Von der KI vermutet: vermutlich privat",
        PruefVermutungArt.VermutlichAnlage => "Von der KI vermutet: vermutlich Anlage statt Ausgabe",
        PruefVermutungArt.FehlendeGegenbuchung => "Von der KI vermutet: Gegenbuchung fehlt",
        PruefVermutungArt.Sonstiges => "Von der KI vermutet: Sonstiges",
        _ => null,
    };

    /// <summary>
    /// The Buchungen of the scope that stand for a document of their own, Vorschläge of the Eingang included, the earliest first
    /// (at most <see cref="MaxBuchungen"/>), each with a marker, and the hints of the fixed rules about the ones sent.
    /// </summary>
    public static PruefDurchsichtAuswahl Auswaehlen(PruefGrundlagen grundlagen, IEnumerable<Pruefhinweis> bekannte)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        ArgumentNullException.ThrowIfNull(bekannte);
        var alle = ImUmfang(grundlagen).ToList();
        var marken = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var nachId = new Dictionary<Guid, string>();
        var zeilen = new List<PruefDurchsichtZeile>();
        foreach (var buchung in alle.Take(MaxBuchungen))
        {
            var marke = $"B{zeilen.Count + 1}";
            marken[marke] = buchung.Id;
            nachId[buchung.Id] = marke;
            zeilen.Add(new PruefDurchsichtZeile(
                marke,
                buchung.Belegdatum,
                buchung.Art,
                Kurz(grundlagen.PartnerName(buchung.GeschaeftspartnerId), TextMaxLength)!,
                buchung.IstVorschlag,
                Kurz(buchung.Begruendung, TextMaxLength),
                [
                    .. buchung.Positionen.OrderBy(position => position.Nr).Select(position => new PruefDurchsichtPosten(
                        Kurz(position.Bezeichnung, TextMaxLength),
                        Kurz(grundlagen.KategorieVon(position.KategorieId)?.Name ?? "unbekannt", TextMaxLength)!,
                        position.Steuerschluessel,
                        position.Netto,
                        position.Umsatzsteuer,
                        position.PrivatanteilProzent)),
                ]));
        }

        var bekannt = bekannte
            .Where(hinweis => hinweis.Quelle == PruefQuelle.Regel)
            .Select(hinweis => new PruefDurchsichtBekannt(
                Pruefregeln.Titel(hinweis.Regel),
                [.. hinweis.Verweise.Where(verweis => verweis.Art == PruefVerweisArt.Buchung && Guid.TryParse(verweis.Kennung, out var id) && nachId.ContainsKey(id)).Select(verweis => nachId[Guid.Parse(verweis.Kennung)]).Distinct(StringComparer.Ordinal)]))
            .Where(entry => entry.Marken.Count > 0)
            .Take(MaxBekannt)
            .ToList();
        return new PruefDurchsichtAuswahl(grundlagen.Umfang, zeilen, bekannt, alle.Count, marken);
    }

    /// <summary>
    /// What is taken over of the model's answer: only conjectures that name at least one marker that was sent (unknown markers
    /// are dropped), a known kind (anything else is „sonstiges“), a weight of at most „bitte ansehen“, a reason shortened to
    /// <see cref="BegruendungMaxLength"/>, each kind and set of Buchungen once, at most <see cref="MaxVermutungen"/>.
    /// </summary>
    public static PruefDurchsichtUebernahme Uebernehmen(PruefDurchsichtAuswahl auswahl, IEnumerable<PruefVermutungRoh?>? roh)
    {
        ArgumentNullException.ThrowIfNull(auswahl);
        var vermutungen = new List<PruefVermutung>();
        var gesehen = new HashSet<string>(StringComparer.Ordinal);
        var verworfen = 0;
        foreach (var eintrag in roh ?? [])
        {
            var buchungen = (eintrag?.Marken ?? [])
                .Select(marke => marke?.Trim() ?? string.Empty)
                .Where(auswahl.Marken.ContainsKey)
                .Select(marke => auswahl.Marken[marke])
                .Distinct()
                .Order()
                .Take(MaxBuchungenJeVermutung)
                .ToList();
            if (eintrag is null || buchungen.Count == 0 || vermutungen.Count >= MaxVermutungen)
            {
                verworfen++;
                continue;
            }

            var art = eintrag.Art is { } code && Arten.TryGetValue(code.Trim(), out var bekannt) ? bekannt : PruefVermutungArt.Sonstiges;
            if (!gesehen.Add($"{art}|{string.Join(',', buchungen)}"))
            {
                verworfen++;
                continue;
            }

            var schwere = string.Equals(eintrag.Gewicht?.Trim(), "bitte_ansehen", StringComparison.Ordinal) ? PruefSchwere.BitteAnsehen : PruefSchwere.Hinweis;
            var begruendung = Kurz(eintrag.Begruendung, BegruendungMaxLength) ?? Ersatz(art);
            vermutungen.Add(new PruefVermutung(art, schwere, begruendung, buchungen));
        }

        return new PruefDurchsichtUebernahme(vermutungen, verworfen);
    }

    /// <summary>
    /// The conjectures of the stored review as Prüfhinweise of the scope, each with the Buchungen that still belong to it (a
    /// conjecture whose Buchungen are all gone is dropped). Never an error, whatever was stored. A conjecture whose Buchungen
    /// changed since the review (another <see cref="Stand"/>, one of them gone) is <see cref="Pruefhinweis.Ueberholt"/>; one
    /// stored without a stand (before it was kept) is taken as it is.
    /// </summary>
    public static IReadOnlyList<Pruefhinweis> Hinweise(PruefGrundlagen grundlagen, IEnumerable<PruefVermutung> vermutungen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        ArgumentNullException.ThrowIfNull(vermutungen);
        var buchungen = grundlagen.Buchungen.ToDictionary(buchung => buchung.Id);
        var hinweise = new List<Pruefhinweis>();
        foreach (var vermutung in vermutungen)
        {
            var verweise = vermutung.Buchungen.Where(buchungen.ContainsKey).Distinct().Select(id => grundlagen.Verweis(buchungen[id])).ToList();
            if (verweise.Count == 0 || !Enum.IsDefined(vermutung.Art))
            {
                continue;
            }

            var schwere = vermutung.Schwere == PruefSchwere.BitteAnsehen ? PruefSchwere.BitteAnsehen : PruefSchwere.Hinweis;
            var text = Kurz(vermutung.Begruendung, BegruendungMaxLength) ?? Ersatz(vermutung.Art);
            hinweise.Add(new Pruefhinweis(Regel(vermutung.Art), schwere, text, verweise, quelle: PruefQuelle.Assistent)
            {
                Ueberholt = vermutung.Stand is { } damals && !string.Equals(damals, Stand(grundlagen, vermutung.Buchungen), StringComparison.Ordinal),
            });
        }

        return hinweise;
    }

    /// <summary>
    /// A fingerprint of the given Buchungen as they are now (<see cref="PruefBuchung.Stand"/>: partner, number, date, every
    /// Position); one that is gone counts as changed. Confirming a Vorschlag or entering a payment changes nothing in it.
    /// </summary>
    public static string Stand(PruefGrundlagen grundlagen, IEnumerable<Guid> buchungen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        ArgumentNullException.ThrowIfNull(buchungen);
        var text = new StringBuilder();
        foreach (var id in buchungen.Distinct().Order())
        {
            text.Append(id).Append('=').Append(grundlagen.Buchungen.FirstOrDefault(buchung => buchung.Id == id)?.Stand ?? "-").Append('\n');
        }

        return Pruefhinweis.Hash(text.ToString(), Pruefentscheidung.StandLength);
    }

    /// <summary>The conjectures with the stand of their Buchungen at the review, as they are stored.</summary>
    public static IReadOnlyList<PruefVermutung> MitStand(PruefGrundlagen grundlagen, IEnumerable<PruefVermutung> vermutungen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        ArgumentNullException.ThrowIfNull(vermutungen);
        return [.. vermutungen.Select(vermutung => vermutung with { Stand = Stand(grundlagen, vermutung.Buchungen) })];
    }

    /// <summary>
    /// A fingerprint of every Buchung of the scope as a review sees it (its stand, reason and status): equal exactly while nothing
    /// changed that the review looked at, so the screen can say „seit der Durchsicht geändert“.
    /// </summary>
    public static string DatenStand(PruefGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        var text = new StringBuilder();
        foreach (var buchung in ImUmfang(grundlagen).OrderBy(buchung => buchung.Id))
        {
            text.Append(buchung.Id).Append('=').Append(buchung.Stand).Append('|').Append(buchung.Begruendung).Append('|').Append(buchung.Status).Append('\n');
        }

        return Pruefhinweis.Hash(text.ToString(), PruefDurchsicht.DatenStandLength);
    }

    private static IEnumerable<PruefBuchung> ImUmfang(PruefGrundlagen grundlagen) =>
        grundlagen.Buchungen
            .Where(buchung => buchung.Zaehlt)
            .OrderBy(buchung => buchung.Belegdatum)
            .ThenBy(buchung => buchung.Belegnummer, StringComparer.Ordinal)
            .ThenBy(buchung => buchung.Id);

    private static PruefVermutungArt? ArtVon(string regel) =>
        regel is not null && regel.StartsWith(Prefix, StringComparison.Ordinal) && Enum.TryParse<PruefVermutungArt>(regel[Prefix.Length..], out var art) && Enum.IsDefined(art) && !int.TryParse(regel[Prefix.Length..], out _)
            ? art
            : null;

    private static string Ersatz(PruefVermutungArt art) => art switch
    {
        PruefVermutungArt.UngewoehnlicherBetrag => "Der Betrag wirkt ungewöhnlich. Bitte mit dem Beleg vergleichen.",
        PruefVermutungArt.UnpassendeKategorie => "Die Kategorie passt vermutlich nicht. Bitte prüfen.",
        PruefVermutungArt.TextPasstNichtZumPartner => "Der Text passt vermutlich nicht zum Partner. Bitte prüfen.",
        PruefVermutungArt.VermutlichPrivat => "Das könnte privat sein. Bitte prüfen, ob es betrieblich ist.",
        PruefVermutungArt.VermutlichAnlage => "Das könnte eine Anschaffung sein, die abgeschrieben wird. Bitte prüfen.",
        PruefVermutungArt.FehlendeGegenbuchung => "Hier fehlt vermutlich eine Gegenbuchung. Bitte prüfen.",
        _ => "Das fiel bei der Durchsicht auf. Bitte ansehen.",
    };

    /// <summary>One line without control characters and repeated spaces, at most <paramref name="max"/> characters; null when empty.</summary>
    internal static string? Kurz(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var builder = new StringBuilder(Math.Min(text.Length, max + 1));
        var leer = false;
        foreach (var zeichen in text.Trim())
        {
            if (char.IsWhiteSpace(zeichen) || char.IsControl(zeichen))
            {
                leer = true;
                continue;
            }

            if (leer && builder.Length > 0)
            {
                builder.Append(' ');
            }

            leer = false;
            builder.Append(zeichen);
            if (builder.Length > max)
            {
                break;
            }
        }

        var bereinigt = builder.ToString();
        return bereinigt.Length <= max ? bereinigt : string.Concat(bereinigt.AsSpan(0, max - 1).TrimEnd(), "…");
    }
}
