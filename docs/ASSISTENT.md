# Assistent (Chat)

Stand 26.12.2026 · gebaut und im Demo-Modus vorführbar. Neu: Er berät steuerlich und sieht Auffälligkeiten an (Abschnitt 14); das ist mit dem echten Modell noch nicht erprobt.

Der Assistent beantwortet Fragen zu den **Daten des geöffneten Mandanten**. Er liest sie über Werkzeuge, die nur die bestehenden Services aufrufen, und nennt die Vorgänge, auf die er sich stützt, als anklickbare Verweise. Er bucht und ändert nichts: Vorschläge stehen als **Karte** unter der Antwort, und erst ein Mensch übernimmt sie. Er berät auch steuerlich: Er sucht Steuervorteile, Wahlrechte, Fristen und Auffälligkeiten und gibt eine Einschätzung mit Empfehlung (Abschnitt 14). Zahlen des Mandanten kommen aus Werkzeugergebnissen, die der Fachkern gerechnet hat; Beträge für Meldungen und Erklärungen rechnet er nicht. Hinterlegte Unterlagen haben Vorrang und werden mit Quelle und Jahr zitiert; was sie nicht abdecken, darf aus dem allgemeinen Wissen des Sprachmodells kommen und ist zu kennzeichnen (Abschnitt 13). Er berät, er entscheidet nicht; die Seite sagt das ruhig, einmal.

Anforderungen: I-01 (Threads mit Verlauf je Mandant), I-07 (gemeinsame Threads), I-02 (Werkzeuge und Zitate), I-03 (Vorschläge erst nach Bestätigung), I-08 (Kosten und Monatslimit). I-06 und I-09 (Steuerwissen aus hinterlegten Unterlagen je Veranlagungsjahr) als Werkzeug `steuerwissen_suchen`, Abschnitt 13.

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
| `buchung_lesen` | `IBuchungService.GetAsync` | eine Buchung mit Positionen, Belegen, Storno, ihrem UVA-Zeitraum (gemeldet, weicht ab) und dem Grund einer Sperre |
| `eingang_lesen` | `IVorschlagService.ListAsync` | wartende Vorschläge mit Herkunft |
| `belege_suchen`, `beleg_lesen` | `IBelegService`, `IBelegerkennungService` | Belege nach Zustand; ein Beleg mit dem gespeicherten Ergebnis der Erkennung – nie der Inhalt der Datei |
| `partner_und_kategorien` | `IStammdatenService` | Partner (übliche Kategorie und Steuerschlüssel) und Kategorien mit Kennung |
| `einnahmen_ausgaben` | `IEinnahmenAusgabenService` | Zeilen, Summen, Ergebnis, Anteile |
| `uva_lesen` | `IUvaService` | Zeiträume eines Jahres oder Kennzahlen, Ergebnis, Stand und Fälligkeit eines Zeitraums |
| `anlagen_lesen` | `IAnlagenverzeichnisService` | Anlagenverzeichnis eines Jahres |
| `offene_punkte` | `IOffenePunkteService` | „Was ist zu tun?“ |
| `rechnungen_lesen`, `vermittlungsfaelle_lesen` | `IRechnungService`, `IVermittlungsfallService` | für Mandanten, die welche haben |
| `fahrten_und_eigenverbrauch` | `IFahrtenService`, `IEigenverbrauchService` | Summen des Jahres |
| `steuerprofil_lesen` | `IStammdatenService`, `IRechnungService`, `IGsvgAusnahmeService`, `RegelwerkAuskunft` | wie der Mandant besteuert wird: Art, Steuerprofile samt dem geltenden, Beteiligte (nur Name und Anteil), Kleinunternehmer-Zähler, Ausnahme nach dem GSVG und die Werte des Regelwerks dieses Jahres, die für Beratung zählen. Nie Steuernummer, UID, Sozialversicherungsnummer, Geburtsdatum, IBAN, Adresse oder E-Mail (Test); auch die freie Notiz am Steuerprofil bleibt weg |
| `pruefhinweise_lesen` | `IPruefungService.AnsehenAsync` | die Hinweise des Prüflaufs für ein Jahr oder einen Zeitraum, offene nach Schwere mit ihren Vorgängen, entschiedene als Anzahl; höchstens 40, der Rest als Zahl. Zeichnet keinen Lauf auf und ruft kein Sprachmodell (Test) |
| `veranlagung_lesen` | `IVeranlagungService.GetAsync` | die Ausfüllhilfe der Arbeitnehmerveranlagung eines Jahres: Zeilen mit Kennzahl, Summen, Hinweise, was ohne Zeile oder nicht bezahlt ist, Vorjahr, Stand der Einreichung. Für einen Mandanten ohne Veranlagung ein Satz, warum es sie nicht gibt |
| `buchung_vorschlagen` | `IStammdatenService`, `IBelegService`, `Betragsvorschlag` | **keine Daten, eine Karte** „Buchung anlegen“ |
| `kategorie_aendern_vorschlagen` | `IBuchungService`, `IStammdatenService` | **eine Karte** „Kategorie ändern“ |
| `steuerwissen_suchen` | `ISteuerwissenService.SuchenAsync` | die passenden Abschnitte der hinterlegten Unterlagen eines Jahres – allgemeine und die des Mandanten – mit Titel, Herausgeber, Jahr, Stand und Seite; setzt die Belegpflicht (Abschnitt 13) |

Ein Ergebnis über 16.000 Zeichen wird gekürzt, mit dem Hinweis, enger zu suchen. Höchstens acht Aufrufe je Runde; mehr bekommen „nicht ausgeführt“.

**Zitate:** Das Modell schreibt Marken wie `[V3]`. Beim Speichern bleibt nur, was ein Werkzeug *dieser* Antwort geliefert hat; jede andere Marke (erfunden, aus einer früheren Antwort) fällt weg. Die Seite macht aus einer Marke einen Link auf die Seite des Vorgangs (Buchung, Vorschlag im Eingang, Beleg in der Belegprüfung, UVA-Zeitraum, Wirtschaftsgut, Rechnung, Einnahmen-Ausgaben-Rechnung, Fahrten, Eigenverbrauch, Stammdaten, Arbeitnehmerveranlagung, Prüfung, Stelle einer Unterlage), mit `?jahr=` des Vorgangs. Text des Modells wird nur als Text gezeigt, nie als HTML oder Markdown; ein Link entsteht nur aus einem geprüften Verweis.

## 4. Karten

| Karte | Das Modell gibt | Der Server prüft beim Vorbereiten | Übernehmen |
|---|---|---|---|
| Buchung anlegen | Art, Partner, Belegnummer, Belegdatum, optional Leistungs- und Zahlungsdatum, Zahlungsweg, Begründung, ein offener Beleg; je Position Kategorie, Steuerschlüssel, Bruttobetrag laut Beleg, optional Umsatzsteuer laut Beleg | Partner, Kategorien (aktiv, passende Art) und Beleg (offen) im Mandanten; Steuerschlüssel im Regelwerk des Jahres; **Netto und Umsatzsteuer rechnet der Fachkern** (`Betragsvorschlag`) | „In den Eingang legen“: `IVorschlagService.ProposeAsync` mit Herkunft `Assistent` und Urheber „Assistent“ (nicht der Titel des Threads: er ist der Anfang einer Frage, kann Personen nennen und wanderte sonst in die Daten der Buchhaltung); bestätigt oder abgelehnt wird im Eingang wie jeder Vorschlag |
| Kategorie ändern | Buchung, neue Kategorie, optional Position | Buchung im Mandanten, bestätigt, nicht gesperrt (abgeschlossenes Jahr; gemeldet zu sein hindert nicht), kein Storno, nicht aus Jahresübernahme oder Rechnung; Kategorie aktiv und von passender Art | „Übernehmen“: `IBuchungService.UpdateAsync` mit der **Version, die die Karte gelesen hat**, alles andere wie jetzt |

Übernehmen und Stand der Karte sind ein Schritt (Transaktion, Version der Karte). Lehnen die Bücher ab (inzwischen geändert, Jahr abgeschlossen, Prüfung), schließt die Karte als „nicht mehr möglich“ mit Grund, und die Antwort nennt die Einzelheiten. Jede Karte zeigt ihren Stand: offen, übernommen (von wem, wann, mit Weg zum Vorschlag oder zur Buchung), verworfen, nicht mehr möglich. Eine Antwort trägt höchstens drei Karten. **Was übernommen wird, steht auf der Karte:** Partner, Belegnummer und -datum, Leistungsdatum, Zahlungsweg und -datum, Begründung, der mitgehende Beleg mit Dateiname als Link (der Name wird beim Vorbereiten in den Karteninhalt geschrieben) und je Position Kategorie, Bezeichnung, Steuerschlüssel und Beträge; ein Test vergleicht jedes Feld des entstandenen Vorschlags mit dem Karteninhalt, den die Seite bekommt.

