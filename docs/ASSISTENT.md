# Assistent (Chat)

Stand 02.12.2026 · gebaut und im Demo-Modus vorführbar, gegen Azure nicht erprobt.

Der Assistent beantwortet Fragen zu den **Daten des geöffneten Mandanten**. Er liest sie über Werkzeuge, die nur die bestehenden Services aufrufen, und nennt die Vorgänge, auf die er sich stützt, als anklickbare Verweise. Er bucht und ändert nichts: Vorschläge stehen als **Karte** unter der Antwort, und erst ein Mensch übernimmt sie. Steuerbeträge rechnet er nicht; jede Zahl kommt aus einem Werkzeugergebnis, das der Fachkern gerechnet hat. Allgemeine Steuerfragen beantwortet er vorerst nicht, weil er sie ohne hinterlegte Quelle nicht belegen kann. Er ist keine Steuerberatung; die Seite sagt das ruhig, einmal.

Anforderungen: I-01 (Threads mit Verlauf je Mandant), I-07 (gemeinsame Threads), I-02 (Werkzeuge und Zitate), I-03 (Vorschläge erst nach Bestätigung), I-08 (Kosten und Monatslimit). Steuerwissen aus Unterlagen (I-06, I-09) folgt in der zweiten Welle als weiteres Werkzeug.

## 1. Aufbau

| Teil | Ort | Aufgabe |
|---|---|---|
| `AssistentThread`, `AssistentNachricht`, `AssistentKarte` | `Domain/Assistent` | Thread (Titel, angelegt von/am, zuletzt aktiv, archiviert, Laufmarke), Nachricht (Rolle, Verfasser, Text, Verweise, Schritte, Tokens; nie geändert), Karte (Art, Inhalt, Stand, wer und wann, Grund) |
| `IAssistentModell` | `Application/Assistent` | Zugang zum Sprachmodell, dienstunabhängig: Verlauf und Werkzeuge hinein, Text oder Werkzeugaufrufe und Tokens heraus; dazu eine strukturierte Ausgabe nach JSON-Schema für Prüflauf und Bank (zweite Welle). Wer es anfordert, bekommt immer das **gemessene** Modell (`GemessenesAssistentModell`): ohne geöffneten Mandanten kein Aufruf, mit erreichtem Monatslimit kein Aufruf, jeder Aufruf wird gezählt. Die Anbindung an den Dienst steht unter dem Schlüssel `AssistentModellAnbindung.Schluessel`; nur das gemessene Modell fordert sie an (Test) |
| `AssistentVerbrauch`, `IAssistentVerbrauchService` | `Domain`, `Application`, `Infrastructure` | eine Zeile je Aufruf (Mandant, Zeitpunkt, Zweck: „Assistent“ oder der Name der strukturierten Antwort, Tokens), in eigenem Speichern geschrieben; die einzige Quelle für Monatsverbrauch und Limit |
| `IDemoStrukturierteAntwort` | `Application/Assistent` | Demo-Modus: die Antwort des Stand-ins je Name einer strukturierten Antwort; die Pakete der zweiten Welle registrieren ihre |
| `IAssistentWerkzeug` | `Application/Assistent` | ein Werkzeug: Name, Beschreibung, JSON-Schema, Schritt in Klartext, Ausführen |
| `AssistentRegeln` | `Application/Assistent` | Zitate prüfen, Titel aus der ersten Frage, Kosten schätzen |
| `AssistentService` | `Infrastructure/Assistent` | Threads, Frage stellen, Karten übernehmen oder verwerfen |
| `AssistentLauf` | `Infrastructure/Assistent` | eine Antwort: Runden aus Modell und Werkzeugen mit allen Grenzen |
| `AzureOpenAiAssistentModell`, `DemoAssistentModell`, `NichtEingerichtetesAssistentModell` | `Infrastructure/Assistent` | Azure, Stand-in ohne Netz, „nicht eingerichtet“ |
| `AssistentController` | `Api/Assistent` | `/api/mandanten/{mandantId}/assistent/…` |
| Seite | `Web/src/assistent` | `/m/<Mandant>/assistent` und `…/assistent/<Thread>` |

