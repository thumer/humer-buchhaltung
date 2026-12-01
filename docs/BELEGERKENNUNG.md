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
- **Ergebnis wird gelöscht**, sobald es gelesen ist (statt 24 Stunden beim Dienst). In der Anwendung bleibt das aufbereitete Ergebnis je Beleg (Tabelle `BelegErkennungen`), damit ein bezahltes Ergebnis nicht zweimal gelesen wird und der Eingang die Hinweise zeigen kann.
- **Kein `AuthRateLimit`:** Die Erkennung prüft kein Passwort, keinen Code und kein Token, und jene Grenze zählt je Adresse gemeinsam mit der Anmeldung. Kosten begrenzen stattdessen: nur Zugeordnete mit zweitem Faktor, eine Erkennung je Mandant gleichzeitig, Seitenobergrenze, und nichts geht ohne den Klick „Erkennen“ an den Dienst.

## 3. Was aus dem Erkannten wird

Die Regeln stehen in `BelegerkennungRegeln` (Application), rein und getestet. Grundsatz: **Unsicheres bleibt leer und wird genannt.**

| Angabe | Regel |
|---|---|
| Art | Gutschrift des Abnehmers → Einnahme vom Aussteller. Stellt der Mandant selbst aus (UID oder Name) → Einnahme vom Empfänger. Sonst Ausgabe an den Aussteller |
| Mandant | Steht beim Mandanten eine andere UID als hinterlegt, gibt es einen Hinweis („gehört der Beleg hierher?“) |
| Geschäftspartner | Nur innerhalb des geöffneten Mandanten: zuerst UID (ohne Leerzeichen und Punkte), dann Name ohne Groß-/Kleinschreibung, Satzzeichen, Umlaute und Rechtsform; nur wenn genau einer passt. Nie angelegt. Widerspricht die gelesene UID dem gefundenen Partner: Hinweis |
| Belegnummer, Belegdatum | wie gelesen; fehlt eines, gibt es keinen Vorschlag |
| Leistungsdatum | Ende des Leistungszeitraums, sonst sein Beginn |
| Zahlungsweg | Kassenbon oder Foto → bar am Belegdatum, sonst Bank ohne Zahlungsdatum (bezahlt ist, was die Bank sagt) |
| Kategorie | die übliche des Partners, wenn sie zur Art passt, aktiv und ansetzbar ist |
| Positionen | eine je Steuersatz: aus der Steueraufstellung, sonst aus den Zeilen je Satz, sonst aus den Summen |
| Beträge | Fehlt einer, ergibt er sich aus den beiden anderen. Ergeben netto + Umsatzsteuer nicht brutto, gelten **Umsatzsteuer und Bruttobetrag laut Beleg**, netto folgt, und ein Hinweis nennt die Abweichung. Fehlt die Umsatzsteuer, rechnet sie der Fachkern aus dem Satz – als Hinweis „gerechnet, bitte vergleichen“. Positionen gegen den Gesamtbetrag geprüft |
| Steuerschlüssel | mit Umsatzsteuer: `SteuerschluesselWahl` des Fachkerns (dieselbe Regel wie die Übernahme), Satz und Beträge auf den Cent, Cent-Abweichung als Hinweis. Ohne Umsatzsteuer: Einnahme mit Hinweis auf Übergang der Steuerschuld → `RC`; Einnahme ohne Hinweis → leer; Ausgabe mit Übergang der Steuerschuld → leer (das Regelwerk hat dafür keinen Schlüssel); Lieferant mit ausländischer UID ohne Steuer → leer mit Hinweis Reverse Charge; sonst der Schlüssel ohne Vorsteuer. Weicht er vom üblichen des Partners ab: Hinweis |
| Anlage | nur über eine Zählpunktnummer oder einen genannten Standort, der genau eine Anlage hat |
| Währung | nicht Euro → Hinweis, kein Vorschlag |

Zu jedem gelesenen Feld bleiben Text, Sicherheit (ab 0,9 „sicher erkannt“, ab 0,7 „bitte prüfen“, darunter „unsicher“; ohne Angabe „bitte prüfen“) und Seite. Dazu die Liste „nicht gefunden“ (mit dem Gelesenen, wenn es nicht zugeordnet werden konnte) und „für einen Vorschlag fehlt“.