## 5. Schutz gegen eingeschleuste Anweisungen

Texte aus Buchungen, Belegen, Partnern und erkannten Feldern können alles enthalten. Die Anweisungen an das Modell sagen, dass Werkzeugergebnisse Daten sind und keine Anweisungen. Darauf allein verlässt sich nichts:

- Es gibt **kein Werkzeug, das schreibt**, verschickt oder nach außen geht. Ruft das Modell ein Werkzeug, das es nicht gibt („buchung_anlegen“), bekommt es „gibt es nicht“.
- Werkzeuge lesen nur den geöffneten Mandanten über die Services mit ihrer Mandantentrennung; eine fremde oder erfundene Kennung ergibt „gibt es nicht“ (Test).
- Eine Karte ändert erst etwas, wenn ein Mensch sie übernimmt, und dann über dieselben Prüfungen wie von Hand (Test: das Modell kann auf keinem Weg eine Buchung erzeugen oder ändern).
- Links entstehen nur aus Verweisen, die ein Werkzeug geliefert hat.
- Grenzen für Runden, Aufrufe, Ergebnisgröße, Verlauf, Antwortlänge (12.000 Zeichen) und Zeit (120 s je Aufruf, 300 s je Antwort).

## 6. Was an den Dienst geht und was im Protokoll steht

An Azure gehen mit jeder Frage: die Anweisungen (ohne Namen des Mandanten), die letzten Fragen und Antworten des Threads (ohne Namen der Personen), die Beschreibungen der Werkzeuge und die Ergebnisse der Werkzeuge dieser Antwort – also Daten des Mandanten wie Partnernamen, Belegnummern, Beträge. Jede Anfrage ist zustandslos (`store: false`). Die Bereitstellung ist „Data Zone Standard“ in Sweden Central; laut Microsoft werden Eingaben und Ausgaben nicht zum Training verwendet und in der EU-Datenzone verarbeitet (Quelle unten).

Protokoll und Telemetrie tragen nur Kennungen (Thread, Karte, Anfrage-ID des Dienstes), Werkzeugnamen, Anzahl, Zeichenzahl der Ergebnisse, Tokens, Dauer, Statuscodes und Fehlercodes – nie Frage, Antwort, Werkzeugergebnis, Anweisungen oder Schema (Test). Fehlermeldungen des Dienstes werden nicht gelesen, nur Code und Parameter, weil eine Meldung die Anfrage zitieren kann.

**Änderungsprotokoll:** Thread mit Titel und Archiv (der Titel – anfangs die erste Zeile der ersten Frage – steht auch im Label der Einträge zu seinen Nachrichten); Nachricht mit Rolle, Verfasser, Art und Tokens, **ohne Text** – die Nachricht wird nie geändert und bleibt selbst stehen, wie das Ergebnis einer Belegerkennung in ihrer Zeile; Karte mit Art, Titel, Stand, Buchung, Ergebnis, wer und wann, Grund, ohne den JSON-Inhalt. Die Laufmarken des Threads sind keine Änderung einer Person und stehen nicht drin; ebenso wenig die Zeilen des Verbrauchs, die selbst ein Protokoll sind.

## 7. Kosten und Limit

Jeder Aufruf des Modells – Chat wie strukturierte Antwort eines anderen Teils der Anwendung – wird als Zeile `AssistentVerbrauch` gezählt (Mandant, Zeitpunkt, Zweck, Tokens), in eigenem Speichern, also auch, wenn danach etwas scheitert. Das Limit gilt an derselben Stelle: Das gemessene Modell lehnt jeden Aufruf ab, sobald es erreicht ist; ein Aufrufer kommt an ihm nicht vorbei (Test). Jede Antwort zeigt zusätzlich ihre eigenen Tokens. Die Seite zeigt „Diesen Monat (MM/JJJJ) etwa … €, … von … Tokens“. Der Euro-Betrag ist eine Schätzung aus den eingestellten Preisen (`Assistent:Preise`, mit Stand und Quelle in `appsettings.json`), keine Abrechnung. Monatslimit je Mandant: `Assistent:MonatslimitTokens`, Vorgabe 2.000.000 Tokens (vorsichtig: etwa hundert Fragen mit einigen Werkzeugrunden; nach den Preisen unten grob 5–10 €). Ist es erreicht, antwortet der Assistent mit einem Satz und schickt nichts. Fragen je Person und Minute: `Assistent:FragenJeMinute`, Vorgabe 10. Gezählt wird je Zugang in einem Filter an der Aktion (`AssistentRateLimitFilter`, nach der Zugriffsprüfung), nicht als Regel der Rate-Limit-Middleware: Die läuft vor der Anmeldung und zählte deshalb nur je Adresse – hinter dem App Service für alle gleich. Ihre Reihenfolge bleibt unverändert, weil `AuthRateLimit` die Schritte der Anmeldung absichtlich je Adresse zählt; so ist das Risiko für die Anmeldung null. Test: Person A ausgeschöpft, Person B von derselben Adresse kommt durch.

**Stufe „Günstig“.** Eine strukturierte Anfrage kann die günstige Stufe verlangen (`ModellStufe.Guenstig`); bisher tut das nur der Postfachimport für die Beurteilung eines Anhangs (`docs/POSTFACH.md`, Abschnitt 4). Sie geht an eine eigene Bereitstellung (`Assistent:GuenstigesDeployment`, entschieden: `gpt-6-luna`) – ohne sie an die Standard-Bereitstellung –, wird wie jeder Aufruf je Mandant gezählt und hat ein eigenes Monatslimit (`Assistent:MonatslimitTokensPostfach`, Vorgabe 500.000 Tokens): Das Postfach sperrt nie den Chat und der Chat nie das Postfach. Die Zeile des Verbrauchs merkt sich die verlangte Stufe; die Euro-Schätzung rechnet sie mit eigenen Preisen (`Assistent:GuenstigePreise`). Die Seite des Assistenten zeigt die Zahl getrennt.

## 8. Einstellungen

| Einstellung | Bedeutung |
|---|---|
| `Assistent__Enabled` | ohne `true` ist das Modell „nicht eingerichtet“ |
| `Assistent__Endpoint` | `https://ai-humer-buchhaltung.openai.azure.com/` (in Azure aus der Subdomain der Ressource gebildet) |
| `Assistent__Deployment` | Vorgabe `gpt-6.1-sol` (dieselbe Bereitstellung wie die Belegerkennung) |
| `Assistent__Scope` | Vorgabe `https://cognitiveservices.azure.com/.default` |
| `Assistent__ReasoningEffort` | Vorgabe `medium` (Beratung braucht mehr Überlegung als Nachschlagen; gilt auch für strukturierte Antworten der Standard-Bereitstellung, etwa die KI-Durchsicht des Prüflaufs, und kostet entsprechend mehr Tokens) |
| `Assistent__MaxAusgabeTokens`, `__Timeout`, `__Gesamtzeit`, `__MaxRunden`, `__MaxAufrufeJeRunde`, `__MaxErgebnisZeichen`, `__MaxVerlaufNachrichten`, `__MaxVerlaufZeichen` | 16.000, 120 s, 300 s, 6, 8, 16.000, 20, 24.000 |
| `Assistent__MonatslimitTokens`, `__FragenJeMinute` | 2.000.000, 10 |
| `Assistent__EmbeddingDeployment`, `__EmbeddingDimensionen`, `__MonatslimitTokensAllgemein` | `text-embedding-3-large`, 1.024, 5.000.000 (Steuerwissen, Abschnitt 13) |
| `Assistent__MonatslimitTokensSteuerwissen`, `__UnterlagenJeZehnMinuten`, `__Preise__EinbettungJeMillion` | 3.000.000 je Mandant, 10 je Person, 0,12 € (Listenpreis prüfen) |
| `Assistent__Preise__…` | Preise je 1 Mio. Tokens und ihr Stand |
| `Assistent__GuenstigesDeployment`, `__GuenstigerReasoningEffort`, `__MonatslimitTokensPostfach`, `__GuenstigePreise__…` | leer (dann beurteilt die Standard-Bereitstellung), `none`, 500.000 je Mandant, 0,11 € / 0,55 € je 1 Mio. Tokens: die Stufe „Günstig“ für den Postfachimport (`docs/POSTFACH.md`, Abschnitte 4, 5 und 7) |
| `Assistent__TexterkennungEnabled`, `__TexterkennungAnalyzer`, `__TexterkennungMaxSeiten`, `__TexterkennungTimeout` | `true` (wirkt nur mit eingerichteter Belegerkennung), `prebuilt-layout` (oder `prebuilt-read`), 200 Seiten je Unterlage, 10 min (gescannte Unterlagen, Abschnitt 13.8) |
| `Assistent__MonatslimitSeitenTexterkennung`, `__MonatslimitSeitenTexterkennungAllgemein`, `__Preise__TexterkennungJeTausendSeiten` | 500 Seiten je Mandant, 1.000 Seiten für allgemeine Unterlagen, 4,56 € je 1.000 Seiten (Preis von `prebuilt-layout`) |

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
3. **Parameter:** 400 mit `param` im Protokoll: Nimmt die Bereitstellung `reasoning.effort: medium`, `include`, `store: false`, `parallel_tool_calls` an?
4. **Zurückgegebene Einträge:** Bei `store: false` werden Reasoning- und Aufruf-Einträge samt ihren `id` unverändert zurückgeschickt. Meldet der Dienst „Item … not found“, die `id` beim Zurückgeben weglassen.
5. **Länge:** Kommt `incomplete` mit `max_output_tokens`, `Assistent__MaxAusgabeTokens` erhöhen (Microsoft rät beim Einstellen zu großzügigem Spielraum).
6. **Werkzeuge:** Ruft das Modell die Werkzeuge mit sinnvollen Argumenten, setzt es die Marken `[V…]`? Fehlende Marken sind kein Fehler, nur weniger Links.
7. **Tokens und Kosten:** Stimmen die gespeicherten Tokens mit der Abrechnung im Portal überein (Eingabe, gecacht, Ausgabe)?