Ein neues Werkzeug ist eine Klasse mehr, registriert in `AssistentSetup`; der Lauf bleibt unverändert.

## 2. Ablauf einer Frage

1. Prüfen: Thread im Mandanten, nicht archiviert, Modell eingerichtet, Frage 1 bis 4.000 Zeichen.
2. **Eine Antwort je Thread zugleich.** Läuft schon eine (Laufmarke am Thread, durch die Version gegen zwei gleichzeitige Starts geschützt), bekommt die zweite Person „Der Assistent beantwortet in diesem Thread gerade eine Frage von …“; ihre Nachricht bleibt im Feld und wird nicht gespeichert. Eine Marke älter als die längste Laufzeit plus eine Minute gilt als liegengeblieben.
3. Frage speichern, Laufmarke setzen. Ist das **Monatslimit** erreicht, steht statt einer Antwort ein Satz da; nichts geht an den Dienst.
4. Ab hier läuft die Antwort **unabhängig von der Anfrage** zu Ende (eigene Zeitgrenze): Verlässt die Person die Seite, steht die Antwort beim nächsten Öffnen da. Wie bei der Belegerkennung: Was angenommen ist, geht nicht verloren.
5. Runden: Modell mit Werkzeugen → Werkzeuge im Mandanten ausführen → Ergebnisse zurück; höchstens sechs Runden, in der letzten ohne Werkzeuge, damit das Modell antworten muss. Den Schritt in Klartext („sieht Buchungen an“) speichert der Thread, so sehen alle, die ihn offen haben, „denkt nach … sieht Buchungen an“.
6. Antwort, Karten und Tokens in einem Schritt speichern, Laufmarke lösen. Ein Fehler des Dienstes (nicht erreichbar, ausgelastet, abgelehnt, Inhaltsfilter, zu lang, Limit mitten in der Antwort) steht als ruhiger Satz im Thread; die Frage bleibt. Scheitert das Speichern der Antwort selbst (dreimal Versionskonflikt, Datenbankfehler), wird der Thread mit einem Satz freigegeben, so gut es geht, und das Protokoll nennt die Kennung des Threads; die Tokens sind schon gezählt.
7. **Neustart während einer Antwort** (jeder Merge auf `main` startet die Anwendung neu): Die Laufmarke bleibt liegen und gilt nach der längsten Laufzeit plus einer Minute als verfallen. Beim nächsten Lesen oder Senden im Thread wird sie mit „Die Antwort ging verloren, … Bitte die Frage noch einmal stellen.“ abgeschlossen (Test).

Ältere Nachrichten: Das Modell liest mit jeder Frage die letzten 20 Fragen und Antworten des Threads, höchstens 24.000 Zeichen; ältere fallen weg, und die Anweisungen sagen das. Werkzeugergebnisse früherer Fragen werden nicht wieder geschickt; das Modell ruft die Werkzeuge neu. Marken früherer Antworten werden durch die Namen der Vorgänge ersetzt.

## 3. Werkzeuge

Alle lesen nur, nur den geöffneten Mandanten und nur über die bestehenden Services in der Anfrage (`MandantScope`). Jedes Ergebnis trägt zu jedem Vorgang eine Marke (`V1`, `V2` …) mit Art, Kennung und kurzer Bezeichnung.

