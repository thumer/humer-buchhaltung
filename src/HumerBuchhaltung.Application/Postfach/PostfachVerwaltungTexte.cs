using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>A refusal of the administration as the page shows it: a short title and a sentence that says what to do.</summary>
public sealed record PostfachVerwaltungFehlertext(string Titel, string Satz);

/// <summary>
/// The German names and sentences of the page „Postfach“ in the administration. Fixed sentences only: no message of a
/// provider, no content of a mailbox.
/// </summary>
public static class PostfachVerwaltungTexte
{
    private const string Anleitung = "Wie das geht, steht in docs/POSTFACH.md.";

    /// <summary>When a completion arrives without what the provider sends back.</summary>
    public static readonly PostfachVerwaltungFehlertext AnmeldungUnvollstaendig = new(
        "Anmeldung unvollständig",
        "Vom Anbieter kam keine vollständige Rückmeldung, vielleicht wurde die Zustimmung nicht gegeben. Bitte „Postfach verbinden“ noch einmal wählen.");

    /// <summary>When connecting is started without a provider.</summary>
    public static readonly PostfachVerwaltungFehlertext AnbieterFehlt = new(
        "Kein Anbieter gewählt",
        "Bitte Microsoft oder Google wählen.");

    public static string AnbieterName(PostfachAnbieter anbieter) => anbieter switch
    {
        PostfachAnbieter.Microsoft => "Microsoft",
        PostfachAnbieter.Google => "Google",
        _ => throw new ArgumentOutOfRangeException(nameof(anbieter), anbieter, "Unknown provider."),
    };

    public static string StandText(PostfachStand stand) => stand switch
    {
        PostfachStand.Verbunden => "Verbunden",
        PostfachStand.Gestoert => "Gestört",
        PostfachStand.Getrennt => "Getrennt",
        _ => throw new ArgumentOutOfRangeException(nameof(stand), stand, "Unknown state."),
    };

    /// <summary>What is missing for the Postfachimport; null when it can be used.</summary>
    public static string? NichtVerfuegbar(bool geheimnisspeicher, bool anbieter) => (geheimnisspeicher, anbieter) switch
    {
        (true, true) => null,
        (false, true) => $"Der Schlüsseltresor für die Zugänge zu den Postfächern ist nicht eingerichtet. {Anleitung}",
        (true, false) => $"Weder Microsoft noch Google ist als Anbieter eingerichtet. {Anleitung}",
        (false, false) => $"Der Postfachimport ist nicht eingerichtet: Es fehlen der Schlüsseltresor und ein Anbieter (Microsoft oder Google). {Anleitung}",
    };

    /// <summary>A sentence about a connection when something needs attention; null when all is well.</summary>
    public static string? VerbindungHinweis(PostfachStand stand, string? letzterFehler) => stand switch
    {
        PostfachStand.Gestoert => "Die Zustimmung zum Lesen gilt nicht mehr (etwa nach einem neuen Passwort). Bitte das Postfach neu verbinden; die Ordner bleiben zugeordnet.",
        PostfachStand.Verbunden when letzterFehler is not null => "Beim letzten Versuch war das Postfach nicht erreichbar. Der nächste Lauf versucht es von selbst wieder.",
        _ => null,
    };

    /// <summary>A sentence about an assigned folder that could not be read last time; null when it could.</summary>
    public static string? OrdnerHinweis(string? letzterFehler) =>
        letzterFehler is null ? null : "Dieser Ordner ließ sich zuletzt nicht lesen. Gibt es ihn im Postfach nicht mehr, bitte lösen und einen anderen wählen.";