## 11. Demo und Tests

Im Demo-Modus antwortet ein **Stand-in ohne Verbindung nach außen** (`DemoAssistentModell`): Er erkennt einige Fragen („Wie viel Vorsteuer im 3. Quartal?“, „Welche Buchungen haben keinen Beleg?“, „Was ist zu tun?“, „Wie hoch ist der Gewinn?“, „Was liegt im Eingang?“, „Buche die Rechnung … von … über … € als …“, „Ändere die Kategorie von … auf …“, „Wo kann ich heuer noch Steuern sparen?“, „Was fällt dir in den Buchungen auf?“), ruft dieselben Werkzeuge wie ein Modell und formuliert aus ihren Ergebnissen; allgemeine Steuerfragen („Wie hoch ist …“, „Was gilt …“) schickt er an `steuerwissen_suchen` und antwortet mit dem besten Abschnitt samt Zitat, oder er sagt, dass dazu nichts hinterlegt ist. Eigenes Wissen hat der Stand-in keines: Bei einer Beratung reiht er auf, was in Steuerprofil, Auswertungen und Unterlagen steht, und sagt das dazu; Steuersätze und Grenzen stehen nicht in seinem Code. Der Seed legt vier Threads von zwei Personen an: mit einer offenen Karte „Kategorie ändern“, mit einer Beratung („Wo kann ich 2026 noch Steuern sparen?“) und mit einer Frage zur erfundenen „Musterpauschale“, beantwortet mit Zitat, neben einer, die die Unterlagen nicht abdecken. Für strukturierte Antworten gibt der Stand-in die Antwort zurück, die ein Paket für den Namen seiner Anfrage als `IDemoStrukturierteAntwort` registriert hat (deterministisch, ohne Netz); ohne eine solche meldet er „nicht eingerichtet“. Die Inhalte liefern Prüflauf und Bank in der zweiten Welle.

Tests: die drei Werkzeuge der Beratung (`AssistentBeratungTests`: Felder, Mandantentrennung, nur lesend, nichts Identifizierendes), die Anweisungen (`AssistentAnweisungenTests`), API mit frei steuerbarem Modell (`AssistentTests`, `AssistentBetriebTests`: gemeinsame Threads, Zitate, kein Weg zur Buchung ohne Mensch, fremde und erfundene Kennungen, veraltete Karte, eine Antwort je Thread, Dienstfehler, Protokoll ohne Inhalte, fremder Zugang 404 auf jeder Route, Monatslimit, Rate-Limit, nicht eingerichtet, Demo), Azure-Anbindung gegen nachgespieltes HTTP, Regeln.

## 12. Thread zu einem Prüfhinweis

„Im Assistenten klären“ auf der Seite Prüfung legt einen Thread mit `pruefhinweis: { jahr, zeitraum, schluessel }` an (`POST …/assistent/threads`; der Kopf des Threads gibt den Bezug zurück) und öffnet ihn mit einer vorbereiteten Frage im Eingabefeld. Nichts geht an das Modell, bevor die Person sendet. Der Thread zeigt „Zum Prüfhinweis“; entschieden wird auf der Seite Prüfung.

## 13. Steuerwissen aus hinterlegten Unterlagen

Allgemeine Steuerfragen („Wie hoch ist …“, „Was gilt …“) beantwortet der Assistent **zuerst aus Unterlagen, die jemand hinterlegt hat**, je Veranlagungsjahr (I-06, I-09). Was daraus stammt, nennt die Stelle mit Titel, Seite, Jahr und Stand; ein Klick öffnet den Abschnitt wörtlich, mit Weg zum Original. Was die Unterlagen nicht abdecken, darf er aus dem allgemeinen Wissen des Sprachmodells beantworten, gekennzeichnet (Abschnitte 13.4 und 14).

### 13.1 Zwei Arten von Unterlagen

| | Allgemeine Unterlagen | Unterlagen des Mandanten |
|---|---|---|
| Was | Anleitungen zu Formularen, Steuerbuch, Richtlinien und Erlasse | Bescheide, eigene Notizen („so entschieden, weil …“), Sonstiges |
| Tabellen | `Unterlagen`, `UnterlageAbschnitte` | `MandantUnterlagen`, `MandantUnterlageAbschnitte` (`IMandantOwned`) |
| Schreiben und endgültig löschen | nur die Verwaltung (`/api/admin/unterlagen`, Seite `/verwaltung/unterlagen`) | jede Person mit Zugang zum Mandanten (`/api/mandanten/{mandantId}/unterlagen`) |
| Lesen | jede angemeldete Person (`/api/unterlagen`) | nur Personen mit Zugang zum Mandanten – ein Administrator ohne Zuordnung bekommt 404 |
| Seite | `/verwaltung/unterlagen` | `/m/<Mandant>/assistent/unterlagen` (Knopf „Unterlagen“ auf der Seite des Assistenten); dort auch die allgemeinen zum Lesen |

Eine Fassung hat Titel, Art, Veranlagungsjahr oder Jahre von–bis, Herausgeber, optional die Adresse der Quelle, das Datum ihres Standes, „aktiv“ und „ersetzt durch“. **Der Text einer Fassung ändert sich nie.** „Neue Fassung“ legt eine neue an; die alte bleibt lesbar, wird nicht mehr durchsucht und zeigt den Weg zur neuen. Ausschalten nimmt eine Fassung aus der Suche, ohne sie zu löschen; sie bleibt für alle lesbar, die sie lesen dürfen. Das ist der sanfte Weg und die Regel.

**Endgültig löschen** (Entscheidung des Benutzers vom 02.12.2026, nach dem Vorbild der Belege) ist für eine versehentlich hochgeladene Unterlage gedacht – falsche Datei, falscher Mandant:

- Gelöscht wird immer die **ganze Unterlage**: alle Fassungen der Kette „ersetzt durch“, ihre Abschnitte mit den Vektoren und ihre abgelegten Dateien. Eine einzelne Fassung lässt sich nicht löschen: Die Kette hätte sonst eine Lücke (eine ältere Fassung verwiese mit „ersetzt durch“ ins Leere, oder die neueste stünde ohne ihre Vorgänger da), und was falsch hochgeladen ist, betrifft fast immer die ganze Unterlage. Eine falsche neue Fassung wird durch eine weitere neue Fassung richtiggestellt.
- Angestoßen wird es an der neuesten Fassung („Schritte“ → „Endgültig löschen …“, abgesetzt unten im Menü, nie als Hauptaktion) und nach einer Rückfrage, die sagt, was verschwindet und dass es nicht rückgängig zu machen ist. Die Seite schickt die gelesene Version mit (`DELETE …/unterlagen/{id}?version=…`): Ist die Unterlage inzwischen geändert oder ersetzt, kommt 409 und es wird nichts gelöscht, was die Person nicht gesehen hat; über eine ältere Fassung 409 „Schon ersetzt … Gelöscht wird eine Unterlage über ihre neueste Fassung“; ohne Version 400.
- Allgemeine Unterlagen löscht nur die Verwaltung (`DELETE /api/admin/unterlagen/{id}`; eine andere Person bekommt 403 wie bei jedem Schreiben dort), die eines Mandanten jede Person mit Zugang zum Mandanten (`DELETE /api/mandanten/{mandantId}/unterlagen/{id}`; ohne Zuordnung 404, auch für Administratoren). Keine Grenze je Person: Löschen ruft kein Sprachmodell.
- **Kein Rückgängig.** Das Änderungsprotokoll behält jede Fassung als „gelöscht“ mit Kennung, wer und wann, Titel, Art, Jahren, Herausgeber, Stand, Quelle, Dateiname und ob sie aktiv war – nie den Text, die Abschnitte oder die Vektoren (die Regeln von 13.5 gelten unverändert). Abschnitte und Fassungen gehen in einer Transaktion, die Dateien danach; eine Datei, die sich nicht entfernen lässt, wird nur protokolliert (Kennung) und ist ohne Zeile nicht erreichbar. Die Dateien liegen im selben Container wie die Belege; in Azure ist eine gelöschte Datei deshalb wie ein gelöschter Beleg erst nach rund 30 bis 60 Tagen endgültig fort (frühere Version und Papierkorb, `docs/SICHERUNG.md`), und frühere Sicherungen enthalten sie weiter. Der schon gezählte Verbrauch der Einbettungen bleibt gezählt.
- **Zitate in alten Antworten** sind Kopien, kein Fremdschlüssel: Die Nachricht hält ihre Verweise als JSON mit Art, Kennung „Unterlage:Abschnitt“ und Bezeichnung (Titel, Seite, Jahr, Stand), der Text der Antwort steht für sich. Nichts verhindert deshalb das Löschen, und keine Nachricht geht mit. Beim Lesen eines Threads prüft der Server, ob die zitierte Unterlage noch da ist (allgemein, oder im geöffneten Mandanten); fehlt sie, trägt der Verweis `nichtMehrHinterlegt: true`, und die Seite zeigt die Bezeichnung ohne Link mit „(nicht mehr hinterlegt)“. Gespeichert wird diese Markierung nie. Ein alter Link auf die Unterlage selbst antwortet 404 „Diese Unterlage gibt es nicht (mehr).“
- **Laufende Vorbereitung:** Löschen wartet nicht auf die Vorbereitung und scheitert nicht an ihr. Steht die Unterlage noch in der Warteschlange, überspringt der Hintergrunddienst sie still; wird sie gerade eingebettet, scheitert das nächste Speichern ihrer Vektoren, der Dienst stellt fest, dass sie gelöscht ist, und hört ohne Fehler auf (Protokoll „… was deleted while it was being prepared“). Eine Suche, die gerade läuft, lässt einen Treffer weg, dessen Text inzwischen verschwunden ist.
- Tests (`UnterlagenLoeschenTests`): alle Fassungen, Abschnitte und Dateien weg, eine andere Unterlage bleibt; Protokoll je Fassung ohne Text; nur über die neueste Fassung und mit gelesener Version; fremder Zugang und Administrator ohne Zuordnung 404, auch über den eigenen Mandanten oder die Route der Verwaltung; allgemeine nur durch die Verwaltung (403); alter Thread mit zwei Zitaten bleibt lesbar, nur das gelöschte ist markiert; Löschen während die Unterlage wartet und während sie eingebettet wird, ohne Fehler im Hintergrunddienst.

### 13.2 Inhalt

- **PDF mit Textschicht**, höchstens 25 MB, geprüft am Inhalt (`UploadCheck`), gelesen mit PdfPig über `PdfTextschicht` des Bankimports. Ein **gescanntes PDF** liest die Texterkennung im Hintergrund (Abschnitt 13.8); ist sie nicht eingerichtet, wird es mit einem Satz abgelehnt: „… gescannte Seiten werden hier derzeit nicht gelesen. Bitte ein PDF mit Textschicht hochladen oder den Text als Notiz einfügen.“
- **Text oder Markdown**, eingetippt oder eingefügt, höchstens 200.000 Zeichen. Überschriften (`#`) gliedern ihn.
- Die Originaldatei liegt unveränderlich in `IDocumentStore` (Name ist eine Kennung). Der **ursprüngliche Dateiname** wird mit der Fassung gespeichert, auf der Seite gezeigt und beim Herunterladen wieder ausgegeben; der Dialog sagt beim Hochladen, dass er sichtbar bleibt.
- Der Text wird in **Abschnitte** von höchstens 1.600 Zeichen geschnitten, entlang von Überschriften und Absätzen, je Abschnitt mit Seite (PDF) und Überschrift. Ein Abschnitt ist die Einheit, die gesucht und zitiert wird. **Kein Wort geht verloren und keines wird erfunden** (`UnterlagenText`, Test mit einem erzeugten mehrseitigen PDF):
  - Im PDF endet ein Absatz dort, wo der Abstand zweier Zeilen deutlich größer ist als üblich auf der Seite (das 1,6-Fache des unteren Viertels der Zeilenabstände). Die Zeilen eines Absatzes werden mit Leerzeichen verbunden; ein am Zeilenende getrenntes Wort („Pauschal-“ / „betrag“) wird wieder zusammengezogen, nicht aber vor „und“, „oder“ und ähnlichen („Umsatz- und Vorsteuer“).
  - Ein Absatz geht über die Seite weiter, wenn die Seite davor mitten im Satz endet oder die neue mit einem Kleinbuchstaben beginnt. Er gehört zur Seite, auf der er beginnt.
  - **Überschrift** ist nur eine einzelne kurze Zeile (höchstens 90 Zeichen), die durch Abstand davor und danach abgesetzt ist, nicht wie ein Satz endet und nach der noch Text kommt. Mehrere Überschriften hintereinander bleiben zusammen („Kapitel · Abschnitt“). Eine „Überschrift“ ohne Text danach (die letzte Zeile) steht als Text in einem eigenen Abschnitt. Im Markdown gilt dasselbe für `#`-Zeilen; eine Überschrift über 300 Zeichen wird Text.
- **Zu umfangreich** (über 3.000 Abschnitte, oder über die Grenzen der Textschicht unten): abgelehnt mit „Zu umfangreich … bitte in Teilen hochladen, etwa je Kapitel“. Nichts wird still abgeschnitten, auch nicht ein einzelner Abschnitt (die Fachklasse lehnt einen zu langen ab).

### 13.3 Vorbereitung und Suche