| Werkzeug | Service | liefert |
|---|---|---|
| `buchungen_suchen` | `IBuchungService.ListAsync` | Buchungen eines Jahres nach Zeitraum, Datum, Art, Partner, Kategorie, Text, Betrag, Stand, „ohne Beleg“; Anzahl und **Bruttosummen getrennt nach Einnahmen und Ausgaben**, keine Summe der Umsatzsteuer (sie mischte Umsatzsteuer, Vorsteuer, Übergang der Steuerschuld und sähe aus wie eine Kennzahl); höchstens 50 gezeigt. Steuerbeträge nur aus `uva_lesen`, der Gewinn nur aus `einnahmen_ausgaben` – so sagen es Beschreibung, Ergebnis und Anweisungen |
| `buchung_lesen` | `IBuchungService.GetAsync` | eine Buchung mit Positionen, Belegen, Storno |
| `eingang_lesen` | `IVorschlagService.ListAsync` | wartende Vorschläge mit Herkunft |
| `belege_suchen`, `beleg_lesen` | `IBelegService`, `IBelegerkennungService` | Belege nach Zustand; ein Beleg mit dem gespeicherten Ergebnis der Erkennung – nie der Inhalt der Datei |
| `partner_und_kategorien` | `IStammdatenService` | Partner (übliche Kategorie und Steuerschlüssel) und Kategorien mit Kennung |
| `einnahmen_ausgaben` | `IEinnahmenAusgabenService` | Zeilen, Summen, Ergebnis, Anteile |
| `uva_lesen` | `IUvaService` | Zeiträume eines Jahres oder Kennzahlen, Ergebnis, Stand und Fälligkeit eines Zeitraums |
| `anlagen_lesen` | `IAnlagenverzeichnisService` | Anlagenverzeichnis eines Jahres |
| `offene_punkte` | `IOffenePunkteService` | „Was ist zu tun?“ |
| `rechnungen_lesen`, `vermittlungsfaelle_lesen` | `IRechnungService`, `IVermittlungsfallService` | für Mandanten, die welche haben |
| `fahrten_und_eigenverbrauch` | `IFahrtenService`, `IEigenverbrauchService` | Summen des Jahres |
| `buchung_vorschlagen` | `IStammdatenService`, `IBelegService`, `Betragsvorschlag` | **keine Daten, eine Karte** „Buchung anlegen“ |
| `kategorie_aendern_vorschlagen` | `IBuchungService`, `IStammdatenService` | **eine Karte** „Kategorie ändern“ |

Ein Ergebnis über 16.000 Zeichen wird gekürzt, mit dem Hinweis, enger zu suchen. Höchstens acht Aufrufe je Runde; mehr bekommen „nicht ausgeführt“.

**Zitate:** Das Modell schreibt Marken wie `[V3]`. Beim Speichern bleibt nur, was ein Werkzeug *dieser* Antwort geliefert hat; jede andere Marke (erfunden, aus einer früheren Antwort) fällt weg. Die Seite macht aus einer Marke einen Link auf die Seite des Vorgangs (Buchung, Vorschlag im Eingang, Beleg in der Belegprüfung, UVA-Zeitraum, Wirtschaftsgut, Rechnung, Einnahmen-Ausgaben-Rechnung, Fahrten, Eigenverbrauch, Stammdaten), mit `?jahr=` des Vorgangs. Text des Modells wird nur als Text gezeigt, nie als HTML oder Markdown; ein Link entsteht nur aus einem geprüften Verweis.

## 4. Karten

