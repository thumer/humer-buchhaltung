using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumerBuchhaltung.Application.Assistent;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// Demo mode only: a stand-in for the language model without any connection outside. It recognises a few kinds of
/// questions, calls the tools a model would call, and words its answer from their results – deterministic, so that the
/// demo, the browser check and the tests run without a network. Everything else gets a calm sentence with examples.
/// </summary>
/// <remarks>
/// It goes the same way as the real model: the run offers it the tools, runs the calls it asks for in the open Mandant,
/// and keeps only citations of what the tools returned. It counts tokens roughly (four characters a token), so that the
/// use of the month shows something in the demo.
/// </remarks>
internal sealed partial class DemoAssistentModell(IEnumerable<IDemoStrukturierteAntwort> strukturierte, IOptions<AssistentOptions>? options = null) : IAssistentModell
{
    private static readonly CultureInfo Zahlen = CultureInfo.GetCultureInfo("de-DE");

    public bool IsAvailable => true;

    public string Quelle => "Demo-Stand-in (ohne Sprachmodell)";

    public Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var frage = anfrage.Verlauf.OfType<ModellText>().LastOrDefault(text => text.Rolle == ModellRolle.Person)?.Text ?? string.Empty;
        var ergebnisse = ErgebnisseSeitFrage(anfrage.Verlauf);
        var heute = Heute(anfrage.Anweisungen);
        var schritt = Weiter(frage, frage.ToLowerInvariant(), ergebnisse, heute, anfrage.Werkzeuge.Count > 0);
        var eingabe = (anfrage.Anweisungen.Length + anfrage.Verlauf.Sum(Laenge)) / 4;
        if (schritt.Aufrufe.Count > 0)
        {
            var aufrufe = schritt.Aufrufe.Select((aufruf, index) => new ModellWerkzeugaufruf($"demo-{ergebnisse.Count + index + 1}-{aufruf.Name}", aufruf.Name, aufruf.Argumente)).ToList();
            return Task.FromResult(new ModellAntwort(null, aufrufe, aufrufe, new ModellVerbrauch(eingabe, 0, 40 * aufrufe.Count)));
        }