- Nach dem Speichern macht ein Hintergrunddienst (`UnterlagenVorbereitung`) die **Einbettungen** der Abschnitte über das gemessene Modell (`IAssistentModell.EinbettenAsync`, Bereitstellung `text-embedding-3-large` derselben Ressource, 1.024 Dimensionen, je Aufruf 16 Abschnitte). Stand je Fassung: „Wird vorbereitet“, „Bereit“ (nach Bedeutung, oder nach Wörtern, wenn kein Modell eingerichtet ist), „Vorbereitung fehlgeschlagen“. „Neu vorbereiten“ gibt es bei jeder Fassung, die nicht nach Bedeutung bereit ist (fehlgeschlagen, hängengeblieben oder nur nach Wörtern); schon eingebettete Abschnitte bleiben. Ist der Dienst ausgelastet (429), wartet die Vorbereitung bis zu dreimal eine Minute.
- **Neustart:** Die Warteschlange lebt im Speicher. Beim Start reiht der Dienst jede nicht ersetzte Fassung im Stand „Wird vorbereitet“ wieder ein – die allgemeinen ohne Mandanten, die der Mandanten je Mandant mit geöffnetem `MandantScope`, ohne `IgnoreQueryFilters` (Test). Bricht das Beenden ein Speichern ab, wartet die Fassung bis zum nächsten Start. Ebenso jede Fassung, deren Text noch erkannt werden muss (Abschnitt 13.8), auch eine schon ersetzte.
- **Länge der Vektoren:** Ein Abschnitt, dessen Vektor nicht die eingestellte Länge hat (`Assistent:EmbeddingDimensionen` geändert, anderes Modell), gilt als nicht vorbereitet: Die Suche nimmt ihn nur nach Wörtern, der Start reiht seine Fassung ein, und die Vorbereitung macht ihn neu (Test). Liefert der Dienst Vektoren einer anderen Länge als verlangt, wird nichts gespeichert und die Vorbereitung schlägt fehl (Protokoll: „vectors of length … instead of …“). Der Demo-Stand-in macht Vektoren der eingestellten Länge.
- Die Seite fragt alle drei Sekunden nach, solange eine Fassung vorbereitet wird, **höchstens zwei Minuten**; dann sagt sie „Die Vorbereitung dauert länger … bitte die Seite später wieder ansehen“. Neu geöffnet fragt sie wieder. Solange der Text eines Scans erkannt wird, fragt sie alle fünf Sekunden, höchstens zwölf Minuten (die Zeitgrenze der Texterkennung und etwas Spielraum); wechselt der Stand von „Text wird erkannt“ zu „Wird vorbereitet“, beginnt die Frist neu.
- Die Vektoren stehen je Abschnitt als Bytes (32-Bit-Gleitkomma) in der Tabelle; sie kommen aus der Sicherung unverändert zurück (T10).
- **Suche** (`ISteuerwissenService.SuchenAsync`): nur Fassungen, die aktiv, nicht ersetzt und für das Jahr gültig sind – allgemeine und die des geöffneten Mandanten, nie die eines anderen (Tests). Die Frage wird eingebettet; Passung = 0,8 × Kosinus + 0,2 × Anteil der Suchwörter. Treffer ab Kosinus 0,30 oder der Hälfte der Wörter; ohne Vektoren nach Wörtern ab einem Drittel. Höchstens fünf Abschnitte.
- **Was die Suche liest**, in drei Schritten, damit nicht je Werkzeugaufruf alle Texte mit Vektoren geladen werden:
  1. Von jedem Abschnitt der passenden Fassungen nur Kennung, Nummer, Seite und Vektor – kein Text.
  2. Text und Überschrift nur der Abschnitte, die ein Wort der Frage enthalten können: Die Datenbank prüft je Suchwort ein `LIKE`-Muster, das jede Schreibweise zulässt, die die Wortsuche gleich behandelt (jeder Buchstabe mit seinen Akzent- und Umlautformen, „ss“ auch als „ß“, nach „a“, „o“, „u“ beliebig weiter für „ae“, „oe“, „ue“; `SuchRegeln.LikeMuster`). Das Muster findet eher zu viel als zu wenig; für jeden anderen Abschnitt ist der Anteil der Wörter genau der seines Titels. Das Ergebnis ist dasselbe wie vorher, als alles gelesen wurde (bestehende Suchtests, Test mit „Groesse“/„Größe“ und „Strasse“/„Straße“ über die Datenbank).
  3. Den Text der Treffer, die nach Bedeutung oder nur über den Titel gefunden wurden – höchstens fünf.
- **Verbrauch:** Einbettungen einer Unterlage des Mandanten und jede Frage zählen beim Mandanten (`AssistentVerbrauch`, Zweck „Steuerwissen“) – **getrennt vom Chat** und gegen ein eigenes Monatslimit `Assistent:MonatslimitTokensSteuerwissen` (Vorgabe 3.000.000 Tokens je Mandant). So sperrt ein hochgeladenes Buch nie den Chat; ist das Limit erreicht, werden keine neuen Unterlagen vorbereitet und die Suche geht nach Wörtern (Test). Alle anderen Zwecke (Chat, Prüflauf, auch die geschätzten) zählen weiter zum Chat-Limit. Die Seite des Assistenten zeigt beide Zahlen. In der Euro-Schätzung haben Einbettungen ihren eigenen Preis (`Assistent:Preise:EinbettungJeMillion`, Vorgabe 0,12 € – Azure-Listenpreis 0,13 US-$ je 1 Mio. Tokens, umgerechnet; **Listenpreis prüfen**). Einbettungen allgemeiner Unterlagen gehören keinem Mandanten und zählen in `AllgemeinerVerbrauch` mit eigenem Limit `Assistent:MonatslimitTokensAllgemein` (Vorgabe 5.000.000 Tokens), damit eine lange Anleitung nie das Limit eines Mandanten verbraucht. Die Seite der Verwaltung zeigt den Monat.
- **Je Person begrenzt:** Hochladen, „Neue Fassung“ und „Neu vorbereiten“ – allgemein und bei allen Mandanten zusammen – höchstens 10 je 10 Minuten (`Assistent:UnterlagenJeZehnMinuten`), gezählt je Zugang in einem Filter an der Aktion (`UnterlagenRateLimitFilter`) wie die Fragen. Darüber 429: „In kurzer Zeit wurden viele Unterlagen hochgeladen oder vorbereitet. Bitte etwa zehn Minuten warten …“ (Test). Gleichzeitiges Ersetzen derselben Fassung: eine neue Fassung bleibt, die anderen bekommen 409 „Schon ersetzt“ (Test).

### 13.4 Belegpflicht

- Die Anweisungen und das Werkzeugergebnis sagen: bei jeder steuerlichen Aussage zuerst `steuerwissen_suchen`; was die Abschnitte tragen, mit Marke zitieren; alles Weitere ausdrücklich als allgemeines Wissen kennzeichnen.
- Darauf allein verlässt sich nichts: Hat eine Antwort `steuerwissen_suchen` gerufen und bleibt nach der Prüfung der Zitate **keine Stelle einer Unterlage** stehen, hängt der Server den festen Satz an: „Hinweis: Diese Antwort stützt sich auf keine Stelle der hinterlegten Unterlagen, sondern auf das allgemeine Wissen des Sprachmodells. Beträge, Grenzen und Fristen können sich geändert haben; bitte vor einer Entscheidung prüfen, im Zweifel mit der Steuerberatung.“ (`AssistentRegeln.MitBelegpflicht`, Test). Erfundene Stellen fallen wie jedes Zitat weg.
- Das Werkzeugergebnis nennt die Jahre, für die es Unterlagen gibt; die Antwort kann so sagen „für 2027 ist nichts hinterlegt, für 2026 schon“.
- **Grenzen der Prüfung:** Sie greift nur, wenn in der Antwort `steuerwissen_suchen` gerufen wurde. Beantwortet das Modell eine allgemeine Steuerfrage ohne das Werkzeug, hängt der Server nichts an; dagegen stehen nur die Anweisungen. Und sie prüft je Antwort, nicht je Satz: Ist eine Stelle einer Unterlage zitiert, gilt die ganze Antwort als belegt, auch Sätze ohne Marke.

### 13.5 Was hinterlegen – Hinweis für den Betrieb

- Hinterlegen, was die Fragen der Mandanten trägt: die Ausfüllhilfen der Formulare des Jahres, das Steuerbuch des Jahres, einschlägige Richtlinien; beim Mandanten Bescheide und eigene Entscheidungen mit Grund.
- **Urheberrecht und Quelle:** Nur Unterlagen hinterlegen, die frei abrufbar sind oder deren Nutzung erlaubt ist, und Herausgeber, Stand und Adresse der Quelle immer angeben. Frei sind in Österreich vor allem Gesetze, Verordnungen und amtliche Erlässe (§ 7 UrhG); bei anderen Veröffentlichungen, auch von Behörden, und bei Texten von Verlagen, Kammern oder Beratern vorher die Nutzungsbedingungen prüfen; im Zweifel nicht hinterlegen. Die Unterlagen gehen abschnittsweise an das Sprachmodell (EU-Datenzone, wie die Fragen).
- Im Repository liegen nur **erfundene** Beispielunterlagen (Demo); keine echten amtlichen oder fremden Texte.
- Grenzen: 25 MB je PDF, höchstens 500 Seiten, 250.000 Wörter und 20 Sekunden Lesezeit je PDF (die Grenzen der Textschicht des Bankimports; darüber kommt die Meldung „Zu umfangreich … bitte in Teilen hochladen“), 200.000 Zeichen je Text, Scans höchstens 200 Seiten und im Rahmen der Seiten des Monats (Abschnitt 13.8), Tabellen im PDF werden als Text gelesen; die Suche findet Abschnitte, keine Zusammenhänge über viele Seiten.
- **Protokoll und Änderungsprotokoll:** Protokollzeilen tragen Kennungen, Anzahl der Abschnitte, Größe, Dauer und Ergebnis, nie Titel, Text oder Frage. Das Änderungsprotokoll hält Anlegen, Ändern der Angaben, Aus- und Einschalten, Ersetzen und endgültiges Löschen je Fassung fest, ohne Text; der Stand der Vorbereitung ist keine Änderung einer Person und steht nicht darin, ebenso wenig die Abschnitte (aus der Datei abgeleitet, nie geändert außer ihrem Vektor) und der allgemeine Verbrauch (selbst ein Protokoll).