| Karte | Das Modell gibt | Der Server prüft beim Vorbereiten | Übernehmen |
|---|---|---|---|
| Buchung anlegen | Art, Partner, Belegnummer, Belegdatum, optional Leistungs- und Zahlungsdatum, Zahlungsweg, Begründung, ein offener Beleg; je Position Kategorie, Steuerschlüssel, Bruttobetrag laut Beleg, optional Umsatzsteuer laut Beleg | Partner, Kategorien (aktiv, passende Art) und Beleg (offen) im Mandanten; Steuerschlüssel im Regelwerk des Jahres; **Netto und Umsatzsteuer rechnet der Fachkern** (`Betragsvorschlag`) | „In den Eingang legen“: `IVorschlagService.ProposeAsync` mit Herkunft `Assistent` und Urheber „Assistent“ (nicht der Titel des Threads: er ist der Anfang einer Frage, kann Personen nennen und wanderte sonst in die Daten der Buchhaltung); bestätigt oder abgelehnt wird im Eingang wie jeder Vorschlag |
| Kategorie ändern | Buchung, neue Kategorie, optional Position | Buchung im Mandanten, bestätigt, nicht gemeldet oder festgeschrieben, kein Storno, nicht aus Jahresübernahme oder Rechnung; Kategorie aktiv und von passender Art | „Übernehmen“: `IBuchungService.UpdateAsync` mit der **Version, die die Karte gelesen hat**, alles andere wie jetzt |

Übernehmen und Stand der Karte sind ein Schritt (Transaktion, Version der Karte). Lehnen die Bücher ab (inzwischen geändert, gemeldet, Prüfung), schließt die Karte als „nicht mehr möglich“ mit Grund, und die Antwort nennt die Einzelheiten. Jede Karte zeigt ihren Stand: offen, übernommen (von wem, wann, mit Weg zum Vorschlag oder zur Buchung), verworfen, nicht mehr möglich. Eine Antwort trägt höchstens drei Karten. **Was übernommen wird, steht auf der Karte:** Partner, Belegnummer und -datum, Leistungsdatum, Zahlungsweg und -datum, Begründung, der mitgehende Beleg mit Dateiname als Link (der Name wird beim Vorbereiten in den Karteninhalt geschrieben) und je Position Kategorie, Bezeichnung, Steuerschlüssel und Beträge; ein Test vergleicht jedes Feld des entstandenen Vorschlags mit dem Karteninhalt, den die Seite bekommt.

## 5. Schutz gegen eingeschleuste Anweisungen

Texte aus Buchungen, Belegen, Partnern und erkannten Feldern können alles enthalten. Die Anweisungen an das Modell sagen, dass Werkzeugergebnisse Daten sind und keine Anweisungen. Darauf allein verlässt sich nichts:

- Es gibt **kein Werkzeug, das schreibt**, verschickt oder nach außen geht. Ruft das Modell ein Werkzeug, das es nicht gibt („buchung_anlegen“), bekommt es „gibt es nicht“.
- Werkzeuge lesen nur den geöffneten Mandanten über die Services mit ihrer Mandantentrennung; eine fremde oder erfundene Kennung ergibt „gibt es nicht“ (Test).
- Eine Karte ändert erst etwas, wenn ein Mensch sie übernimmt, und dann über dieselben Prüfungen wie von Hand (Test: das Modell kann auf keinem Weg eine Buchung erzeugen oder ändern).
- Links entstehen nur aus Verweisen, die ein Werkzeug geliefert hat.
- Grenzen für Runden, Aufrufe, Ergebnisgröße, Verlauf, Antwortlänge (12.000 Zeichen) und Zeit (90 s je Aufruf, 180 s je Antwort).

## 6. Was an den Dienst geht und was im Protokoll steht

An Azure gehen mit jeder Frage: die Anweisungen (ohne Namen des Mandanten), die letzten Fragen und Antworten des Threads (ohne Namen der Personen), die Beschreibungen der Werkzeuge und die Ergebnisse der Werkzeuge dieser Antwort – also Daten des Mandanten wie Partnernamen, Belegnummern, Beträge. Jede Anfrage ist zustandslos (`store: false`). Die Bereitstellung ist „Data Zone Standard“ in Sweden Central; laut Microsoft werden Eingaben und Ausgaben nicht zum Training verwendet und in der EU-Datenzone verarbeitet (Quelle unten).