        return Task.FromResult(new ModellAntwort(schritt.Text, [], [], new ModellVerbrauch(eingabe, 0, (schritt.Text?.Length ?? 0) / 4)));
    }

    /// <summary>The answer a part of the application registered for this kind of structured answer; without one „not set up“.</summary>
    public Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var antwort = strukturierte.FirstOrDefault(entry => entry.SchemaName == anfrage.SchemaName);
        if (antwort is null)
        {
            return Task.FromResult(new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.NichtEingerichtet));
        }

        var json = antwort.Antworten(anfrage);
        return Task.FromResult(new StrukturierteAntwort(json, new ModellVerbrauch((anfrage.Anweisungen.Length + anfrage.Eingabe.Length) / 4, 0, json.Length / 4)));
    }

    /// <summary>
    /// Demo mode: vectors without a network – the words of a text counted into as many buckets as a vector is long (the length
    /// set) by a fixed hash and made unit length. A search by words in the shape of the real one, so that storing, searching
    /// and restoring vectors run as in operation; deterministic for the same text.
    /// </summary>
    public Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var dimensionen = (options?.Value ?? new AssistentOptions()).EmbeddingDimensionen;
        var vektoren = anfrage.Texte.Select(text => DemoVektor(text, dimensionen)).ToList();
        var tokens = anfrage.Texte.Sum(text => text.Length) / 4;
        return Task.FromResult(new EinbettungsAntwort(vektoren, new ModellVerbrauch(tokens, 0, 0)));
    }

    internal static float[] DemoVektor(string text, int dimensionen)
    {
        var vektor = new float[dimensionen];
        foreach (var wort in Woerter().Matches(text.ToLowerInvariant()).Select(match => Stamm(match.Value)).Where(wort => wort.Length >= 3))
        {
            // FNV-1a: the same bucket in every process, unlike string.GetHashCode.
            var hash = 2166136261u;
            foreach (var zeichen in Encoding.UTF8.GetBytes(wort))
            {
                hash = (hash ^ zeichen) * 16777619u;
            }

            vektor[hash % (uint)dimensionen] += 1f;
        }

        var laenge = Math.Sqrt(vektor.Sum(wert => (double)wert * wert));
        return laenge == 0 ? vektor : [.. vektor.Select(wert => (float)(wert / laenge))];
    }

    /// <summary>A crude German stem, enough that „Pauschale“ and „Pauschalen“ meet.</summary>
    private static string Stamm(string wort)
    {
        foreach (var endung in new[] { "en", "er", "es", "em", "e", "n", "s" })
        {
            if (wort.Length > endung.Length + 3 && wort.EndsWith(endung, StringComparison.Ordinal))
            {
                return wort[..^endung.Length];
            }
        }

        return wort;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Woerter();

    private sealed record Schritt(string? Text, IReadOnlyList<(string Name, string Argumente)> Aufrufe)
    {
        public static Schritt Antwort(string text) => new(text, []);

        public static Schritt Rufe(params (string Name, object Argumente)[] aufrufe) =>
            new(null, [.. aufrufe.Select(aufruf => (aufruf.Name, JsonSerializer.Serialize(aufruf.Argumente)))]);
    }

    /// <summary>The next step for a question: the tools still to call, or the answer from what they returned.</summary>
    private static Schritt Weiter(string frage, string klein, IReadOnlyDictionary<string, JsonElement> ergebnisse, DateOnly heute, bool werkzeugeAngeboten)
    {
        var jahr = Jahr(klein) ?? heute.Year;
        if (!werkzeugeAngeboten && ergebnisse.Count == 0)
        {
            return Schritt.Antwort(Hilfe);
        }

        if (klein.Contains("vorsteuer", StringComparison.Ordinal))
        {
            var quartal = Quartal(klein);
            var zeitraum = quartal is { } q ? $"{jahr}-Q{q}" : null;
            return ergebnisse.TryGetValue("uva_lesen", out var uva)
                ? Schritt.Antwort(Vorsteuer(uva, zeitraum is null))
                : Schritt.Rufe(("uva_lesen", zeitraum is null ? new { jahr } : new { jahr, zeitraum }));
        }

        if (klein.Contains("ohne beleg", StringComparison.Ordinal) || klein.Contains("keinen beleg", StringComparison.Ordinal) || klein.Contains("kein beleg", StringComparison.Ordinal))
        {
            return ergebnisse.TryGetValue("buchungen_suchen", out var treffer)
                ? Schritt.Antwort(OhneBeleg(treffer, jahr))
                : Schritt.Rufe(("buchungen_suchen", new { jahr, ohneBeleg = true, max = 10 }));
        }

        if (klein.StartsWith("buche", StringComparison.Ordinal))
        {
            return Buchen(frage, klein, ergebnisse, heute);
        }

        if (klein.Contains("kategorie", StringComparison.Ordinal) && (klein.Contains("änder", StringComparison.Ordinal) || klein.Contains("aender", StringComparison.Ordinal)))
        {
            return KategorieAendern(frage, klein, ergebnisse);
        }

        if (Auffaelligkeiten().IsMatch(klein))
        {
            var quartal = Quartal(klein);
            return ergebnisse.TryGetValue("pruefhinweise_lesen", out var hinweise)
                ? Schritt.Antwort(FaelltAuf(hinweise))
                : Schritt.Rufe(("pruefhinweise_lesen", quartal is { } q ? new { jahr, zeitraum = $"{jahr}-Q{q}" } : new { jahr }));
        }

        if (Beratungsfrage().IsMatch(klein))
        {
            return Beraten(ergebnisse, jahr, werkzeugeAngeboten);
        }

        if (klein.Contains("zu tun", StringComparison.Ordinal) || klein.Contains("offen", StringComparison.Ordinal) || klein.Contains("frist", StringComparison.Ordinal) && klein.Contains("uva", StringComparison.Ordinal))
        {
            return ergebnisse.TryGetValue("offene_punkte", out var punkte)
                ? Schritt.Antwort(ZuTun(punkte))
                : Schritt.Rufe(("offene_punkte", new { jahr }));
        }

        if (klein.Contains("gewinn", StringComparison.Ordinal) || klein.Contains("ergebnis", StringComparison.Ordinal) || klein.Contains("einnahmen", StringComparison.Ordinal))
        {
            return ergebnisse.TryGetValue("einnahmen_ausgaben", out var rechnung)
                ? Schritt.Antwort(Gewinn(rechnung))
                : Schritt.Rufe(("einnahmen_ausgaben", new { jahr }));
        }

        if (klein.Contains("eingang", StringComparison.Ordinal))
        {
            return ergebnisse.TryGetValue("eingang_lesen", out var eingang)
                ? Schritt.Antwort(Eingang(eingang))
                : Schritt.Rufe(("eingang_lesen", new { }));
        }

        if (AllgemeineSteuerfrage().IsMatch(klein))
        {
            return ergebnisse.TryGetValue("steuerwissen_suchen", out var wissen)
                ? Schritt.Antwort(AusUnterlagen(wissen, jahr))
                : Schritt.Rufe(("steuerwissen_suchen", new { frage, jahr }));
        }

        return Schritt.Antwort(Hilfe);
    }

    /// <summary>
    /// The first sentences of the best section, with its citation; or the plain statement that nothing is there. A real model
    /// may go on from its general knowledge, marked as such; the stand-in has none and says so.
    /// </summary>
    private static string AusUnterlagen(JsonElement wissen, int jahr)
    {
        var treffer = Liste(wissen, "treffer").FirstOrDefault();
        if (treffer.ValueKind != JsonValueKind.Object)
        {
            return $"Dazu steht in den hinterlegten Unterlagen für {jahr} nichts. {OhneEigenesWissen}";
        }

        var text = Text(treffer, "text") ?? string.Empty;
        var saetze = Saetze().Matches(text).Select(satz => satz.Value.Trim()).Take(2);
        return $"Laut [{Text(treffer, "verweis")}]: {string.Join(" ", saetze)} Das steht so in der hinterlegten Unterlage.";
    }

    private const string OhneEigenesWissen =
        "Ein Sprachmodell würde hier gekennzeichnet aus allgemeinem Wissen antworten; der Stand-in der Demo hat keines und nennt nur, was in Daten und Unterlagen steht.";

    [GeneratedRegex(@"[^.!?]+[.!?]")]
    private static partial Regex Saetze();

    private const string Hilfe =
        "Im Demo-Modus antwortet ein Stand-in ohne Sprachmodell auf einige Beispielfragen: „Wie viel Vorsteuer im 3. Quartal?“, " +
        "„Welche Buchungen haben keinen Beleg?“, „Was ist zu tun?“, „Wie hoch ist der Gewinn?“, „Was liegt im Eingang?“, " +
        "„Buche die Rechnung RE-2026-0301 von Elektro Probe über 240 € als Wartung und Reinigung“ oder " +
        "„Ändere die Kategorie von RE-2026-0262 auf Wartung und Reinigung“, „Wo kann ich heuer noch Steuern sparen?“, " +
        "„Was fällt dir in den Buchungen auf?“, und aus den hinterlegten Beispiel-Unterlagen " +
        "„Wie hoch ist die Musterpauschale 2026?“.";

    // --- Answers from tool results -------------------------------------------------------------------

    private static string Vorsteuer(JsonElement uva, bool uebersicht)
    {
        if (Fehler(uva) is { } fehler)
        {
            return $"Das ließ sich nicht lesen: {fehler}";
        }

        if (uebersicht)
        {
            var zeilen = Liste(uva, "zeitraeume").Select(zeitraum =>
                $"{Text(zeitraum, "bezeichnung")}: {Status(Text(zeitraum, "status"))}{ErgebnisText(zeitraum)} [{Text(zeitraum, "verweis")}]");
            return "Die Vorsteuer steht je Zeitraum in Kennzahl 060. Die Zeiträume dieses Jahres: " + string.Join("; ", zeilen) + ". Frag nach einem Quartal, etwa „Vorsteuer im 3. Quartal“.";
        }

        var zeitraumInfo = uva.GetProperty("zeitraum");
        var kennzahl = Liste(uva, "kennzahlen").FirstOrDefault(entry => Text(entry, "nummer") == "060");
        var betrag = kennzahl.ValueKind == JsonValueKind.Object ? Betrag(kennzahl, "steuer") ?? Betrag(kennzahl, "betrag") : null;
        var text = new StringBuilder();
        text.Append(betrag is { } vorsteuer
            ? $"Die Vorsteuer im {Text(zeitraumInfo, "bezeichnung")} beträgt {Euro(vorsteuer)} (Kennzahl 060) [{Text(zeitraumInfo, "verweis")}]."
            : $"Im {Text(zeitraumInfo, "bezeichnung")} gibt es keine Vorsteuer [{Text(zeitraumInfo, "verweis")}].");
        text.Append($" Der Zeitraum ist {Status(Text(zeitraumInfo, "status"))}{ErgebnisText(zeitraumInfo)}");
        text.Append(Text(zeitraumInfo, "status") == "Offen" ? $", fällig am {Datum(Text(zeitraumInfo, "faelligAm"))}." : ".");
        text.Append(" Die Beträge hat der Fachkern gerechnet.");
        return text.ToString();
    }

    private static string OhneBeleg(JsonElement treffer, int jahr)
    {
        if (Fehler(treffer) is { } fehler)
        {
            return $"Das ließ sich nicht lesen: {fehler}";
        }

        var anzahl = Ganzzahl(treffer, "anzahl");
        if (anzahl == 0)
        {
            return $"Alle Buchungen {jahr} haben einen Beleg.";
        }

        var gezeigt = Liste(treffer, "buchungen").Take(6).ToList();
        var buchungen = gezeigt.Select(buchung => $"[{Text(buchung, "verweis")}] {Euro(Betrag(buchung, "brutto") ?? 0m)}");
        var rest = anzahl - gezeigt.Count;
        return $"{anzahl} Buchungen {jahr} haben keinen Beleg{SummenText(treffer)}: " + string.Join("; ", buchungen)
            + (rest > 0 ? $"; und {rest} weitere." : ".") + " Belege lassen sich über „Beleg aufnehmen“ nachreichen.";
    }

    /// <summary>„ (Einnahmen 1,00 € brutto, Ausgaben 2,00 € brutto)“ – the two sides apart, never added together.</summary>
    private static string SummenText(JsonElement treffer)
    {
        if (!treffer.TryGetProperty("summen", out var summen) || summen.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var teile = new List<string>();
        foreach (var (name, label) in new[] { ("einnahmen", "Einnahmen"), ("ausgaben", "Ausgaben") })
        {
            if (summen.TryGetProperty(name, out var seite) && Ganzzahl(seite, "anzahl") > 0)
            {
                teile.Add($"{label} {Euro(Betrag(seite, "brutto") ?? 0m)} brutto");
            }
        }

        return teile.Count == 0 ? string.Empty : $" ({string.Join(", ", teile)})";
    }

    private static string ZuTun(JsonElement punkte)
    {
        if (Fehler(punkte) is { } fehler)
        {
            return $"Das ließ sich nicht lesen: {fehler}";
        }

        var teile = new List<string>();
        var eingang = Ganzzahl(punkte.GetProperty("eingang"), "anzahl");
        if (eingang > 0)
        {
            teile.Add($"{eingang} Vorschläge warten im Eingang");
        }

        var belege = Ganzzahl(punkte.GetProperty("belegeZuPruefen"), "anzahl");
        if (belege > 0)
        {
            teile.Add($"{belege} Belege warten auf die Belegprüfung");
        }

        var ohne = punkte.GetProperty("ohneBeleg");
        if (Ganzzahl(ohne, "anzahl") > 0)
        {
            teile.Add($"{Ganzzahl(ohne, "anzahl")} Buchungen haben keinen Beleg ({Euro(Betrag(ohne, "summe") ?? 0m)})");
        }

        foreach (var frist in Liste(punkte, "fristen").Take(3))
        {
            teile.Add($"{Text(frist, "titel")} bis {Datum(Text(frist, "faelligAm"))}");
        }

        return teile.Count == 0 ? "Gerade ist nichts offen." : "Zu tun: " + string.Join("; ", teile) + ".";
    }

    private static string Gewinn(JsonElement rechnung)
    {
        if (Fehler(rechnung) is { } fehler)
        {
            return $"Das ließ sich nicht lesen: {fehler}";
        }

        return $"Laut Einnahmen-Ausgaben-Rechnung {Ganzzahl(rechnung, "jahr")} [{Text(rechnung, "verweis")}]: Einnahmen {Euro(Betrag(rechnung, "summeEinnahmen") ?? 0m)}, " +
            $"Ausgaben {Euro(Betrag(rechnung, "summeAusgaben") ?? 0m)}, Abschreibung {Euro(Betrag(rechnung, "summeAbschreibung") ?? 0m)}, Ergebnis {Euro(Betrag(rechnung, "ergebnis") ?? 0m)}." +
            (rechnung.TryGetProperty("vollstaendig", out var voll) && voll.ValueKind == JsonValueKind.False ? " Noch nicht vollständig: Es gibt Positionen ohne Zeile." : string.Empty);
    }

    private static string Eingang(JsonElement eingang)
    {
        var anzahl = Ganzzahl(eingang, "anzahl");
        if (anzahl == 0)
        {
            return "Der Eingang ist leer.";
        }

        var liste = Liste(eingang, "vorschlaege").Take(8).Select(vorschlag =>
        {
            var buchung = vorschlag.GetProperty("vorschlag");
            return $"{Text(buchung, "belegnummer")} von {Text(buchung, "partner")} [{Text(buchung, "verweis")}]";
        });
        return $"Im Eingang warten {anzahl} Vorschläge: {string.Join("; ", liste)}.";
    }

    // --- Advice and findings --------------------------------------------------------------------------

    /// <summary>What the stand-in looks for in the Unterlagen for an advice: the topic of the invented instruction of the demo.</summary>
    private const string UnterlagenFrage = "Höhe der Musterpauschale";

    /// <summary>
    /// Advice the way the instructions ask for it: the Steuerprofil first, then the evaluations that fit the kind of Mandant and
    /// the Unterlagen (<see cref="UnterlagenFrage"/>), then numbered points from their results. No rate, limit or rule stands here; what the tools do not say is
    /// not said.
    /// </summary>
    private static Schritt Beraten(IReadOnlyDictionary<string, JsonElement> ergebnisse, int jahr, bool werkzeugeAngeboten)
    {
        if (!ergebnisse.TryGetValue("steuerprofil_lesen", out var profil))
        {
            return Schritt.Rufe(("steuerprofil_lesen", new { jahr }));
        }

        if (Fehler(profil) is { } fehler)
        {
            return Schritt.Antwort($"Das ließ sich nicht lesen: {fehler}");
        }

        var privat = Text(profil, "art") == "Privatperson";
        if (werkzeugeAngeboten && !ergebnisse.ContainsKey("steuerwissen_suchen"))
        {
            return privat
                ? Schritt.Rufe(("veranlagung_lesen", new { jahr }), ("steuerwissen_suchen", new { frage = UnterlagenFrage, jahr }))
                : Schritt.Rufe(
                    ("einnahmen_ausgaben", new { jahr }), ("anlagen_lesen", new { jahr }), ("fahrten_und_eigenverbrauch", new { jahr }), ("steuerwissen_suchen", new { frage = UnterlagenFrage, jahr }));
        }

        var punkte = new List<string>();
        var genutzt = new List<string>();
        var angesehen = privat
            ? BeratenPrivat(Ergebnis(ergebnisse, "veranlagung_lesen"), jahr, punkte, genutzt)
            : BeratenBetrieb(Ergebnis(ergebnisse, "einnahmen_ausgaben"), Ergebnis(ergebnisse, "anlagen_lesen"), Ergebnis(ergebnisse, "fahrten_und_eigenverbrauch"), punkte, genutzt);
        if (Objekt(profil, "kleinunternehmer") is { } zaehler && Betrag(zaehler, "bisZurGrenze") is > 0m and { } frei)
        {
            punkte.Add($"Kleinunternehmergrenze: Der Umsatz {jahr} liegt laut Steuerprofil bei {Euro(Betrag(zaehler, "umsatz") ?? 0m)}, bis zur Grenze von {Euro(Betrag(zaehler, "umsatzgrenze") ?? 0m)} fehlen {Euro(frei)}.");
        }

        var text = new StringBuilder($"Angesehen habe ich für {jahr} das Steuerprofil{angesehen}.");
        text.Append(punkte.Count == 0 ? "\n\nDarin steht gerade nichts, das offen wäre." : "\n\n" + string.Join("\n", punkte.Select((punkt, index) => $"{index + 1}. {punkt}")));
        if (genutzt.Count > 0)
        {
            text.Append("\n\nSchon berücksichtigt: ").Append(string.Join(" ", genutzt));
        }

        if (Liste(Ergebnis(ergebnisse, "steuerwissen_suchen"), "treffer").FirstOrDefault() is { ValueKind: JsonValueKind.Object } treffer)
        {
            var saetze = Saetze().Matches(Text(treffer, "text") ?? string.Empty).Select(satz => satz.Value.Trim()).Take(2);
            text.Append($"\n\nDazu aus den Unterlagen [{Text(treffer, "verweis")}]: {string.Join(" ", saetze)}");
        }

        return Schritt.Antwort(text.Append("\n\n").Append(OhneEigenesWissen).ToString());
    }

    private static string BeratenBetrieb(JsonElement rechnung, JsonElement anlagen, JsonElement fahrtenUndStrom, List<string> punkte, List<string> genutzt)
    {
        if (Objekt(fahrtenUndStrom, "fahrten") is { } fahrten && fahrten.TryGetProperty("summen", out var summen) && Betrag(summen, "betrag") is > 0m and { } kilometergeld)
        {
            var satz = $"{Euro(kilometergeld)} für {Ganzzahl(summen, "anzahl")} Fahrten [{Text(fahrten, "verweis")}]";
            if (fahrten.TryGetProperty("uebernommen", out _))
            {
                genutzt.Add($"Kilometergeld {satz}.");
            }
            else
            {
                punkte.Add($"Kilometergeld: Die Fahrtenliste ergibt {satz}, ist aber noch nicht in die Buchhaltung übernommen. Bis dahin zählt es nicht als Ausgabe.");
            }
        }

        var beleg = Text(rechnung, "verweis");
        if (Ganzzahl(rechnung, "nichtZugeordnet") is > 0 and var ohneZeile)
        {
            punkte.Add($"{ohneZeile} Posten haben keine Zeile in der Einnahmen-Ausgaben-Rechnung und zählen deshalb nicht im Ergebnis [{beleg}]. Bitte zuordnen.");
        }

        if (Ganzzahl(rechnung, "nichtBezahlt") is > 0 and var unbezahlt)
        {
            punkte.Add($"{unbezahlt} Buchungen sind nicht als bezahlt eingetragen und zählen noch nicht im Ergebnis [{beleg}]. Bitte den Zahlungstag prüfen und nachtragen.");
        }

        if (Ganzzahl(rechnung, "vorschlaegeImEingang") is > 0 and var wartend)
        {
            punkte.Add($"{wartend} Vorschläge warten im Eingang und zählen erst, wenn sie bestätigt sind [{beleg}].");
        }

        if (Objekt(fahrtenUndStrom, "eigenverbrauch") is { } strom && strom.TryGetProperty("uebernommen", out var uebernommen) && uebernommen.ValueKind == JsonValueKind.False)
        {
            punkte.Add($"Der Eigenverbrauch ist berechnet, aber noch nicht in die Buchhaltung übernommen [{Text(strom, "verweis")}].");
        }

        foreach (var anlage in Liste(anlagen, "endetBald").Take(3))
        {
            punkte.Add($"Die Abschreibung von [{Text(anlage, "verweis")}] endet mit {Text(anlage, "letztesJahr")}; danach fällt diese Ausgabe weg.");
        }

        if (Betrag(rechnung, "grundfreibetrag") is > 0m and { } grundfreibetrag)
        {
            genutzt.Add($"Grundfreibetrag {Euro(grundfreibetrag)} laut Fachkern [{beleg}].");
        }

        return $", die Einnahmen-Ausgaben-Rechnung{(beleg is null ? string.Empty : $" [{beleg}]")}, das Anlagenverzeichnis, Fahrten und Eigenverbrauch";
    }

    private static string BeratenPrivat(JsonElement veranlagung, int jahr, List<string> punkte, List<string> genutzt)
    {
        if (Fehler(veranlagung) is { } fehler)
        {
            punkte.Add($"Die Arbeitnehmerveranlagung ließ sich nicht lesen: {fehler}");
            return string.Empty;
        }

        var beleg = Text(veranlagung, "verweis");
        foreach (var hinweis in Liste(veranlagung, "hinweise").Take(5))
        {
            punkte.Add($"{Text(hinweis, "text")} [{Text(hinweis, "verweis") ?? beleg}]");
        }

        if (veranlagung.TryGetProperty("nichtBezahlt", out var offen) && Ganzzahl(offen, "anzahl") is > 0 and var unbezahlt)
        {
            punkte.Add($"{unbezahlt} Buchungen sind nicht als bezahlt eingetragen und zählen noch nicht [{beleg}].");
        }

        if (veranlagung.TryGetProperty("buchungenOhneZeile", out var ohne) && Ganzzahl(ohne, "anzahl") is > 0 and var ohneZeile)
        {
            punkte.Add($"{ohneZeile} Buchungen haben eine Kategorie ohne Zeile der Veranlagung und zählen nicht ({Euro(Betrag(ohne, "summe") ?? 0m)}) [{beleg}].");
        }

        var leer = Liste(veranlagung, "zeilenOhneBetrag").Select(zeile => zeile.GetString()).OfType<string>().Take(6).ToList();
        if (leer.Count > 0)
        {
            punkte.Add($"Ohne Betrag sind bisher unter anderem: {string.Join(", ", leer)} [{beleg}]. Gibt es dazu Belege für {jahr}?");
        }

        foreach (var gruppe in Liste(veranlagung, "gruppen").Where(gruppe => Betrag(gruppe, "betrag") is > 0m && Text(gruppe, "gruppe") != "Einkuenfte"))
        {
            genutzt.Add($"{GruppenName(Text(gruppe, "gruppe"))} {Euro(Betrag(gruppe, "betrag") ?? 0m)} [{beleg}].");
        }

        return $" und die Arbeitnehmerveranlagung [{beleg}]";
    }

    private static string GruppenName(string? gruppe) => gruppe switch
    {
        "AussergewoehnlicheBelastungen" => "Außergewöhnliche Belastungen",
        _ => gruppe ?? "?",
    };

    /// <summary>The most urgent hints of the Prüfung with their Vorgänge; the rest as a number.</summary>
    private static string FaelltAuf(JsonElement pruefung)
    {
        if (Fehler(pruefung) is { } fehler)
        {
            return $"Das ließ sich nicht lesen: {fehler}";
        }

        var beleg = Text(pruefung, "verweis");
        var offen = Ganzzahl(pruefung.GetProperty("anzahl"), "offen");
        if (offen == 0)
        {
            return $"Die Prüfung findet nichts Offenes [{beleg}].";
        }

        var gezeigt = Liste(pruefung, "hinweise").Take(6).ToList();
        var zeilen = gezeigt.Select((hinweis, index) =>
        {
            var marken = Liste(hinweis, "vorgaenge").Select(vorgang => Text(vorgang, "verweis")).OfType<string>().Take(3).Select(marke => $"[{marke}]");
            return $"{index + 1}. {SchwereText(Text(hinweis, "schwere"))} – {Text(hinweis, "titel")}: {Text(hinweis, "text")} {string.Join(" ", marken)}".TrimEnd();
        });
        return $"Die Prüfung hat {(offen == 1 ? "einen offenen Hinweis" : $"{offen} offene Hinweise")} [{beleg}]"
            + (offen > gezeigt.Count ? $"; die {gezeigt.Count} wichtigsten:" : ":")
            + "\n\n" + string.Join("\n", zeilen);
    }

    private static string SchwereText(string? schwere) => schwere switch
    {
        "Fehler" => "Fehler",
        "BitteAnsehen" => "Bitte ansehen",
        _ => "Hinweis",
    };

    // --- Proposals -----------------------------------------------------------------------------------

    private static Schritt Buchen(string frage, string klein, IReadOnlyDictionary<string, JsonElement> ergebnisse, DateOnly heute)
    {
        if (ergebnisse.TryGetValue("buchung_vorschlagen", out var karte))
        {
            return Schritt.Antwort(Fehler(karte) is { } fehler
                ? $"Eine Karte ließ sich nicht vorbereiten. {fehler}"
                : $"Ich habe eine Buchung als Karte vorbereitet ({Euro(Betrag(karte.GetProperty("summe"), "brutto") ?? 0m)} brutto, Netto und Umsatzsteuer vom Fachkern). Gebucht ist nichts: Bitte prüfen und mit „In den Eingang legen“ übernehmen.");
        }

        if (!ergebnisse.TryGetValue("partner_und_kategorien", out var stammdaten))
        {
            return Schritt.Rufe(("partner_und_kategorien", new { }));
        }

        var partner = Bester(Liste(stammdaten, "partner"), klein);
        var kategorie = Bester(Liste(stammdaten, "kategorien"), klein);
        var betrag = BetragAus(frage);
        if (partner is null || kategorie is null || betrag is null)
        {
            return Schritt.Antwort("Dafür brauche ich den Geschäftspartner, den Betrag und die Kategorie, etwa: „Buche die Rechnung RE-2026-0301 von Elektro Probe über 240 € als Wartung und Reinigung“.");
        }

        var art = Text(kategorie.Value, "art") ?? "Ausgabe";
        var schluessel = Text(partner.Value, "ueblicherSteuerschluessel") ?? (art == "Einnahme" ? "USt20" : "VSt20");
        return Schritt.Rufe(("buchung_vorschlagen", new
        {
            art,
            geschaeftspartnerId = Text(partner.Value, "id"),
            belegnummer = Belegnummer().Match(frage) is { Success: true } nummer ? nummer.Value : $"ASS-{heute:yyyyMMdd}",
            belegdatum = (DatumAus(frage) ?? heute).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            positionen = new[] { new { kategorieId = Text(kategorie.Value, "id"), steuerschluessel = schluessel, brutto = betrag } },
        }));
    }

    private static Schritt KategorieAendern(string frage, string klein, IReadOnlyDictionary<string, JsonElement> ergebnisse)
    {
        if (ergebnisse.TryGetValue("kategorie_aendern_vorschlagen", out var karte))
        {
            return Schritt.Antwort(Fehler(karte) is { } fehler
                ? $"Eine Karte ließ sich nicht vorbereiten. {fehler}"
                : $"Ich habe die Änderung der Kategorie von [{Text(karte, "verweis")}] als Karte vorbereitet. Geändert ist nichts: Bitte prüfen und übernehmen oder verwerfen.");
        }

        var nummer = Belegnummer().Match(frage);
        if (!nummer.Success)
        {
            return Schritt.Antwort("Dafür brauche ich die Belegnummer der Buchung und die neue Kategorie, etwa: „Ändere die Kategorie von RE-2026-0262 auf Wartung und Reinigung“.");
        }

        if (!ergebnisse.TryGetValue("buchungen_suchen", out var treffer) || !ergebnisse.TryGetValue("partner_und_kategorien", out var stammdaten))
        {
            return Schritt.Rufe(("buchungen_suchen", new { text = nummer.Value, jahr = Jahr(klein) }), ("partner_und_kategorien", new { }));
        }

        // The Buchung of that number; a Storno that only names it in its text is not meant.
        var buchung = Liste(treffer, "buchungen").FirstOrDefault(entry => Text(entry, "belegnummer") == nummer.Value);
        var ziel = klein.Contains(" auf ", StringComparison.Ordinal) ? klein[(klein.LastIndexOf(" auf ", StringComparison.Ordinal) + 5)..] : klein;
        var kategorie = Bester(Liste(stammdaten, "kategorien"), ziel);
        if (buchung.ValueKind != JsonValueKind.Object || kategorie is null)
        {
            return Schritt.Antwort(buchung.ValueKind != JsonValueKind.Object ? $"Eine Buchung {nummer.Value} finde ich nicht." : "Diese Kategorie finde ich nicht.");
        }

        return Schritt.Rufe(("kategorie_aendern_vorschlagen", new { buchungId = Text(buchung, "id"), kategorieId = Text(kategorie.Value, "id") }));
    }

    /// <summary>The entry whose name stands in the question, the longest such name first.</summary>
    private static JsonElement? Bester(IEnumerable<JsonElement> eintraege, string klein) =>
        eintraege
            .Where(eintrag => Text(eintrag, "name") is { Length: > 2 } name && klein.Contains(name.ToLowerInvariant(), StringComparison.Ordinal))
            .OrderByDescending(eintrag => Text(eintrag, "name")!.Length)
            .Select(eintrag => (JsonElement?)eintrag)
            .FirstOrDefault();

    // --- Reading the conversation --------------------------------------------------------------------

    /// <summary>The results of the tools called since the last question, by tool name (the last call of a tool counts).</summary>
    private static Dictionary<string, JsonElement> ErgebnisseSeitFrage(IReadOnlyList<ModellEintrag> verlauf)
    {
        var start = 0;
        for (var index = verlauf.Count - 1; index >= 0; index--)
        {
            if (verlauf[index] is ModellText { Rolle: ModellRolle.Person })
            {
                start = index + 1;
                break;
            }
        }

        var namen = new Dictionary<string, string>(StringComparer.Ordinal);
        var ergebnisse = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var eintrag in verlauf.Skip(start))
        {
            switch (eintrag)
            {
                case ModellWerkzeugaufruf aufruf:
                    namen[aufruf.AufrufId] = aufruf.Name;
                    break;
                case ModellWerkzeugergebnis ergebnis when namen.TryGetValue(ergebnis.AufrufId, out var name):
                    using (var document = JsonDocument.Parse(ergebnis.Ergebnis))
                    {
                        ergebnisse[name] = document.RootElement.Clone();
                    }

                    break;
            }
        }

        return ergebnisse;
    }

    private static int Laenge(ModellEintrag eintrag) => eintrag switch
    {
        ModellText text => text.Text.Length,
        ModellWerkzeugaufruf aufruf => aufruf.Argumente.Length,
        ModellWerkzeugergebnis ergebnis => ergebnis.Ergebnis.Length,
        ModellRohdaten roh => roh.Json.Length,
        _ => 0,
    };

    /// <summary>Today as the instructions say it (<see cref="AssistentLauf.Anweisungen"/>); a test keeps the two together.</summary>
    internal static DateOnly Heute(string anweisungen) =>
        HeuteIst().Match(anweisungen) is { Success: true } match
        && DateOnly.TryParseExact(match.Groups["datum"].Value, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var datum)
            ? datum
            : new DateOnly(2026, 1, 1);

    private static int? Jahr(string klein) => JahrZahl().Match(klein) is { Success: true } match ? int.Parse(match.Value, CultureInfo.InvariantCulture) : null;

    private static int? Quartal(string klein) =>
        QuartalZahl().Match(klein) is { Success: true } match ? int.Parse(match.Groups["q"].Success ? match.Groups["q"].Value : match.Groups["k"].Value, CultureInfo.InvariantCulture) : null;

    private static decimal? BetragAus(string frage) =>
        EuroBetrag().Match(frage) is { Success: true } match && decimal.TryParse(match.Groups["betrag"].Value.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var betrag) ? betrag : null;

    private static DateOnly? DatumAus(string frage) =>
        DatumText().Match(frage) is { Success: true } match && DateOnly.TryParseExact(match.Value, ["d.M.yyyy", "dd.MM.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var datum) ? datum : null;

    // --- Small readers ------------------------------------------------------------------------------

    /// <summary>What a tool returned, or an element without a value when it was not called.</summary>
    private static JsonElement Ergebnis(IReadOnlyDictionary<string, JsonElement> ergebnisse, string werkzeug) => ergebnisse.GetValueOrDefault(werkzeug);

    private static string? Fehler(JsonElement ergebnis) => Text(ergebnis, "fehler");

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null }
            : null;

    private static decimal? Betrag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null;

    private static int Ganzzahl(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

    private static IEnumerable<JsonElement> Liste(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static JsonElement? Objekt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string Euro(decimal betrag) => betrag.ToString("N2", Zahlen) + " €";

    private static string Datum(string? iso) =>
        DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var datum) ? datum.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : iso ?? "?";

    private static string Status(string? status) => status switch
    {
        "Gemeldet" => "gemeldet",
        "Berichtigt" => "gemeldet und berichtigt",
        _ => "noch offen",
    };

    private static string ErgebnisText(JsonElement zeitraum) =>
        zeitraum.TryGetProperty("ergebnis", out var ergebnis) && ergebnis.ValueKind == JsonValueKind.Object
            ? $", {(Text(ergebnis, "art") == "Gutschrift" ? "Guthaben" : Text(ergebnis, "art"))} {Euro(Betrag(ergebnis, "betrag") ?? 0m)}"
            : string.Empty;

    [GeneratedRegex(@"Heute ist der (?<datum>\d{2}\.\d{2}\.\d{4})")]
    private static partial Regex HeuteIst();

    [GeneratedRegex(@"\b20\d{2}\b")]
    private static partial Regex JahrZahl();

    [GeneratedRegex(@"(?<q>[1-4])\.\s*quartal|\bq(?<k>[1-4])\b")]
    private static partial Regex QuartalZahl();

    [GeneratedRegex(@"(?<betrag>\d{1,3}(?:\.\d{3})*(?:,\d{1,2})?|\d+(?:[.,]\d{1,2})?)\s*(?:€|euro)", RegexOptions.IgnoreCase)]
    private static partial Regex EuroBetrag();

    [GeneratedRegex(@"\b\d{1,2}\.\d{1,2}\.20\d{2}\b")]
    private static partial Regex DatumText();

    [GeneratedRegex(@"\b[A-Z]{1,5}-[A-Z0-9][A-Z0-9/-]*\d\b")]
    private static partial Regex Belegnummer();

    [GeneratedRegex(@"wie hoch ist die|grenze|darf ich|steuersatz|was gilt|ab wann|kleinunternehmer|pauschal")]
    private static partial Regex AllgemeineSteuerfrage();

    [GeneratedRegex(@"steuer[^.?!]*spar|spar[^.?!]*steuer|steuervorteil|steuerlich[^.?!]*(?:vorteil|besser)|absetzen|optimier")]
    private static partial Regex Beratungsfrage();

    [GeneratedRegex(@"auffällig|auffaellig|f(?:ä|ae)llt[^.?!]*\bauf\b|anomalie|plausib|\bprüfung\b|prüfhinweis")]
    private static partial Regex Auffaelligkeiten();
}