    public static PostfachVerwaltungFehlertext Fehler(PostfachVerwaltungFailure failure) => failure switch
    {
        PostfachVerwaltungFailure.NotFound => new(
            "Nicht gefunden",
            "Das gibt es nicht (mehr). Bitte die Seite neu laden."),
        PostfachVerwaltungFailure.NichtEingerichtet => new(
            "Nicht eingerichtet",
            $"Dieser Anbieter oder der Schlüsseltresor ist nicht eingerichtet. {Anleitung}"),
        PostfachVerwaltungFailure.AnmeldungAbgelaufen => new(
            "Anmeldung abgelaufen",
            "Diese Anmeldung ist abgelaufen, wurde schon verwendet oder von jemand anderem begonnen. Bitte „Postfach verbinden“ noch einmal wählen."),
        PostfachVerwaltungFailure.AnmeldungAbgelehnt => new(
            "Anmeldung abgelehnt",
            "Der Anbieter hat die Anmeldung nicht angenommen. Bitte „Postfach verbinden“ noch einmal wählen und beim Anbieter zustimmen."),
        PostfachVerwaltungFailure.NichtVerbunden => new(
            "Nicht verbunden",
            "Dieses Postfach ist gestört oder getrennt. Bitte es zuerst neu verbinden."),
        PostfachVerwaltungFailure.NichtErreichbar => new(
            "Nicht erreichbar",
            "Das Postfach oder der Schlüsseltresor hat gerade nicht geantwortet; es wurde nichts geändert. Bitte in ein paar Minuten noch einmal versuchen."),
        PostfachVerwaltungFailure.OrdnerNichtGefunden => new(
            "Ordner nicht gefunden",
            "Diesen Ordner gibt es im Postfach nicht (mehr). Bitte die Liste der Ordner neu laden und einen wählen."),
        PostfachVerwaltungFailure.OrdnerVergeben => new(
            "Ordner schon vergeben",
            "Dieser Ordner gehört schon einem anderen Mandanten oder ist ein gemeinsamer Ordner. Bitte ihn dort zuerst lösen oder einen anderen Ordner wählen."),
        PostfachVerwaltungFailure.Ungueltig => new(
            "Nicht übernommen",
            "Bitte einen Ordner wählen; „Abholen ab“ ist heute oder ein früherer Tag."),
        PostfachVerwaltungFailure.SprachmodellFehlt => new(
            "Sprachmodell fehlt",
            SammelordnerOhneSprachmodell),
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Unknown failure."),
    };

    /// <summary>Why no shared folder can be set up: the judgement per attachment needs the language model.</summary>
    public const string SammelordnerOhneSprachmodell =
        "Ein gemeinsamer Ordner braucht das Sprachmodell (Assistent), das je Anhang beurteilt, ob er ein Beleg ist und zu welchem Mandanten er gehört. Bitte zuerst den Assistenten einrichten; wie das geht, steht in docs/ASSISTENT.md.";

    /// <summary>What the order of the Mandanten of a shared folder means, for the page.</summary>
    public const string SammelordnerReihenfolge =
        "Der erste Mandant in der Reihenfolge trägt den Verbrauch des Sprachmodells für diesen Ordner.";

    /// <summary>When nobody can decide what waits in a shared folder.</summary>
    public const string SammelordnerNiemandFuerAlle =
        "Niemand ist allen Firmen dieses Ordners zugeordnet; was auf eine Zuordnung wartet, kann derzeit niemand entscheiden.";

    /// <summary>When setting up a shared folder lacks a folder, a Mandant or a valid day.</summary>
    public static readonly PostfachVerwaltungFehlertext SammelordnerUnvollstaendig = new(
        "Nicht übernommen",
        "Bitte einen Ordner und mindestens einen Mandanten wählen; „Abholen ab“ ist heute oder ein früherer Tag.");

    /// <summary>The sentences about a shared folder that needs attention, or null.</summary>
    public static string? SammelordnerHinweis(string? letzterFehler, bool niemandFuerAlle) =>
        (OrdnerHinweis(letzterFehler), niemandFuerAlle) switch
        {
            (null, false) => null,
            (null, true) => SammelordnerNiemandFuerAlle,
            ({ } fehler, false) => fehler,
            ({ } fehler, true) => $"{SammelordnerNiemandFuerAlle} {fehler}",
        };
}