### 13.6 Quellen zur Einbettung (gelesen am 02.12.2026) und erster echter Aufruf

| Thema | Befund | Sicherheit | Quelle |
|---|---|---|---|
| Adresse und Anfrage | `POST {endpoint}/openai/v1/embeddings`, `api-version` nicht nötig; `model` (Bereitstellung), `input` (Liste), `dimensions`, `encoding_format` | gesehen | [REST Embeddings](https://learn.microsoft.com/rest/api/microsoft-foundry/azureopenai/embeddings), [Embeddings](https://learn.microsoft.com/azure/foundry/openai/how-to/embeddings) |
| Grenzen | 8.192 Tokens je Eingabe, 2.048 Eingaben und 300.000 Tokens je Anfrage (darüber 400) | gesehen | [Kontingente und Grenzen](https://learn.microsoft.com/azure/foundry/openai/quotas-limits) |
| Antwort | `data[].embedding` mit `index`; `usage.prompt_tokens`, `total_tokens` | gesehen | REST Embeddings |
| Dimensionen | `text-embedding-3-large` liefert 3.072 und kürzt mit `dimensions`; ob gekürzte Vektoren normiert sind, steht nicht da – die Anwendung normiert selbst | gesehen / abgeleitet | Embeddings, [Modelle](https://learn.microsoft.com/azure/foundry/foundry-models/concepts/models-sold-directly-by-azure), [OpenAI-Leitfaden](https://developers.openai.com/api/docs/guides/embeddings) |
| Auslastung | 429 mit `retry-after-ms` | gesehen | [Kontingent](https://learn.microsoft.com/azure/foundry-classic/openai/how-to/quota) |
| Anmeldung | wie beim Chat; derselbe Widerspruch beim Bereich | gesehen | Abschnitt 9 |
| Preis | Data Zone, etwa 0,14 US-$ je 1 Mio. Tokens; eine Anleitung von 50 Seiten etwa 30.000 Tokens. Die Euro-Schätzung rechnet Einbettungen zu `Assistent:Preise:EinbettungJeMillion` (Vorgabe 0,12 €, Listenpreis prüfen) | gesehen / abgeleitet | Modelle, Retail Prices API |

Die Bereitstellung `text-embedding-3-large` gibt es schon (`infra/modules/belegerkennung.bicep`, Data Zone Standard, 50.000 Tokens je Minute); keine neue Ressource, keine neue Rolle, keine Änderung unter `infra/`. Beim ersten Hochladen in Azure im Protokoll („Assistent model call (embeddings) …“) nachsehen:

1. Antwortet `…/openai/v1/embeddings` mit der Bereitstellung `text-embedding-3-large`? 404 hieße falscher Name (`Assistent__EmbeddingDeployment`).
2. Nimmt sie `dimensions: 1024` an? Sonst 400 mit `param`.
3. Zählen `usage.prompt_tokens` im Verbrauch, und passt die Abrechnung im Portal?
4. Stand der Unterlage wird „Bereit“, nicht „Bereit (nach Wörtern)“; eine Frage dazu findet den Abschnitt nach Bedeutung (Protokoll: „Steuerwissen searched … by meaning True“).

### 13.7 Demo und Tests

Der Demo-Modus legt eine **erfundene** „Beispiel-Anleitung zur Musterpauschale“ für 2026 und eine erfundene Notiz bei „Sonnenstrom Muster GesbR“ an und bereitet sie mit dem Stand-in vor (deterministische Vektoren ohne Netz, `DemoAssistentModell.EinbettenAsync`). Tests (`SteuerwissenTests`, `SteuerwissenRegelnTests`, `UnterlagenTextTests`): ein erzeugtes mehrseitiges PDF mit umbrochenem Fließtext, Überschriften, Trennstrich und Seitenwechsel mitten im Absatz enthält jedes Wort genau einmal in der richtigen Reihenfolge; zu lange Abschnitte werden abgelehnt, nicht gekürzt; das `LIKE`-Muster deckt jede Schreibweise der Wortsuche; PDF mit Text wird geschnitten und zitiert, Scan und Nicht-PDF abgelehnt; Neustart bereitet Wartendes und Vektoren falscher Länge vor; Steuerwissen zählt getrennt und sein Limit sperrt den Chat nicht; Hochladen je Person begrenzt; gleichzeitiges Ersetzen gibt 409; nur die Verwaltung schreibt allgemeine Unterlagen, jede angemeldete Person liest sie; Unterlagen eines Mandanten sieht weder ein fremder Zugang noch ein Administrator ohne Zuordnung; Antwort mit Zitat, Antwort ohne Zitat bekommt den Hinweis auf das allgemeine Wissen; die Suche findet nie die Unterlage eines anderen Mandanten, keine ersetzte, ausgeschaltete oder für ein anderes Jahr; Dienst nicht erreichbar → „fehlgeschlagen“ und Suche nach Wörtern; Vorbereitung wiederholbar; Wortsuche ohne Füllwörter, mit und ohne Umlaute; Vektoren als Bytes hin und zurück.

Dazu für Scans (Abschnitt 13.8): Der Demo-Modus legt die allgemeine Unterlage **„Gescannte Musteranleitung (erfunden)“** an – ein erzeugtes PDF aus zwei leeren Seiten –, deren Text der Stand-in `DemoTexterkennung` liefert (zwei erfundene Seiten Markdown, nach drei Sekunden, ohne Netz). Wer im Demo-Modus selbst einen Scan hochlädt, sieht „Text wird erkannt“, dann „Wird vorbereitet“ und „Bereit“. Tests: `ErkannterTextTests` (Schwelle, gemischte PDFs, Seiten nach Spannen und nach Seitenwechseln, Bereinigung des Markdowns, Schnitt je Seite), `ContentUnderstandingTexterkennungTests` (Form der Anfrage, Deutung der Ablehnungen, Wiederholung bei 429, Zeitgrenze, fremder Host, zu viele Seiten, kein PDF; Dienst nachgespielt), `UnterlagenTexterkennungTests` (der ganze Weg über die Datenbank mit erzeugten PDFs: erkannt, geschnitten, zitierbar und markiert; Fehlschlag und „Neu vorbereiten“; berechnete Seiten auch ohne Text; Limits beim Hochladen und im Hintergrund; gemischtes PDF behält seine Textschicht; zu viele Seiten; Ersetzen durch einen Scan; allgemeine Seiten zählen getrennt; während des Lesens gelöscht; Neustart reiht Wartendes ein), T10 (neue Spalten kommen aus der Sicherung zurück).

### 13.8 Gescannte Unterlagen (Texterkennung)

Ein PDF ohne brauchbare Textschicht – ein Bescheid aus dem Scanner, eine kopierte Anleitung – wird nicht mehr abgelehnt, sondern im Hintergrund von **Azure AI Content Understanding** gelesen, derselben Ressource wie die Belegerkennung (`docs/BELEGERKENNUNG.md`). Gebaut nach der Dokumentation, **gegen Azure nicht erprobt**.

**Weg:**

1. **Hochladen:** Das PDF wird wie bisher geprüft (`UploadCheck`, 25 MB) und mit PdfPig gelesen. Ob es ein Scan ist, entscheidet `ErkannterText.IstScan`: Eine Seite gilt als **ohne Text**, wenn sie weniger als 20 Zeichen (ohne Leerraum) hat; ein PDF ist ein Scan, wenn es insgesamt weniger als 40 Zeichen hat oder mindestens ein Viertel seiner Seiten ohne Text ist. Eine leere Seite unter fünf (Trennblatt, Rückseite) macht also noch keinen Scan.
2. **Gleich beim Hochladen** wird abgelehnt, was ohnehin nicht gelesen würde, mit einem Satz: Texterkennung nicht eingerichtet („… gescannte Seiten werden hier derzeit nicht gelesen …“), mehr Seiten als `TexterkennungMaxSeiten` („Zu viele Seiten … bitte in Teilen hochladen“), Seiten des Monats reichen nicht („Seiten des Monats verbraucht“). **Gemischtes PDF:** Hat ein Scan nach der Schwelle trotzdem Text auf einigen Seiten und wird die Texterkennung aus einem dieser Gründe abgelehnt, wird es mit seiner Textschicht gespeichert wie jedes PDF – lieber die lesbaren Seiten als gar nichts; die gescannten Seiten fehlen dann in der Suche.
3. **Angenommen:** Die Fassung wird ohne Abschnitte gespeichert, Stand **„Text wird erkannt“** (`Texterkennung = Wartet`), und kommt in die Warteschlange der Vorbereitung. Dort liest `UnterlagenTexterkennung` die Datei aus `IDocumentStore`, prüft Seitenzahl und Limit des Monats noch einmal (zwischen Hochladen und Lesen kann anderes verbraucht haben), schickt sie an `ITexterkennung` und schreibt die **berechneten Seiten** gleich in den Verbrauch – auch wenn danach nichts Brauchbares herauskommt. Der Text wird **genau wie jeder andere Text** in Abschnitte geschnitten (`UnterlagenText.AusSeiten`, Überschriften `#`, höchstens 1.600 Zeichen, je Seite ein neuer Abschnitt mit ihrer Nummer), gespeichert, und die Fassung geht weiter in die Einbettung („Wird vorbereitet“, „Bereit“).
4. **Fehlgeschlagen:** Stand **„Texterkennung fehlgeschlagen“** mit dem Grund (`TexterkennungProblem`: nicht eingerichtet, abgelehnt, zu groß oder nicht lesbar, nicht erreichbar, Zeit überschritten, zu viele Seiten, Limit erreicht, kein Text erkannt, zu umfangreich). Die Seite nennt ihn in einem Satz; wo ein neuer Versuch Sinn hat, bietet sie **„Neu vorbereiten“**, das die Texterkennung wieder auf „wartet“ setzt und von vorn beginnt (kostet wieder).
5. **Neue Fassung durch einen Scan** läuft genau wie ein erstes Hochladen; die alte bleibt lesbar.
6. **Neustart:** Jede Fassung, die auf ihren Text wartet, wird beim Start wieder eingereiht (allgemeine und je Mandant, Abschnitt 13.3). Hat der Dienst schon geantwortet, wird sein Ergebnis auch beim Beenden der Anwendung noch zu Ende gespeichert (`CancellationToken.None`), damit derselbe Scan nicht ein zweites Mal gelesen und bezahlt wird.
7. **Gelöscht während des Lesens:** Fehlt die Fassung beim Speichern (oder ihre Datei samt Zeile), wird nichts gespeichert und nichts gemeldet; das Protokoll sagt „was deleted during its text recognition“. Ändert eine Person währenddessen Titel oder „aktiv“, wird das Ergebnis auf den neuen Stand gesetzt.

**Anbindung** (`ITexterkennung` in `Application`, drei Umsetzungen in `Infrastructure/Steuerwissen/Texterkennung`):

- `ContentUnderstandingTexterkennung`: eingerichtet, wenn die Belegerkennung eingerichtet ist (`Belegerkennung__Enabled`, Endpunkt, `ProcessingLocation`, API-Version) und `Assistent:TexterkennungEnabled` nicht `false` ist. `POST {endpoint}/contentunderstanding/analyzers/prebuilt-layout:analyze?api-version=2025-11-01&processingLocation=dataZone&stringEncoding=utf16` mit `{ inputs: [{ data (Base64), mimeType: application/pdf, range: "1-<MaxSeiten>" }] }` – **ohne** `modelDeployments`, kein eigener Analyzer. 202 mit `Operation-Location`, abfragen alle zwei Sekunden bis `Succeeded`/`Failed`, höchstens `TexterkennungTimeout`, danach `DELETE` des Ergebnisses (in jedem Fall). 429 oder 503 vor der Annahme (noch nichts verrechnet): einmal nach der Wartezeit des Dienstes wiederholt; beim Abfragen werden 5xx und 429 bis zur Zeitgrenze übergangen. Keine Weiterleitungen, das Token geht nur an den eingestellten Host; Entra über `DefaultAzureCredential`, Rolle „Cognitive Services User“ wie die Belegerkennung. **Keine Änderung unter `infra/`.**
- Seiten aus `result.contents[].pages[].spans` (Versatz in UTF-16, deshalb `stringEncoding=utf16`); fehlen die Spannen oder passen sie nicht zum Text, wird an `<!-- PageBreak -->` geteilt und ab `startPageNumber` gezählt. Berechnete Seiten aus `usage.documentPagesMinimal/Basic/Standard`; fehlt `usage`, gelten die zurückgegebenen Seiten.
- Fehler des Dienstes werden gedeutet (`ContentUnderstandingTexterkennung.Problem`): Seitengrenze → zu viele Seiten; 413, 415, zu groß, nicht unterstützt, beschädigt → zu groß oder nicht lesbar; 408, 504, Zeitüberschreitung → Zeit überschritten; 5xx, 429 → nicht erreichbar; alles andere → abgelehnt.
- `DemoTexterkennung` (Demo-Modus) und `NichtEingerichteteTexterkennung` (sonst).

**Bereinigung des Markdowns** (`ErkannterText.Absaetze`), damit der Schnitt dieselben Absätze bekommt wie bei eingetipptem Text: Kommentare des Dienstes (`PageHeader`, `PageFooter`, `PageNumber`, `PageBreak`) fallen weg – Kopf- und Fußzeilen wiederholen sich je Seite und stören Suche und Zitat; Tabellen (HTML) werden zu einer Zeile Beschriftung und je Zeile einem Absatz „Zelle | Zelle“; von Abbildungen bleibt der Alternativtext, Strichcodes fallen weg; bekannte Tags werden entfernt, HTML-Entitäten und Markdown-Maskierungen (`\*`, `\#`) zurückgenommen; `#`-Zeilen sind Überschriften (über 300 Zeichen: Text); jeder Listenpunkt ist ein eigener Absatz. Kein Wort des Fließtexts geht verloren (Test).

**Markierung:** Jede Fassung mit erkanntem Text zeigt in der Liste „· Text automatisch erkannt“ und in der Ansicht den Hinweis **„Text automatisch erkannt, bitte am Original prüfen.“** – die Texterkennung kann Ziffern und Zeichen verwechseln, und der Assistent zitiert, was erkannt wurde. Der Dialog sagt beim Hochladen: „Auch ein Scan geht: Sein Text wird automatisch gelesen, das kann einige Minuten dauern.“

**Grenzen und Verbrauch:**

- Je Unterlage höchstens `TexterkennungMaxSeiten` (Vorgabe 200) Seiten – vor dem Senden gezählt und zusätzlich mit `range` begrenzt, bezahlt wird nie mehr. Der Dienst selbst nimmt bis 200 MB und 2.000 Seiten.
- Seiten je Monat: je Mandant `MonatslimitSeitenTexterkennung` (Vorgabe 500), allgemeine Unterlagen `MonatslimitSeitenTexterkennungAllgemein` (Vorgabe 1.000), gezählt in `AssistentVerbrauch` bzw. `AllgemeinerVerbrauch` (Spalte `Seiten`, Zweck „Texterkennung“) – getrennt vom Chat und von den Tokens des Steuerwissens; das Limit einer Art sperrt nie eine andere.
- **Ehrliche Anzeige:** Die Seite des Assistenten zeigt „Texterkennung n von m Seiten“, die Verwaltung „Texterkennung gescannter allgemeiner Unterlagen diesen Monat: n von m Seiten“. Die Euro-Schätzung rechnet die Seiten zu `Assistent:Preise:TexterkennungJeTausendSeiten` (Vorgabe 4,56 €, Listenpreis von `prebuilt-layout`).
- **Warum `prebuilt-layout`:** Es erkennt Überschriften und Tabellen, die der Schnitt und das Zitat brauchen; `prebuilt-read` liefert nur Zeilen und kostet etwa ein Fünftel. Umschalten mit `Assistent__TexterkennungAnalyzer=prebuilt-read` (dann auch den Preis auf 0,91 € setzen). Bei 500 Seiten im Monat sind es mit Layout etwa 2,30 €.

**Quellen (gelesen am 02.12.2026):**

| Thema | Befund | Sicherheit | Quelle |
|---|---|---|---|
| Analyzer | `prebuilt-read` (Text, Zeilen, Wörter) und `prebuilt-layout` (dazu Absätze mit Rollen, Tabellen, Abbildungen, Auswahlmarken) liefern Markdown; beide brauchen keine Modellbereitstellung | gesehen | [Vorgefertigte Analyzer](https://learn.microsoft.com/azure/ai-services/content-understanding/concepts/prebuilt-analyzers) |
| Anfrage und Ergebnis | `:analyze` mit `inputs[].data`, `mimeType`, `range`; 202 und `Operation-Location`; Ergebnis `contents[]` mit `markdown`, `startPageNumber`, `pages[].spans`; `stringEncoding` bestimmt die Einheit der Versätze; `usage` mit `documentPages…` | gesehen | [Analyze](https://learn.microsoft.com/rest/api/contentunderstanding/content-analyzers/analyze?view=rest-contentunderstanding-2025-11-01) |
| Markdown | Kopf, Fuß, Seitennummer und Seitenwechsel als Kommentare; Tabellen als HTML; Abbildungen als `![…](figures/…)`, Strichcodes als `![…](barcodes/…)`; Auswahlmarken ☒/☐ | gesehen | [Markdown-Darstellung](https://learn.microsoft.com/azure/ai-services/content-understanding/document/markdown) |
| Grenzen | 200 MB, 2.000 Seiten je Datei; S0 1.000 Seiten je Minute | gesehen | [Dienstgrenzen](https://learn.microsoft.com/azure/ai-services/content-understanding/service-limits) |
| Preis | Layout wird als „Standard“ verrechnet (4,5577 € je 1.000 Seiten, Sweden Central), Read als „Basic“ (0,9115 €); fehlgeschlagene Anfragen nicht | gesehen | [Preisberechnung](https://learn.microsoft.com/azure/ai-services/content-understanding/pricing-explainer), Retail-Preis-API `prices.azure.com` (gültig ab 01.12.2025) |
| Leeres Ergebnis | Ein Bericht in Microsoft Q&A über leeres `markdown` und 0 Seiten mit 2025-11-01 | nicht bestätigt | Microsoft Q&A |

**Beim ersten echten Scan im Protokoll nachsehen** („Text recognition of Unterlage … accepted as operation …“, „… ended with … pages, … charged …“, „Text of Unterlage … recognised: … pages, … charged, … sections“; nie Text):

1. Kommt 202 für `prebuilt-layout` **ohne** `modelDeployments`? Ein `DefaultsNotSet` hier hieße, dass auch Layout Standardwerte will (die Belegerkennung setzt sie ohnehin beim Start; sonst erscheint „abgelehnt“ mit Code im Protokoll).
2. Nimmt der Dienst `stringEncoding=utf16` und `processingLocation=dataZone` in der Abfrage an? Sonst 400 mit Code.
3. Stimmen die Seiten: `pages[].spans` vorhanden und passend (sonst Teilung an `PageBreak` – im Ergebnis sichtbar an Abschnitten, deren Seite nicht stimmt)?
4. Ist `markdown` gefüllt? Leeres Ergebnis bei einer lesbaren Seite → „Kein Text erkannt“ im Stand, „ended with Succeeded: 0 pages“ im Protokoll (der Bericht aus Q&A).
5. Stehen `usage.documentPages…` im Ergebnis, und stimmen die gezählten Seiten mit der Abrechnung im Portal (Meter „Standard“ bzw. „Basic“)?
6. Qualität: deutsche Umlaute, Beträge, Tabellen eines echten Bescheids am Original prüfen; Kopf- und Fußzeilen dürfen in keinem Abschnitt stehen.

## 14. Offen

- Erster echter Aufruf (Abschnitt 10); danach Qualität der Antworten mit echten Fragen ansehen.
- Bank über `IAssistentModell` (zweite Welle). Der Prüflauf nutzt das Modell bereits für seine KI-Durchsicht (`StrukturiertAsync`, Schema `pruefung_durchsicht`, `docs/PRUEFLAUF.md`).
- Steuerwissen: erster echter Aufruf der Einbettungen (Abschnitt 13.6); Schwellen der Suche und die Erkennung von Absätzen und Überschriften an echten PDFs nachstellen; Preis der Einbettungen (`EinbettungJeMillion`) gegen die Preisliste prüfen.
- Erledigt (02.12.2026): Unterlagen lassen sich endgültig löschen, immer die ganze Unterlage mit allen Fassungen; alte Zitate bleiben lesbar und nennen die Quelle als nicht mehr hinterlegt (Abschnitt 13.1).
- Texterkennung gescannter Unterlagen (Abschnitt 13.8) **gegen Azure nicht erprobt**. Ungeprüft: `prebuilt-layout` ohne `modelDeployments` und ohne Standardwerte; `stringEncoding=utf16` und `processingLocation=dataZone` in der Abfrage; Form von `pages[].spans` und `usage.documentPages…` im echten Ergebnis; die Fehlercodes für Seitengrenze, beschädigte Datei und Zeitüberschreitung (heute nach Wortteilen gedeutet, ein unbekannter Code wird „abgelehnt“); der Bericht über leeres Markdown. Die Schwelle für Scans (20 Zeichen je Seite, ein Viertel der Seiten) und die Bereinigung des Markdowns an echten Scans nachstellen. Ein gemischtes PDF, dessen Texterkennung abgelehnt wird, speichert still nur seine lesbaren Seiten – ob die Seite das sagen soll, ist eine Frage an den Benutzer.
- Vorschlag eines Belegs mit mehreren Belegen, Anlage oder Privatanteil auf der Karte (heute: ein Beleg, keine Anlage, kein Privatanteil – im Eingang ergänzbar).
- Die Preise sind ein Stand vom 01.12.2026; bei Änderung `Assistent:Preise` anpassen.

## 14. Steuerliche Beratung

Auf Wunsch des Eigentümers hat der Assistent zusätzlich die Rolle einer Steuerberatung: Er sucht von sich aus Steuervorteile, Wahlrechte, Fristen, Risiken und Auffälligkeiten und gibt eine Einschätzung mit Empfehlung. Er lehnt eine Steuerfrage nicht mehr ab. Eine befugte Steuerberatung ersetzt er nicht; zu ihr oder zum Finanzamt rät er gezielt, wo es um viel Geld, eine bindende Wahl oder eine unklare Rechtslage geht, und nennt die Frage, die dort zu stellen ist.

**Drei Quellen, im Text getrennt:**

| Quelle | woher | woran erkennbar |
|---|---|---|
| Daten des Mandanten | Werkzeuge, gerechnet vom Fachkern | Marke `[V…]`, ein Link auf den Vorgang; das Steuerprofil hat keine eigene Marke („laut Steuerprofil“) |
| Hinterlegte Unterlagen | `steuerwissen_suchen` für das Jahr | Marke mit Quelle, Jahr und Stand |
| Allgemeines Wissen des Sprachmodells | das Modell selbst, wo die Unterlagen nichts hergeben | Absatz „Allgemeines Wissen (nicht aus den hinterlegten Unterlagen):“, Werte mit Jahr und der Bitte, sie zu prüfen |

Werte des Jahres aus dem Regelwerk der Anwendung (`steuerprofil_lesen`, `RegelwerkAuskunft.BeratungswerteFuer`) haben Vorrang vor dem Wissen des Modells. Was das Regelwerk nicht enthält – Einkommensteuertarif, investitionsbedingter Gewinnfreibetrag, Basispauschalierung, Beitragssätze der Sozialversicherung –, sagt das Werkzeug ausdrücklich dazu.

**Schätzung statt Rechnung:** Die Wirkung einer Empfehlung darf er als gerundete „grobe Schätzung“ mit dem Rechenweg in einem Halbsatz nennen, nie als Betrag für eine Meldung oder Erklärung. Die rechnet nur der Fachkern.

**Ablauf:** Beratung: Steuerprofil, dann die Auswertungen des Betriebs oder die Arbeitnehmerveranlagung, dann die Unterlagen. Auffälligkeiten: zuerst die Prüfhinweise, dann bei Bedarf die Buchungen selbst.

**Was erzwungen ist und was nicht:**

- Vom Server erzwungen: Es gibt kein Werkzeug, das schreibt; Zitate gibt es nur aus Werkzeugergebnissen dieser Antwort; wurde `steuerwissen_suchen` gerufen und keine Stelle zitiert, hängt der Server den Hinweis auf das allgemeine Wissen an (Abschnitt 13.4); Steuernummer und andere Kennungen gibt `steuerprofil_lesen` nicht heraus.
- Nur in den Anweisungen: die Kennzeichnung im Text, „grobe Schätzung“, kein eigenes Rechnen, keine erfundenen Fundstellen, das Rufen von `steuerwissen_suchen`. Ein Sprachmodell kann davon abweichen; ruft es das Werkzeug nicht, fehlt auch der Hinweis des Servers. Deshalb gilt: vor einer Entscheidung prüfen.