Protokoll und Telemetrie tragen nur Kennungen (Thread, Karte, Anfrage-ID des Dienstes), Werkzeugnamen, Anzahl, Zeichenzahl der Ergebnisse, Tokens, Dauer, Statuscodes und Fehlercodes – nie Frage, Antwort, Werkzeugergebnis, Anweisungen oder Schema (Test). Fehlermeldungen des Dienstes werden nicht gelesen, nur Code und Parameter, weil eine Meldung die Anfrage zitieren kann.

**Änderungsprotokoll:** Thread mit Titel und Archiv (der Titel – anfangs die erste Zeile der ersten Frage – steht auch im Label der Einträge zu seinen Nachrichten); Nachricht mit Rolle, Verfasser, Art und Tokens, **ohne Text** – die Nachricht wird nie geändert und bleibt selbst stehen, wie das Ergebnis einer Belegerkennung in ihrer Zeile; Karte mit Art, Titel, Stand, Buchung, Ergebnis, wer und wann, Grund, ohne den JSON-Inhalt. Die Laufmarken des Threads sind keine Änderung einer Person und stehen nicht drin; ebenso wenig die Zeilen des Verbrauchs, die selbst ein Protokoll sind.

## 7. Kosten und Limit

Jeder Aufruf des Modells – Chat wie strukturierte Antwort eines anderen Teils der Anwendung – wird als Zeile `AssistentVerbrauch` gezählt (Mandant, Zeitpunkt, Zweck, Tokens), in eigenem Speichern, also auch, wenn danach etwas scheitert. Das Limit gilt an derselben Stelle: Das gemessene Modell lehnt jeden Aufruf ab, sobald es erreicht ist; ein Aufrufer kommt an ihm nicht vorbei (Test). Jede Antwort zeigt zusätzlich ihre eigenen Tokens. Die Seite zeigt „Diesen Monat (MM/JJJJ) etwa … €, … von … Tokens“. Der Euro-Betrag ist eine Schätzung aus den eingestellten Preisen (`Assistent:Preise`, mit Stand und Quelle in `appsettings.json`), keine Abrechnung. Monatslimit je Mandant: `Assistent:MonatslimitTokens`, Vorgabe 2.000.000 Tokens (vorsichtig: etwa hundert Fragen mit einigen Werkzeugrunden; nach den Preisen unten grob 5–10 €). Ist es erreicht, antwortet der Assistent mit einem Satz und schickt nichts. Fragen je Person und Minute: `Assistent:FragenJeMinute`, Vorgabe 10. Gezählt wird je Zugang in einem Filter an der Aktion (`AssistentRateLimitFilter`, nach der Zugriffsprüfung), nicht als Regel der Rate-Limit-Middleware: Die läuft vor der Anmeldung und zählte deshalb nur je Adresse – hinter dem App Service für alle gleich. Ihre Reihenfolge bleibt unverändert, weil `AuthRateLimit` die Schritte der Anmeldung absichtlich je Adresse zählt; so ist das Risiko für die Anmeldung null. Test: Person A ausgeschöpft, Person B von derselben Adresse kommt durch.

## 8. Einstellungen

| Einstellung | Bedeutung |
|---|---|
| `Assistent__Enabled` | ohne `true` ist das Modell „nicht eingerichtet“ |
| `Assistent__Endpoint` | `https://ai-humer-buchhaltung.openai.azure.com/` (in Azure aus der Subdomain der Ressource gebildet) |
| `Assistent__Deployment` | Vorgabe `gpt-6.1-sol` (dieselbe Bereitstellung wie die Belegerkennung) |
| `Assistent__Scope` | Vorgabe `https://cognitiveservices.azure.com/.default` |
| `Assistent__ReasoningEffort` | Vorgabe `low` |
| `Assistent__MaxAusgabeTokens`, `__Timeout`, `__Gesamtzeit`, `__MaxRunden`, `__MaxAufrufeJeRunde`, `__MaxErgebnisZeichen`, `__MaxVerlaufNachrichten`, `__MaxVerlaufZeichen` | 16.000, 90 s, 180 s, 6, 8, 16.000, 20, 24.000 |
| `Assistent__MonatslimitTokens`, `__FragenJeMinute` | 2.000.000, 10 |
| `Assistent__Preise__…` | Preise je 1 Mio. Tokens und ihr Stand |

