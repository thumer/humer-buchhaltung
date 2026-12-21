# Belegerkennung

Stand 30.11.2026 · erster echter Versuch vorbereitet, gegen Azure noch nicht erprobt.

Die Belegerkennung liest einen abgelegten Beleg (PDF oder Foto) mit **Azure AI Content Understanding** und bereitet daraus eine Buchung vor. Sie bucht nie: Ist das Ergebnis vollständig, liegt es als **Vorschlag** im Eingang (Herkunft „Erkennung“), sonst füllt es in der Belegprüfung das Formular vor. Bestätigt wird immer von einer Person. Steuerbeträge rechnet kein Sprachmodell: Die Beträge kommen vom Beleg, den Steuerschlüssel wählt der Fachkern, die Prüfung „netto + Umsatzsteuer = brutto“ macht der Fachkern.

## 1. Was der Dienst heute bietet (Recherche)

Gelesen am 30.11.2026 in der offiziellen Dokumentation. „Gesehen“ heißt: so auf der Seite; „abgeleitet“: aus dem Gelesenen geschlossen, nicht ausdrücklich dokumentiert.

| Thema | Befund | Sicherheit | Quelle |
|---|---|---|---|
| API-Version | `2025-11-01` ist die allgemein verfügbare (GA) Version; daneben `2026-06-01-preview` (Agentenmodus, synchrone Analyse) | gesehen | [Neuigkeiten](https://learn.microsoft.com/azure/ai-services/content-understanding/whats-new) |
| Vorgefertigte Analyzer | `prebuilt-invoice`, `prebuilt-receipt`, `prebuilt-creditMemo`, `prebuilt-procurement` (ordnet zu), dazu `prebuilt-read`/`-layout` (nur Text) und die Basis `prebuilt-document` | gesehen | [Vorgefertigte Analyzer](https://learn.microsoft.com/azure/ai-services/content-understanding/concepts/prebuilt-analyzers) |
| Felder von `prebuilt-invoice` | Aussteller und Empfänger samt UID, Rechnungsnummer, Datum, Fälligkeit, Positionen (Betrag, Steuer, Satz als Bruch 0,2), Steueraufstellung, Summen als Betrag mit Währung. **Nicht** enthalten: IBAN, Leistungszeitraum, Übergang der Steuerschuld | gesehen | [Schema invoice 2025-11-01](https://github.com/Azure/content-understanding-toolkit/blob/main/prebuilt-schema/2025-11-01/procurement/invoice.md) |
| Gutschrift | `prebuilt-creditMemo` meint eine Gutschrift des Lieferanten (Rückvergütung). Eine Gutschrift des Abnehmers im Sinn des § 11 Abs. 7 UStG (Stromabrechnung) kennt kein vorgefertigter Analyzer | gesehen / abgeleitet | wie oben |
| Eigener Analyzer | Abgeleitet nur von `prebuilt-document`, `-image`, `-audio`, `-video`; Feldschema mit Typ, Beschreibung und Methode `extract`, `generate` oder `classify`. Angelegt mit `PUT …/analyzers/{id}` | gesehen | [Analyzer-Referenz](https://learn.microsoft.com/azure/ai-services/content-understanding/concepts/analyzer-reference), [Create or Replace](https://learn.microsoft.com/rest/api/contentunderstanding/content-analyzers/create-or-replace?view=rest-contentunderstanding-2025-11-01) |
| Sprachmodelle | Seit GA braucht **jeder** generative Analyzer, auch `prebuilt-invoice`, eigene Bereitstellungen eines Chat- und eines Embedding-Modells in der Ressource. Zuordnung über Standardwerte der Ressource oder je Anfrage (`modelDeployments`) | gesehen | [Modelle und Bereitstellungen](https://learn.microsoft.com/azure/ai-services/content-understanding/concepts/models-deployments) |
| Ressource | Foundry-Ressource, `Microsoft.CognitiveServices/accounts`, Art `AIServices`, SKU S0; eigene Subdomain für die Anmeldung mit Entra ID | gesehen / abgeleitet | [Ressource anlegen](https://learn.microsoft.com/azure/ai-services/content-understanding/how-to/create-multi-service-resource), [Bicep-Vorlagen](https://learn.microsoft.com/azure/templates/microsoft.cognitiveservices/allversions) |
| Ablauf | `POST …/analyzers/{id}:analyze?api-version=2025-11-01` mit `{ inputs: [{ data (Base64) oder url, mimeType, range }], modelDeployments }` → 202 mit `Operation-Location` → `GET` bis `Succeeded`/`Failed` → Ergebnis; `DELETE` löscht es vorzeitig. Alternativ `:analyzeBinary` mit der Datei im Rumpf | gesehen | [Analyze](https://learn.microsoft.com/rest/api/contentunderstanding/content-analyzers/analyze?view=rest-contentunderstanding-2025-11-01), [Schnellstart REST](https://learn.microsoft.com/azure/ai-services/content-understanding/quickstart/use-rest-api) |
| Sicherheit und Stelle | Je Feld `confidence` (0–1) und `source` im Format `D(Seite,x1,y1,…,x4,y4)`; bei eigenen Analyzern nur mit `estimateFieldSourceAndConfidence: true` | gesehen | Analyzer-Referenz |
| Anmeldung | Entra ID mit Bereich `https://cognitiveservices.azure.com/.default`. Rolle „Cognitive Services User“ (`a97b65f3-24c7-4388-baec-2e87135dc908`) hat alle Datenaktionen; die eigenen Rollen „Content Understanding Reader/Contributor“ gibt es, ihre Kennungen sind nicht dokumentiert. Schlüssel lassen sich abschalten (`disableLocalAuth`) | gesehen / abgeleitet | [Sichere Kommunikation](https://learn.microsoft.com/azure/ai-services/content-understanding/concepts/secure-communications), [Integrierte Rollen](https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/ai-machine-learning) |
| Regionen in der EU | **Sweden Central** und **West Europe**; Germany West Central, France Central, North Europe nicht | gesehen | [Sprachen und Regionen](https://learn.microsoft.com/azure/ai-services/content-understanding/language-region-support) |
| Verarbeitungsort | Gespeichert wird in der Region der Ressource. Für generative Analyzer entscheidet die Art der Modellbereitstellung: „Data Zone Standard“ bleibt in der EU-Datenzone (EU Data Boundary, ggf. EFTA). `processingLocation` (`geography`, `dataZone`, `global`; **Vorgabe global**) betrifft nur Lesen und Layout | gesehen | [Datenschutz](https://learn.microsoft.com/azure/foundry/responsible-ai/content-understanding/data-privacy), [Bereitstellungsarten](https://learn.microsoft.com/azure/foundry/foundry-models/concepts/deployment-types) |
| Aufbewahrung | Eingaben, Zwischenstände und Ergebnisse höchstens 24 Stunden, danach gelöscht; `DELETE` löscht früher. Für die Modellaufrufe gelten die Bedingungen von Azure OpenAI (Missbrauchsüberwachung). Verwendung zum Training: auf der Seite nicht ausdrücklich genannt | gesehen / nicht gefunden | Datenschutz |
| Grenzen | PDF, JPEG, PNG, TIFF, BMP, HEIF, Office u. a.; bis 200 MB und 2.000 Seiten; Bilder 50 × 50 bis 10.000 × 10.000 Pixel; S0: 1.000 Seiten je Minute | gesehen | [Dienstgrenzen](https://learn.microsoft.com/azure/ai-services/content-understanding/service-limits) |
| Sprache | Texterkennung Deutsch ja; Normalisierung von Datum und Zahl für `de-DE`, `de-AT` nicht gelistet | gesehen | Sprachen und Regionen |
| Preis | Keine Grundgebühr. Je 1.000 Seiten „Standard“ 4,49 € (Retail-Preis Sweden Central), Kontextualisierung 0,0009 € je 1.000 Token (≈ 1.000 Token je Seite), dazu die Token des eigenen Modells: gpt-5.4-mini Data Zone 0,74 € je 1 Mio. Eingabe- und 4,44 € je 1 Mio. Ausgabetoken. Mit rund 5.200 Eingabe- und 180 Ausgabetoken je Seite ergibt das **etwa 1 Cent je Seite**. Fehlgeschlagene Anfragen werden nicht verrechnet | gesehen / gerechnet | [Preisberechnung](https://learn.microsoft.com/azure/ai-services/content-understanding/pricing-explainer), [Preisseite](https://azure.microsoft.com/pricing/details/content-understanding/), Retail-Preis-API `prices.azure.com` |
| Modelle in der EU | Data Zone Standard in Sweden Central und West Europe u. a.: gpt-4.1-mini (abgekündigt, Ende 14.04.2027), gpt-5-mini (bis 13.07.2027), gpt-5.4-mini (bis 21.09.2027), text-embedding-3-large (bis 09.02.2028) | gesehen | [Verfügbarkeit](https://learn.microsoft.com/azure/foundry/foundry-models/concepts/models-sold-directly-by-azure-region-availability), [Ablaufplan](https://learn.microsoft.com/azure/ai-services/openai/concepts/model-retirement-schedule) |
| .NET | NuGet `Azure.AI.ContentUnderstanding` 1.1.0 (GA, April 2026); Microsoft empfiehlt die SDKs. REST geht genauso | gesehen | [NuGet](https://www.nuget.org/packages/Azure.AI.ContentUnderstanding) |

## 2. Entscheidungen

- **Eigener Analyzer `humerBeleg`** auf Basis `prebuilt-document` statt `prebuilt-invoice`: nur so gibt es die Art „Gutschrift des Abnehmers“, den Übergang der Steuerschuld, Leistungszeitraum, Zählpunkt, Standort und IBAN. Das Feldschema liegt bei der Anwendung (`Infrastructure/Belege/Erkennung/humerBeleg.analyzer.json`); die Anwendung legt den Analyzer beim ersten Erkennen an und erneuert ihn, wenn sich Schema oder Modell ändern (Kennung im Tag `humerSchema`). Kein Schritt im Portal, keine Datenebene im Workflow. Ausweg ohne eigenen Analyzer: `Belegerkennung__AnalyzerId=prebuilt-invoice`; das Lesen versteht auch dessen Feldnamen.
- **REST statt SDK:** ein Aufruf, ein Abfragen, ein Löschen. So bleibt die Abhängigkeit klein, die Anmeldung läuft wie bei E-Mail und Speicher über `DefaultAzureCredential`, und Tests spielen den Dienst nach. Das SDK ist eine spätere Option.
- **Dokument inline mit `:analyze`** (Base64) statt `:analyzeBinary`, weil nur dort `modelDeployments` mitgeht; die Ressource braucht dann keine Standardwerte. PDF-Seiten werden vor dem Senden gezählt (höchstens 10, einstellbar) und zusätzlich mit `range` begrenzt; bezahlt wird nie mehr.
- **Modelle:** gpt-6.1-sol und text-embedding-3-large, beide „Data Zone Standard“ in Sweden Central (entschieden am 30.11.2026; für gpt-5.4-mini hat das Abonnement in der EU-Datenzone kein Kontingent, der erste Stand war kurz gpt-6-luna). Die Preisangabe oben ist für gpt-5.4-mini gerechnet und für gpt-6.1-sol noch nachzurechnen. Embeddings kosten nur beim Training mit beschrifteten Daten, sind aber vorgeschrieben.
- **Ein bezahltes Ergebnis geht nicht verloren:** Hat der Dienst den Beleg angenommen (202), läuft der Vorgang unabhängig von der Anfrage mit eigener Zeitgrenze zu Ende, auch wenn die Person die Seite verlassen hat; das Ergebnis steht beim nächsten Öffnen da. Beim Dienst wird es in jedem Fall gelöscht, sobald ein Vorgang bekannt ist (statt 24 Stunden). In der Anwendung bleibt das aufbereitete Ergebnis je Beleg (Tabelle `BelegErkennungen`), damit ein bezahltes Ergebnis nicht zweimal gelesen wird und der Eingang die Hinweise zeigen kann.
- **Kein `AuthRateLimit`:** Die Erkennung prüft kein Passwort, keinen Code und kein Token, und jene Grenze zählt je Adresse gemeinsam mit der Anmeldung. Kosten begrenzen stattdessen: nur Zugeordnete mit zweitem Faktor, eine Erkennung je Mandant gleichzeitig, Seitenobergrenze, und nichts geht ohne den Klick „Erkennen“ an den Dienst.

## 3. Was aus dem Erkannten wird

Die Regeln stehen in `BelegerkennungRegeln` (Application), rein und getestet. Grundsatz: **Unsicheres bleibt leer und wird genannt.**

| Angabe | Regel |
|---|---|
| Art | Gutschrift des Abnehmers → Einnahme vom Aussteller, aber nur mit Hinweis auf den Übergang der Steuerschuld oder wenn die übliche Kategorie des Partners eine Einnahme ist; sonst Art „bitte prüfen“ und kein Vorschlag. Gutschrift eines Lieferanten (Rechnungskorrektur, Guthaben aus einer Jahresabrechnung) → Ausgabe mit Minusbeträgen. Stellt der Mandant selbst aus (UID oder Name) → Einnahme vom Empfänger. „Sonstiges“ (Mahnung, Lieferschein, Angebot, Kontoauszug) → kein Beleg für eine Buchung, kein Vorschlag. Sonst Ausgabe an den Aussteller |
| Mandant | Steht beim Mandanten eine andere UID als hinterlegt, gibt es einen Hinweis („gehört der Beleg hierher?“) |
| Geschäftspartner | Nur innerhalb des geöffneten Mandanten: zuerst UID (ohne Leerzeichen und Punkte), dann Name ohne Groß-/Kleinschreibung, Satzzeichen, Umlaute und Rechtsform; nur wenn genau einer passt. Nie angelegt. Widerspricht die gelesene UID dem gefundenen Partner: Hinweis |
| Belegnummer, Belegdatum | wie gelesen; fehlt eines, gibt es keinen Vorschlag |
| Leistungsdatum | Ende des Leistungszeitraums, sonst sein Beginn |
| Zahlungsweg | wird nie gelesen, nur angenommen und immer „bitte prüfen“: bar am Belegdatum nur bei einem erkannten Kassenbon (dann zählt das Zahlungsdatum und bringt einen Hinweis, weil es bei Istbesteuerung den Zeitraum bestimmt), sonst Bank ohne Zahlungsdatum. Ein Foto allein sagt nichts über die Zahlung |
| Kategorie | die übliche des Partners, wenn sie zur Art passt, aktiv und ansetzbar ist |
| Positionen | eine je Steuersatz: aus der Steueraufstellung, sonst aus den Zeilen je Satz, sonst aus den Summen |
| Beträge | Fehlt einer, ergibt er sich aus den beiden anderen. Ergeben netto + Umsatzsteuer nicht brutto, gelten **Umsatzsteuer und Bruttobetrag laut Beleg**, netto folgt, und ein Hinweis nennt die Abweichung. Fehlt die Umsatzsteuer, rechnet sie der Fachkern aus dem Satz – als Hinweis „gerechnet, bitte vergleichen“. Ergeben die Positionen den Gesamtbetrag nicht, gibt es keinen Vorschlag; das Formular sagt, was nicht passt |
| Steuerschlüssel | mit Umsatzsteuer: `SteuerschluesselWahl` des Fachkerns (dieselbe Regel wie die Übernahme; nie ein Schlüssel, der nur für eine Zeile gilt wie `EVUSt20`, nie der Erwerb `IGE20`), Satz und Beträge auf den Cent, Cent-Abweichung als Hinweis. Ohne Umsatzsteuer: Einnahme mit Hinweis auf Übergang der Steuerschuld → `RC`; sonst der übliche Nullschlüssel des Partners (bitte prüfen); Ausgabe mit Übergang der Steuerschuld → leer (das Regelwerk hat dafür keinen Schlüssel); Lieferant mit UID eines anderen EU-Landes → leer mit Hinweis „Innergemeinschaftlicher Erwerb 20 %“, außer `IGE20` ist bei ihm üblich (dann vorgeschlagen, bitte prüfen); UID außerhalb der EU → leer mit eigenem Satz; sonst der übliche Nullschlüssel des Partners, ohne einen solchen der Schlüssel ohne Vorsteuer. Ist beim Partner ein Schlüssel mit Steuer üblich und der Beleg zeigt keine: leer, kein Vorschlag. Weicht ein Schlüssel mit Steuer vom üblichen ab: Hinweis |
| Anlage | nur über eine Zählpunktnummer oder einen genannten Standort, der genau eine Anlage hat |
| Währung | nicht Euro → Hinweis, kein Vorschlag |

Zu jedem gelesenen Feld bleiben Text, Sicherheit (ab 0,9 „sicher erkannt“, ab 0,7 „bitte prüfen“, darunter „unsicher“; ohne Angabe „bitte prüfen“) und Seite. Dazu die Liste „nicht gefunden“ (mit dem Gelesenen, wenn es nicht zugeordnet werden konnte) und „für einen Vorschlag fehlt“.

**Sicherheit hält zurück:** Ein Feld der Buchung mit gelieferter Sicherheit unter 0,7 („unsicher“) verhindert den Vorschlag; das Formular in der Belegprüfung ist trotzdem vorbefüllt und das Feld markiert. „Bitte prüfen“ (0,7 bis 0,9, aber auch **keine gelieferte Sicherheit** und alles nur Angenommene) hält nichts zurück, nennt das Feld aber in einem Hinweis: Der Vorschlag steht dann im Eingang unter „Bitte ansehen“ und wird nie mit anderen gemeinsam bestätigt. Fehlende Sicherheit wird also nicht wie geringe behandelt – liefert der Dienst für ein Feld keine, ist das kein Zeichen, dass es falsch gelesen ist.

Hinweise gibt es außerdem, wenn die Datei mehrere Dokumente enthält (gelesen wird nur das erste) oder mehr Seiten hat, als gelesen wurden.

**Vorschlag:** Partner, Belegnummer, Belegdatum, Kategorie, Steuerschlüssel und Beträge vorhanden → ein Vorschlag über `IVorschlagService.ProposeAsync` mit dem Beleg (Herkunft `Erkennung`, Bezeichnung „Belegerkennung“). Der Eingang zeigt die Hinweise und „Von der Belegerkennung nicht gefunden: …“. Noch einmal lesen gibt es nur auf Wunsch, sobald ein Ergebnis gespeichert ist (es kostet wieder); es ersetzt einen wartenden Vorschlag der Erkennung, einen bestätigten oder einen aus der Übernahme nie. Ablehnen des früheren Vorschlags, neuer Vorschlag und Ergebnis sind ein Schritt. Wurde der frühere Vorschlag während des Lesens bestätigt, bleibt das neue Ergebnis zur Information, mit diesem Hinweis und ohne zweiten Vorschlag.

## 4. Oberfläche

In der Belegprüfung steht über den Angaben ein ruhiger Knopf „Erkennen“ (die eine Hauptaktion bleibt „Buchen“). Beim Lesen „Wird gelesen …“, danach das Ergebnis: Hinweise, aufklappbar jedes erkannte Feld mit „Sicher erkannt / Bitte prüfen / Unsicher“, „Nicht gefunden“, Quelle und Seiten.

- **Vollständig:** „Erkannt und als Vorschlag in den Eingang gelegt“, Hauptaktion „Im Eingang prüfen“, daneben „Nächster Beleg“ (mit „Rückgängig“) und „Vorschlag zurücknehmen und die Angaben hier übernehmen“.
- **Unvollständig:** Das Formular ist mit dem Erkannten vorbefüllt, unsichere Felder tragen ihre Marke; was fehlt, steht darüber.
- **Nicht eingerichtet:** ein Satz statt des Knopfs. **Fehler:** ein Satz, was zu tun ist (nicht lesbar, zu viele Seiten, nicht erreichbar, abgelehnt → Verwaltung).

**In Listen:** Jeder Beleg trägt das Wesentliche des gespeicherten Ergebnisses (`BelegInfo.Erkannt`: Geschäftspartner – gefunden, sonst wie gelesen –, Belegnummer, Belegdatum, Bruttobetrag, Art), damit sich Scans mit gleichem Dateinamen unterscheiden lassen; ohne Ergebnis `null`. Gelesen wird es für die ganze Liste in einer Abfrage; Lesen startet nie eine Erkennung.

**Am Handy („Beleg aufnehmen“, seit 01.12.2026):** Nach dem Ablegen steht unter der Bestätigung ein ruhiger Knopf „Erkennen“ – ein zweiter, ausdrücklicher Tipp, nie von selbst, weil er je Seite kostet und den Beleg an Azure schickt; „Nächsten Beleg scannen“ bleibt die Hauptaktion. Während des Lesens steht ein ruhiger Satz da; die Seite darf verlassen werden, weil der Dienst nach der Annahme zu Ende liest und das Ergebnis speichert. Das Ergebnis kurz: Art, Partner, Datum, Betrag mit ihrer Sicherheit, was fehlt, und wohin es ging („Liegt als Vorschlag im Eingang“ mit Weg dorthin, oder „Braucht noch Angaben – das geht in der Belegprüfung“). Bearbeitet wird am Handy nichts. In „Zuletzt geschickt“ (die neuesten Belege des Mandanten) sagt jede Zeile den Stand: nicht gelesen, wird gelesen, gelesen – Vorschlag im Eingang, gelesen – Angaben fehlen, gebucht, verworfen; geöffnet bietet ein Beleg „Erkennen“, wo es Sinn hat, und „Neu erkennen …“ mit der Rückfrage, dass es wieder kostet. Alle Regeln gelten unverändert (nicht eingerichtet, Format und Größe, ein Lesen je Mandant gleichzeitig – ein zweiter Tipp bekommt einen ruhigen Satz).

**Endgültig löschen:** Ein Testscan oder ein versehentlich geschickter Beleg lässt sich endgültig löschen – in der Belegprüfung, bei den verworfenen Belegen und am Handy in „Zuletzt geschickt“, immer einzeln und nach einer Rückfrage, die den Beleg nennt und sagt, dass es sich nicht rückgängig machen lässt. Erlaubt ist das für einen wartenden oder verworfenen Beleg und für einen, der nur an einem unbestätigten Vorschlag der Belegerkennung hängt (dann geht der Vorschlag nach eigener Rückfrage mit, als abgelehnt protokolliert). Nie für einen Beleg einer bestätigten Buchung, nie für einen, der jemals eine gemeldete oder festgeschriebene Buchung belegt hat, nie für das PDF einer Rechnung, nie für einen selbst erzeugten Beleg (auch nicht, wenn sein Vorgang zurückgenommen ist), nicht, solange ein Eigenverbrauchsjahr ihn als Nachweis einer Stromrechnung nennt, und nicht, während für den Mandanten gerade ein Beleg gelesen wird. Jede Ablehnung sagt in einem Satz, warum und was zu tun ist; was erst während des Löschens dazukommt, lehnt die Datenbank ab, und die Anwendung macht daraus dieselbe Ablehnung statt eines Fehlers. Gelöscht werden die Zeile, die abgelegte Datei und das gespeicherte Ergebnis der Erkennung; das Änderungsprotokoll behält den Beleg. Danach lässt sich dieselbe Datei wieder hochladen. Wie lange die Datei im Speicher noch wiederherstellbar ist, steht in `docs/SICHERUNG.md`.

„Jemals eine gemeldete Buchung belegt“ liest die Anwendung aus dem Änderungsprotokoll: Dort steht bei jedem Zuordnen und Lösen die Bezeichnung der Buchung (Belegnummer und Belegdatum, gebildet an einer Stelle, `Buchung.LabelOf`); trägt eine gemeldete oder festgeschriebene Buchung dieselbe Bezeichnung – oder zeigt das Protokoll einer Buchung dieser Bezeichnung, dass sie gemeldet war (sie kann seither geändert oder gelöscht sein, die Meldung behält ihre Werte) –, bleibt der Beleg. Im Zweifel bleibt er also. „Gemeldet“ gibt es nur mit einer UVA: Bei einem Mandanten ohne UVA (etwa der Arbeitnehmerveranlagung oder einem Kleinunternehmer) wird nie etwas gemeldet; dort schützt bis zum Jahresabschluss (Festschreiben, Stufe 3) nur die Regel „Beleg einer bestätigten Buchung – erst lösen“. Wer ihn löst, kann ihn danach löschen.

Im Demo-Modus liest ein Stand-in ohne Verbindung nach außen die erfundenen Demo-Belege an ihrer Prüfsumme (darunter eine Gutschrift „November“ mit Übergang der Steuerschuld, die als Vorschlag in den Eingang geht, und ein Kassenbon eines unbekannten Geschäfts).

## 5. Betrieb

| Einstellung | Bedeutung |
|---|---|
| `Belegerkennung__Enabled` | ohne `true` ist die Funktion aus |
| `Belegerkennung__Endpoint` | `https://ai-humer-buchhaltung.cognitiveservices.azure.com/` |
| `Belegerkennung__AnalyzerId` | Vorgabe `humerBeleg` |
| `Belegerkennung__ProcessingLocation` | Vorgabe `dataZone` |
| `Belegerkennung__CompletionModel` / `…Deployment` | Vorgabe `gpt-6.1-sol` |
| `Belegerkennung__EmbeddingModel` / `…Deployment` | Vorgabe `text-embedding-3-large` |
| `Belegerkennung__MaxSeiten`, `__Timeout` | 10 Seiten, 120 Sekunden (bis zur Annahme und noch einmal für das Abholen) |

Gelesen werden PDF, JPEG und PNG bis 15 MB (die Datei geht als Base64 mit, ein Drittel größer, und wird nur einmal im Speicher gehalten). WebP wird vor dem Senden mit einem Satz abgelehnt, was zu tun ist. Weiterleitungen folgt die Anbindung nicht; das Token geht nur an den eingestellten Endpunkt. Den Analyzer legt die Anwendung 15 Sekunden nach dem Start im Hintergrund an (ohne Beleg), damit niemand beim ersten Klick darauf wartet; verschwindet er beim Dienst, wird er beim nächsten Erkennen einmal neu angelegt.

- Das Protokoll trägt Beleg-Kennung, Vorgangskennung des Dienstes, Status, Fehlercode des Dienstes (etwa `InvalidRequest/UnsupportedContent`) und Dauer – nie Inhalte, Namen oder Beträge.
- Antworten bei Störungen des Dienstes kommen mit 424 (nicht 5xx), damit der Satz für die Person ankommt; 5xx-Antworten sind bewusst neutral.
- Audit-Protokoll und Metriken der Ressource gehen in den Log-Analytics-Arbeitsbereich; Anfrage- und Antwortprotokolle sind aus.

**Zweiter Zweck derselben Ressource (seit 02.12.2026):** Gescannte Unterlagen des Steuerwissens liest die Anwendung mit `prebuilt-layout` derselben Ressource (Endpunkt, `ProcessingLocation` und API-Version von hier, eigene Grenzen unter `Assistent:Texterkennung…`). Kein eigener Analyzer, keine Modellbereitstellung, keine neue Rolle, keine Änderung unter `infra/`. Ist die Belegerkennung nicht eingerichtet, werden auch Scans nicht gelesen. Beschreibung, Grenzen und was beim ersten Aufruf zu beobachten ist: `docs/ASSISTENT.md`, Abschnitt 13.8.

## 5a. Beim ersten echten Aufruf beobachten

Alles Folgende ist nach der Dokumentation gebaut und nur gegen einen nachgespielten Dienst getestet. Beim ersten Klick auf „Erkennen“ in Azure im Protokoll der Anwendung (Fehlercode und Vorgangskennung stehen dort) und in Application Insights nachsehen:

0. **Erster echter Aufruf (01.12.2026):** 15 Sekunden nach dem Start meldete die Anwendung „The recognition analyzer could not be checked or created: status 400, code InvalidRequest/DefaultsNotSet“. Die Ressource hatte keine **Standardwerte** (welche Bereitstellung welches Modell bedient). Seither stellt die Anwendung sie vor dem Anlegen des Analyzers sicher, siehe „Standardwerte der Ressource“ unten.
1. **Anlegen des Analyzers** (`PUT …/analyzers/humerBeleg?allowReplace=true`, kurz nach dem Start oder beim ersten Klick): Nimmt der Dienst `enumDescriptions` als Objekt je Wert, `tags`, `processingLocation` im Analyzer und `models` mit `gpt-6.1-sol` an? Lehnt er ab, steht im Protokoll „The recognition analyzer could not be prepared, step create: status …, code …, message …“ (mit der Meldung des Dienstes); die Person sieht „Belegerkennung abgelehnt“. Ist `gpt-6.1-sol` für `prebuilt-document` nicht zugelassen, kommt der Fehler hier.
2. **Rolle:** Reicht „Cognitive Services User“ für das Anlegen (`analyzers/write`) und für `:analyze`? Sonst 403 mit Code im Protokoll.
3. **Dauer:** Das Anlegen hat ein eigenes Zeitbudget (90 Sekunden), getrennt vom Lesen. Dauert es länger, läuft der erste Klick einmal in „nicht erreichbar“; der zweite findet den fertigen Analyzer.
4. **Analyse-Anfrage:** `POST …:analyze?processingLocation=dataZone` mit `inputs[0].data` (Base64), `mimeType`, `range` (nur PDF) und `modelDeployments`. Werden `data` und `modelDeployments` angenommen, kommt 202 mit `Operation-Location`; sonst 400 mit Code im Protokoll. `processingLocation` steht sowohl am Analyzer als auch in der Abfrage – ob der Dienst beide verlangt oder eines bemängelt, zeigt der erste Aufruf.
5. **Sicherheitswerte:** Liefert der Dienst für `classify` (`DocumentType`) und `generate` (`ReverseCharge`) eine Sicherheit? Fehlt sie, steht das Feld auf „bitte prüfen“ – das hält keinen Vorschlag zurück, legt ihn aber unter „Bitte ansehen“. Sollte das bei jedem Beleg so sein, ist zu überlegen, ob für diese zwei Felder „ohne Angabe“ als sicher gelten soll.
6. **Belegarten:** Eine Gutschrift eines Lieferanten soll als `Lieferantengutschrift` zurückkommen, eine Mahnung oder ein Lieferschein als `Sonstiges`. Kommt eine Lieferantengutschrift als `Gutschrift`, greift die Absicherung (Einnahme nur mit Übergang der Steuerschuld oder Einnahme-Partner).
7. **Nicht lesbare Datei:** Welcher Code kommt für eine beschädigte oder leere Datei zurück (erwartet: `…Unsupported…` oder `InvalidContent` → „Nicht lesbar“)? Ein anderer Code erscheint der Person als „abgelehnt“ und gehört dann in `Problem(…)` nachgetragen.
8. **Mehrere Dokumente, Seiten:** Teilt der Dienst eine Datei in mehrere `contents`, nennt das Ergebnis das; gelesen wird nur das erste.
9. **Löschen:** `DELETE` auf die Adresse des Vorgangs nach dem Abholen; misslingt es, steht „could not be deleted“ im Protokoll (der Dienst löscht dann nach 24 Stunden).
### Standardwerte der Ressource (Durchsicht 01.12.2026)

**Am echten Dienst gesehen (01.12.2026):** Solange noch nichts gesetzt ist, beantwortet schon das Lesen (`GET …/contentunderstanding/defaults`) mit `400 InvalidRequest/DefaultsNotSet`, ebenso das Anlegen eines Analyzers. Die Anwendung wertet das beim Lesen als „nichts gesetzt“ und setzt die Zuordnung.

Gelesen am 01.12.2026 in der offiziellen Dokumentation; „gesehen“ heißt wörtlich dort, „abgeleitet“ heißt geschlossen.

- **gesehen** ([Modelle und Bereitstellungen](https://learn.microsoft.com/azure/ai-services/content-understanding/concepts/models-deployments)): „The service requires a `chat completion` model and an `embeddings` model“; zwei Wege: „Set default model deployments at the resource level“ oder „Pass model deployment pointers in every analyze request“. Beispiel für die Standardwerte: `PATCH /contentunderstanding/defaults?api-version=2025-11-01` mit `{"modelDeployments": {"gpt-5.2": "myGpt52Deployment", "text-embedding-3-large": "…", "prebuilt-analyzer-completion": "…", "prebuilt-analyzer-completion-mini": "…", "prebuilt-analyzer-embedding": "…"}}` – „The request body maps model names and model aliases to deployment names“. Die Schlüssel sind also **Modellnamen und Aliasse** der vorgefertigten Analyzer.
- **gesehen** ([Update Defaults](https://learn.microsoft.com/rest/api/contentunderstanding/content-analyzers/update-defaults?view=rest-contentunderstanding-2025-11-01)): `PATCH {endpoint}/contentunderstanding/defaults?api-version=2025-11-01`, Medientyp `application/merge-patch+json`, Antwort 200 mit dem ganzen Stand; das Beispiel schickt nur `gpt-4.1` und bekommt `gpt-4.1` **und** das schon vorhandene `text-embedding-3-large` zurück – ein Merge, der Nicht-Genanntes stehen lässt. Der [Schnellstart REST](https://learn.microsoft.com/azure/ai-services/content-understanding/quickstart/use-rest-api) schickt denselben Aufruf mit `Content-Type: application/json`.
- **gesehen** ([Get Defaults](https://learn.microsoft.com/rest/api/contentunderstanding/content-analyzers/get-defaults?view=rest-contentunderstanding-2025-11-01)): `GET {endpoint}/contentunderstanding/defaults?api-version=2025-11-01` → `{"modelDeployments": {…}}`. Wie die Antwort ohne Standardwerte aussieht (leeres Objekt oder 404), steht nicht da.
- **gesehen** ([Create or Replace](https://learn.microsoft.com/rest/api/contentunderstanding/content-analyzers/create-or-replace?view=rest-contentunderstanding-2025-11-01)): Der Rumpf kennt `baseAnalyzerId`, `config` (mit `estimateFieldSourceAndConfidence`), `description`, `fieldSchema`, `models` („Mapping of model roles to specific model names“), `processingLocation` (`geography`, `dataZone`, `global`), `tags` (Objekt); `enumDescriptions` ist ein Objekt. Unser Rumpf passt dazu; geändert wurde nichts.
- **nicht gefunden:** dass ein eigener Analyzer die Standardwerte schon beim **Anlegen** braucht, obwohl jeder Analyse-Aufruf `modelDeployments` mitschickt; ebenso der Fehlercode `DefaultsNotSet` und die Rolle für `defaults/write`. **Abgeleitet** aus dem ersten echten Aufruf: Das Anlegen prüft, ob die in `models` genannten Modelle in den Standardwerten auf eine Bereitstellung zeigen. Für die Rolle abgeleitet: „Cognitive Services User“ hat die Datenaktionen `Microsoft.CognitiveServices/*`, das schließt `…/defaults/write` ein.

**Was die Anwendung jetzt tut** (vor dem Anlegen des Analyzers, im Zeitbudget der Vorbereitung, unter derselben Sperre):

1. `GET …/defaults` lesen.
2. Fehlt `gpt-6.1-sol → gpt-6.1-sol` oder `text-embedding-3-large → text-embedding-3-large` oder zeigt eines anders, wird **nur das** geschickt; die drei Aliasse `prebuilt-analyzer-completion`, `…-completion-mini`, `…-embedding` werden nur ergänzt, wenn sie fehlen (wie im Beispiel der Dokumentation; ein vorhandener Alias bleibt, wie er ist). Nie wird etwas entfernt (kein `null`). Zwei Instanzen gleichzeitig schicken dasselbe – ein Merge ist dabei harmlos.
3. `PATCH` als `application/merge-patch+json`; nur bei 415 noch einmal als `application/json`.
4. Kommt beim Anlegen oder bei einer Analyse trotzdem `DefaultsNotSet`, wird unsere Zuordnung einmal ohne Vorprüfung geschickt und der Schritt einmal wiederholt.

**Im Protokoll beim nächsten Ausrollen** (Kennungen und Meldungen des Dienstes zu Standardwerten und Analyzer enthalten keine Belegdaten und werden deshalb mitgeschrieben; bei Analysen nie):

- Erfolg: „Model defaults of the recognition resource set for gpt-6.1-sol, text-embedding-3-large, prebuilt-analyzer-completion, …“ (nur beim ersten Mal), dann „Recognition analyzer humerBeleg created or updated.“
- Standardwerte nicht lesbar: „The model defaults of the recognition resource could not be set, step read: status …, code …, message …“.
- Standardwerte abgelehnt (etwa 403): „… could not be set, step set (…) as application/merge-patch+json: status 403, code …, message …“. Die Person sieht „Belegerkennung nicht fertig eingerichtet: Die Zuordnung der Modelle in der Azure-Ressource ließ sich nicht setzen.“
- Analyzer abgelehnt: „The recognition analyzer could not be prepared, step create: status …, code …, message …“; Person: „Belegerkennung abgelehnt“.
- Bleibt `DefaultsNotSet` auch nach dem zweiten Setzen: dieselbe Zeile mit dem Code, Person: „nicht fertig eingerichtet“.
## 6. Infrastruktur (Zweig `infra/belegerkennung`)

Ändert nur `infra/` und die zwei Workflows (eine optionale Variable). Das Ausrollen legt an:

- `ai-humer-buchhaltung`: Foundry-Ressource (AIServices, S0) in **Sweden Central**, eigene Subdomain, `disableLocalAuth`, öffentlich erreichbar (wie App Service und Speicher).
- Zwei Bereitstellungen „Data Zone Standard“ mit je 50.000 Token je Minute: `gpt-6.1-sol` (Version 2026-09-29) und `text-embedding-3-large` (Version 1). Eine Bereitstellung einer früheren Wahl (`gpt-6-luna`) entfernt das Ausrollen nicht von selbst; seit dem Postfachimport ist sie wieder vorgesehen, als günstige Stufe für die Beurteilung von Anhängen (`docs/POSTFACH.md`, Abschnitt 5), und entsteht nur mit der GitHub-Variablen `ASSISTENT_GUENSTIGES_DEPLOYMENT`.
- Rolle „Cognitive Services User“ für die Identität der Anwendung; optional dieselbe Rolle für ein Entra-Benutzerkonto aus der GitHub-Variable `BELEGERKENNUNG_DEVELOPER_PRINCIPAL_ID`.
- Diagnoseeinstellung (Audit, Metriken) in den bestehenden Arbeitsbereich.
- App-Einstellungen `Belegerkennung__*` am App Service.

Grundkosten: keine. Ressource S0 und Bereitstellungen „Data Zone Standard“ werden nur nach Nutzung verrechnet; einzig die Audit-Protokolle fallen als (sehr kleine) Datenmenge im Arbeitsbereich an.

## 7. Der echte Versuch mit einem Beleg

**A – in der ausgerollten Anwendung (empfohlen):** keine zusätzliche Rolle, echte Stammdaten für den Partner-Abgleich, der normale Weg.

1. Pull Request von `infra/belegerkennung` auf `main` zusammenführen; das Ausrollen legt Ressource, Bereitstellungen, Rolle und Einstellungen an. Danach im Workflow-Protokoll prüfen, dass die Bereitstellungen angelegt wurden (Kontingent für Data Zone Standard in Sweden Central).
2. Die Belegerkennung (Integrationszweig) auf `main` bringen und ausrollen.
3. Den Beleg in der Belegprüfung ablegen und „Erkennen“ drücken. Beim ersten Mal legt die Anwendung den Analyzer an (einige Sekunden länger).
4. Ergebnis mit dem Original vergleichen: Sicherheit je Feld, „nicht gefunden“, Hinweise. Bei Fehlern die Kennung der Antwort in Application Insights suchen.

**B – vom Entwicklungsrechner aus**, bevor die Erkennung auf `main` ist:

1. Objekt-ID des eigenen Entra-Kontos ermitteln (`az ad signed-in-user show --query id -o tsv`) und als Repository-Variable `BELEGERKENNUNG_DEVELOPER_PRINCIPAL_ID` hinterlegen – vor dem Ausrollen der Infrastruktur, sonst „Deploy infrastructure“ noch einmal starten. Die Rolle entsteht so über Bicep, nie von Hand.
2. `az login` im richtigen Mandanten.
3. Eine eigene Datenbank anlegen (DbMigrator, etwa `HumerBuchhaltung_Erkennung_Versuch`) und die API im normalen Modus (nicht Demo: dort ist die Erkennung ersetzt) mit eigener Dateiablage außerhalb des Repositorys starten, mit `AZURE_TOKEN_CREDENTIALS=AzureCliCredential`, `Belegerkennung__Enabled=true` und `Belegerkennung__Endpoint=…`.
4. Anmelden, einen Mandanten mit den nötigen Stammdaten anlegen (für den Partner-Abgleich genügt der eine Partner mit UID), Beleg ablegen, „Erkennen“.
5. Danach Datenbank und Dateiordner löschen und die Variable leeren. **Achtung:** Bicep entfernt eine Rollenzuweisung nicht, wenn sie aus der Vorlage verschwindet; die Zuweisung ist dann einmal gezielt zu löschen.

## 8. Offen und Risiken

- **Nicht gegen Azure erprobt.** Gebaut nach Dokumentation; ungeprüft sind insbesondere: `:analyze` mit Base64-`data` und `modelDeployments`, das Anlegen des eigenen Analyzers mit diesem Schema (Form von `enumDescriptions`, `processingLocation` am Analyzer), Sicherheitswerte bei `generate`/`classify`, ob `gpt-6.1-sol` für `prebuilt-document` zugelassen ist, ob „Cognitive Services User“ das Anlegen des Analyzers erlaubt. Die Tests spielen den Dienst so nach, wie die Dokumentation ihn beschreibt; was beim ersten Aufruf zu beobachten ist, steht in Abschnitt 5a.
- **Ausrollen:** Kontingent für Data Zone Standard in Sweden Central kann im Abonnement 0 sein; der Ressourcenanbieter `Microsoft.CognitiveServices` muss registriert sein; die Subdomain `ai-humer-buchhaltung` muss weltweit frei sein; die Modellversionen müssen in der Region angeboten werden.
- **Qualität:** wie gut deutsche Gutschriften, Fotos von Kassenbons und österreichische Datumsformate gelesen werden, zeigt erst der Versuch (Plan: 10–20 echte Belege messen).
- **Entscheidungen:** Region (Sweden Central oder West Europe), Preis je Seite mit gpt-6.1-sol nachrechnen, ob der Versuch in der ausgerollten Anwendung (A) oder am Entwicklungsrechner (B) läuft, und ob Ausgaben mit Übergang der Steuerschuld einen eigenen Steuerschlüssel bekommen (Steuerberatung).
