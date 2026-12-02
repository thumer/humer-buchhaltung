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

    /// <summary>The first sentences of the best section, with its citation; or the plain statement that it is not supported.</summary>
    private static string AusUnterlagen(JsonElement wissen, int jahr)
    {
        var treffer = Liste(wissen, "treffer").FirstOrDefault();
        if (treffer.ValueKind != JsonValueKind.Object)
        {
            return $"Dazu steht in den hinterlegten Unterlagen für {jahr} nichts. Ich kann es deshalb nicht belegen und beantworte es nicht aus eigenem Wissen; bitte die Steuerberatung fragen.";
        }

        var text = Text(treffer, "text") ?? string.Empty;
        var saetze = Saetze().Matches(text).Select(satz => satz.Value.Trim()).Take(2);
        return $"Laut [{Text(treffer, "verweis")}]: {string.Join(" ", saetze)} Das steht so in der hinterlegten Unterlage; es ist keine Steuerberatung.";
    }

    [GeneratedRegex(@"[^.!?]+[.!?]")]
    private static partial Regex Saetze();

    private const string Hilfe =
        "Im Demo-Modus antwortet ein Stand-in ohne Sprachmodell auf einige Beispielfragen: „Wie viel Vorsteuer im 3. Quartal?“, " +
        "„Welche Buchungen haben keinen Beleg?“, „Was ist zu tun?“, „Wie hoch ist der Gewinn?“, „Was liegt im Eingang?“, " +
        "„Buche die Rechnung RE-2026-0301 von Elektro Probe über 240 € als Wartung und Reinigung“ oder " +
        "„Ändere die Kategorie von RE-2026-0262 auf Wartung und Reinigung“, und aus den hinterlegten Beispiel-Unterlagen " +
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

    private static DateOnly Heute(string anweisungen) =>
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

    [GeneratedRegex(@"wie hoch ist die|grenze|darf ich|absetzen|steuersatz|was gilt|ab wann|kleinunternehmer|pauschal")]
    private static partial Regex AllgemeineSteuerfrage();
}