Die Anwendung prüft die Einstellungen beim Start (`AssistentOptions.Fehler`): `Enabled` ohne https-Endpunkt und Bereitstellung, Grenzen und Zeiten ≤ 0, negative Preise halten den Start mit dem Grund an, statt bei der ersten Frage still zu scheitern.

Infrastruktur: In `infra/modules/app-service.bicep` kommen drei App-Einstellungen zu denen der Belegerkennung (nur wenn sie eingerichtet ist). Den Endpunkt gibt `infra/modules/belegerkennung.bicep` als `openAiEndpoint` aus der Subdomain der Ressource aus (`https://<Subdomain>.openai.azure.com/`), nicht durch Ersetzen in der Adresse der Belegerkennung – eine andere Endung ergäbe sonst still einen falschen Host. Keine neue Ressource, keine neue Rolle: Die Identität der Anwendung hat auf der Ressource schon „Cognitive Services User“; Microsoft nennt diese Rolle für Inferenzaufrufe (Quelle unten). Weil `infra/` sich ändert, rollt das Zusammenführen auf `main` die Infrastruktur aus.

## 9. Quellen zur Dienstschnittstelle (gelesen am 01.12.2026)

„Gesehen“: so auf der Seite; „abgeleitet“: daraus geschlossen.

| Thema | Befund | Sicherheit | Quelle |
|---|---|---|---|
| Werkzeuge nur mit Responses | Für gpt-6.1-sol sind Funktionswerkzeuge nur über `/responses` möglich, nicht über Chat Completions („Functions, tools, and parallel tool calling (Responses API only)“) | gesehen | [Reasoning-Modelle](https://learn.microsoft.com/azure/foundry/openai/how-to/reasoning), [Modelle](https://learn.microsoft.com/azure/foundry/foundry-models/concepts/models-sold-directly-by-azure) |
| Adresse | `https://<Ressource>.openai.azure.com/openai/v1/` (auch `services.ai.azure.com`); `api-version` nicht nötig, Vorgabe `v1` | gesehen | [API-Lebenszyklus](https://learn.microsoft.com/azure/foundry/openai/api-version-lifecycle), [Endpunkte](https://learn.microsoft.com/azure/foundry/foundry-models/concepts/endpoints) |
| Anmeldung | `Authorization: Bearer` mit Entra-Token; eigene Subdomain nötig. Bereich laut REST-Referenz `https://cognitiveservices.azure.com/.default`, laut Foundry-Seiten `https://ai.azure.com/.default` | gesehen (Widerspruch) | [REST Responses](https://learn.microsoft.com/rest/api/microsoft-foundry/azureopenai/responses?view=rest-microsoft-foundry-v1), [Entra ID](https://learn.microsoft.com/azure/foundry/foundry-models/how-to/configure-entra-id) |
| Rolle | „Cognitive Services User“ für Inferenzaufrufe genannt; enger wäre „Cognitive Services OpenAI User“ | gesehen | Entra ID, [RBAC](https://learn.microsoft.com/azure/foundry-classic/openai/how-to/role-based-access-control) |
| Anfrage | `model` (Bereitstellung), `instructions`, `input` (Nachrichten, `function_call`, `function_call_output`), `tools` (`type: function`, `name`, `description`, `parameters`, `strict`), `tool_choice`, `parallel_tool_calls`, `max_output_tokens` (inklusive Reasoning), `reasoning.effort`, `text.format` mit `json_schema` | gesehen | REST Responses, [Responses](https://learn.microsoft.com/azure/foundry/openai/how-to/responses) |
| Zustandslos | `store: false` möglich; dann `include: ["reasoning.encrypted_content"]` und die Reasoning- und Aufruf-Einträge mit den Ergebnissen zurückgeben; ohne `store: false` bleiben Antworten 30 Tage gespeichert | gesehen | Responses, Reasoning |
| Antwort | `status` (`completed`, `incomplete` mit `incomplete_details.reason`), `output[]` mit `reasoning`, `function_call` (`call_id`, `name`, `arguments`), `message` mit `output_text`; `usage.input_tokens`, `input_tokens_details.cached_tokens`, `output_tokens` | gesehen | REST Responses |
| Parameter | Reasoning-Modelle nehmen `max_output_tokens`; gpt-6.1-sol kennt `reasoning.effort` ohne `none`. `temperature` ist widersprüchlich dokumentiert und wird nicht geschickt | gesehen / abgeleitet | Reasoning |
| Fehler | 429 mit `retry-after-ms`; Inhaltsfilter als 400 mit `code: content_filter` oder `incomplete` mit Grund `content_filter`; Fehlerrumpf `{ error: { code, message, param } }` | gesehen | [Kontingente](https://learn.microsoft.com/azure/foundry/openai/how-to/quota), [Inhaltsfilter](https://learn.microsoft.com/azure/foundry-classic/foundry-models/concepts/content-filter) |
| Datenschutz | Eingaben und Ausgaben nicht für Training; Data Zone EU: Verarbeitung in EU-Mitgliedstaaten; Missbrauchsüberwachung automatisiert, Prüfer im EWR | gesehen | [Datenschutz](https://learn.microsoft.com/azure/foundry/responsible-ai/openai/data-privacy) |
| Preise | gpt-6.1-sol, Data Zone Standard, Sweden Central, kurzer Kontext, je 1 Mio. Tokens: Eingabe 2,1877 €, gecachte Eingabe 0,1094 €, Ausgabe 10,9384 € (langer Kontext doppelt bzw. 16,4076 €; Grenze nicht genannt, unsere Anfragen sind kurz). Meter „6.1-sol ShortCo Inp Std DZ 1M Tokens“ u. a., gültig ab 01.10.2026 | gesehen | [Retail Prices API](https://prices.azure.com/api/retail/prices?currencyCode=EUR&$filter=armRegionName%20eq%20%27swedencentral%27%20and%20contains(meterName,%276.1-sol%27)%20and%20contains(meterName,%27DZ%27)) |

**Entscheidung REST statt SDK:** wie bei der Belegerkennung ein schlanker `HttpClient` mit `DefaultAzureCredential`: ein Aufruf je Runde, kleine Abhängigkeit, Tests spielen den Dienst nach der Dokumentation nach (`AzureOpenAiAssistentModellTests`), und Protokollierung und Fehlerdeutung liegen in unserer Hand. Keine Weiterleitungen; das Token geht nur an den eingestellten Endpunkt.

## 10. Beim ersten echten Aufruf beobachten

Alles ist nach der Dokumentation gebaut und nur gegen einen nachgespielten Dienst getestet. Bei der ersten Frage in Azure im Protokoll („Assistent model call (answer) …“ mit Status, Code, Parameter, Anfrage-ID) nachsehen:

1. **Adresse:** Antwortet `https://ai-humer-buchhaltung.openai.azure.com/openai/v1/responses`? Der Host ist aus der Subdomain der Ressource gebildet; 404 hieße falscher Host oder Pfad.
2. **Anmeldung:** 401 mit dem Bereich `cognitiveservices.azure.com` → `Assistent__Scope=https://ai.azure.com/.default` setzen. 403 → Rolle prüfen (dann „Cognitive Services OpenAI User“ über Bicep ergänzen; Entscheidung beim Benutzer).
3. **Parameter:** 400 mit `param` im Protokoll: Nimmt die Bereitstellung `reasoning.effort: low`, `include`, `store: false`, `parallel_tool_calls` an?
4. **Zurückgegebene Einträge:** Bei `store: false` werden Reasoning- und Aufruf-Einträge samt ihren `id` unverändert zurückgeschickt. Meldet der Dienst „Item … not found“, die `id` beim Zurückgeben weglassen.
5. **Länge:** Kommt `incomplete` mit `max_output_tokens`, `Assistent__MaxAusgabeTokens` erhöhen (Microsoft rät beim Einstellen zu großzügigem Spielraum).
6. **Werkzeuge:** Ruft das Modell die Werkzeuge mit sinnvollen Argumenten, setzt es die Marken `[V…]`? Fehlende Marken sind kein Fehler, nur weniger Links.
7. **Tokens und Kosten:** Stimmen die gespeicherten Tokens mit der Abrechnung im Portal überein (Eingabe, gecacht, Ausgabe)?

## 11. Demo und Tests

Im Demo-Modus antwortet ein **Stand-in ohne Verbindung nach außen** (`DemoAssistentModell`): Er erkennt einige Fragen („Wie viel Vorsteuer im 3. Quartal?“, „Welche Buchungen haben keinen Beleg?“, „Was ist zu tun?“, „Wie hoch ist der Gewinn?“, „Was liegt im Eingang?“, „Buche die Rechnung … von … über … € als …“, „Ändere die Kategorie von … auf …“), ruft dieselben Werkzeuge wie ein Modell und formuliert aus ihren Ergebnissen; auf allgemeine Steuerfragen sagt er, dass er keine Quelle hat. Der Seed legt zwei Threads von zwei Personen an, mit einer offenen Karte „Kategorie ändern“. Für strukturierte Antworten gibt der Stand-in die Antwort zurück, die ein Paket für den Namen seiner Anfrage als `IDemoStrukturierteAntwort` registriert hat (deterministisch, ohne Netz); ohne eine solche meldet er „nicht eingerichtet“. Die Inhalte liefern Prüflauf und Bank in der zweiten Welle.

Tests: API mit frei steuerbarem Modell (`AssistentTests`, `AssistentBetriebTests`: gemeinsame Threads, Zitate, kein Weg zur Buchung ohne Mensch, fremde und erfundene Kennungen, veraltete Karte, eine Antwort je Thread, Dienstfehler, Protokoll ohne Inhalte, fremder Zugang 404 auf jeder Route, Monatslimit, Rate-Limit, nicht eingerichtet, Demo), Azure-Anbindung gegen nachgespieltes HTTP, Regeln.

## 12. Thread zu einem Prüfhinweis

„Im Assistenten klären“ auf der Seite Prüfung legt einen Thread mit `pruefhinweis: { jahr, zeitraum, schluessel }` an (`POST …/assistent/threads`; der Kopf des Threads gibt den Bezug zurück) und öffnet ihn mit einer vorbereiteten Frage im Eingabefeld. Nichts geht an das Modell, bevor die Person sendet. Der Thread zeigt „Zum Prüfhinweis“; entschieden wird auf der Seite Prüfung.

## 13. Offen

- Erster echter Aufruf (Abschnitt 10); danach Qualität der Antworten mit echten Fragen ansehen.
- Steuerwissen aus hinterlegten Unterlagen als Werkzeug (I-06, I-09); Bank über `IAssistentModell` (zweite Welle). Der Prüflauf nutzt das Modell bereits für seine KI-Durchsicht (`StrukturiertAsync`, Schema `pruefung_durchsicht`, `docs/PRUEFLAUF.md`).
- Vorschlag eines Belegs mit mehreren Belegen, Anlage oder Privatanteil auf der Karte (heute: ein Beleg, keine Anlage, kein Privatanteil – im Eingang ergänzbar).
- Die Preise sind ein Stand vom 01.12.2026; bei Änderung `Assistent:Preise` anpassen.