**Vorschlag:** Partner, Belegnummer, Belegdatum, Kategorie, Steuerschlüssel und Beträge vorhanden → ein Vorschlag über `IVorschlagService.ProposeAsync` mit dem Beleg (Herkunft `Erkennung`, Bezeichnung „Belegerkennung“). Der Eingang zeigt die Hinweise und „Von der Belegerkennung nicht gefunden: …“. Noch einmal erkennen ersetzt einen wartenden Vorschlag der Erkennung nur auf Wunsch; einen bestätigten oder einen aus der Übernahme nie.

## 4. Oberfläche

In der Belegprüfung steht über den Angaben ein ruhiger Knopf „Erkennen“ (die eine Hauptaktion bleibt „Buchen“). Beim Lesen „Wird gelesen …“, danach das Ergebnis: Hinweise, aufklappbar jedes erkannte Feld mit „Sicher erkannt / Bitte prüfen / Unsicher“, „Nicht gefunden“, Quelle und Seiten.

- **Vollständig:** „Erkannt und als Vorschlag in den Eingang gelegt“, Hauptaktion „Im Eingang prüfen“, daneben „Nächster Beleg“ (mit „Rückgängig“) und „Vorschlag zurücknehmen und die Angaben hier übernehmen“.
- **Unvollständig:** Das Formular ist mit dem Erkannten vorbefüllt, unsichere Felder tragen ihre Marke; was fehlt, steht darüber.
- **Nicht eingerichtet:** ein Satz statt des Knopfs. **Fehler:** ein Satz, was zu tun ist (nicht lesbar, zu viele Seiten, nicht erreichbar, abgelehnt → Verwaltung).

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
| `Belegerkennung__MaxSeiten`, `__Timeout` | 10 Seiten, 120 Sekunden |

- Das Protokoll trägt Beleg-Kennung, Vorgangskennung des Dienstes, Status und Dauer – nie Inhalte, Namen oder Beträge.
- Antworten bei Störungen des Dienstes kommen mit 424 (nicht 5xx), damit der Satz für die Person ankommt; 5xx-Antworten sind bewusst neutral.
- Audit-Protokoll und Metriken der Ressource gehen in den Log-Analytics-Arbeitsbereich; Anfrage- und Antwortprotokolle sind aus.

## 6. Infrastruktur (Zweig `infra/belegerkennung`)

Ändert nur `infra/` und die zwei Workflows (eine optionale Variable). Das Ausrollen legt an:

- `ai-humer-buchhaltung`: Foundry-Ressource (AIServices, S0) in **Sweden Central**, eigene Subdomain, `disableLocalAuth`, öffentlich erreichbar (wie App Service und Speicher).
- Zwei Bereitstellungen „Data Zone Standard“ mit je 50.000 Token je Minute: `gpt-6.1-sol` (Version 2026-09-29) und `text-embedding-3-large` (Version 1). Eine Bereitstellung einer früheren Wahl (`gpt-6-luna`) entfernt das Ausrollen nicht von selbst.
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

- **Nicht gegen Azure erprobt.** Gebaut nach Dokumentation; ungeprüft sind insbesondere: `:analyze` mit Base64-`data` und `modelDeployments`, das Anlegen des eigenen Analyzers mit diesem Schema (Form von `enumDescriptions`, `processingLocation` am Analyzer), Sicherheitswerte bei `generate`/`classify`, ob `gpt-5.4-mini` für `prebuilt-document` zugelassen ist, ob „Cognitive Services User“ das Anlegen des Analyzers erlaubt. Die Tests spielen den Dienst so nach, wie die Dokumentation ihn beschreibt.
- **Ausrollen:** Kontingent für Data Zone Standard in Sweden Central kann im Abonnement 0 sein; der Ressourcenanbieter `Microsoft.CognitiveServices` muss registriert sein; die Subdomain `ai-humer-buchhaltung` muss weltweit frei sein; die Modellversionen müssen in der Region angeboten werden.
- **Qualität:** wie gut deutsche Gutschriften, Fotos von Kassenbons und österreichische Datumsformate gelesen werden, zeigt erst der Versuch (Plan: 10–20 echte Belege messen).
- **Entscheidungen:** Region (Sweden Central oder West Europe), Modell (gpt-5.4-mini; billiger gpt-4.1-mini ist abgekündigt), ob der Versuch in der ausgerollten Anwendung (A) oder am Entwicklungsrechner (B) läuft, und ob Ausgaben mit Übergang der Steuerschuld einen eigenen Steuerschlüssel bekommen (Steuerberatung).
