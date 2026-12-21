# Betrieb

Was die laufende Anwendung absichert, wo man nachsieht, wenn etwas nicht stimmt, und was noch von Hand zu prüfen ist.

## Checkliste (Arbeitspaket S0-10)

| Punkt | Stand | Wie umgesetzt | Wie geprüft |
|---|---|---|---|
| Zustandsprüfung | erledigt | `/api/health` meldet „ok“ nur, wenn auch die Datenbank antwortet. Der App Service ruft sie jede Minute auf; das Deployment wartet darauf | Test und jedes Ausrollen |
| Alarm bei Ausfall | erledigt | Zwei Alarme per E-Mail an den ersten Administrator: Zustandsprüfung schlägt 15 Minuten lang fehl; mehr als fünf Serverfehler in 15 Minuten (`infra/modules/alerts.bicep`) | What-if; der Empfang einer echten Alarm-E-Mail ist nicht erprobt |
| Protokollierung ohne Inhalte | erledigt | Protokollzeilen tragen Kennungen, nie Namen, Adressen, Tokens, Passwörter oder Inhalte von Datensätzen. SQL-Befehle erscheinen erst ab Warnung und ohne Werte | Test `Logs_ContainNeitherAddressesNorTokens` |
| Application Insights | erledigt | Anfragen, Fehler und Laufzeiten über OpenTelemetry; aufgezeichnet werden Pfad, Status und Dauer, keine Inhalte. Pfade enthalten nur Kennungen. IP-Adressen speichert der Dienst nicht. Anmeldung mit der Managed Identity, der Dienst nimmt keine Schlüssel an | Lokaler Start mit Telemetrie; der Blick in Application Insights nach dem Ausrollen steht aus |
| Fehlerseiten | erledigt | Unerwartete Fehler antworten mit „Unerwarteter Fehler“ und einer Kennung, die auch im Protokoll steht; kein Fehlertext verlässt den Server. Die Oberfläche zeigt eine eigene Seite für „nicht gefunden“ und für Fehler | Test `UnexpectedError_AnswersNeutrally…` |
| Sicherheitskopfzeilen | erledigt | Inhalte nur von der eigenen Adresse (Content-Security-Policy), kein Einbetten in fremde Seiten, kein Erraten des Dateityps, kein Referrer, HTTPS erzwungen (HSTS, ein Jahr). Antworten der Schnittstelle werden nirgends zwischengespeichert | Tests; veröffentlichte Fassung im Browser ohne Verstöße |
| Begrenzung von Anmeldeversuchen | erledigt (S0-5) | Sperre nach fünf Fehlversuchen für 15 Minuten; höchstens 20 Anmelde- und Passwortanfragen je Minute und Adresse | Tests |
| Größe von Anfragen | erledigt | Höchstens 1 MB je Anfrage, für den Stammdaten-Import 5 MB | An der veröffentlichten Fassung: 2 MB werden mit 413 abgelehnt |
| Prüfung hochgeladener Dateien | vorbereitet | `UploadCheck` erkennt PDF, JPEG, PNG, HEIC und WebP am Inhalt, nicht am Namen, und begrenzt auf 25 MB. Verwendet wird das, sobald es das Hochladen von Belegen gibt (S1-3) | Tests |

## Wo nachsehen

- **Läuft die Anwendung?** `https://humer-buchhaltung.azurewebsites.net/api/health` zeigt Zustand und Version (der Teil nach dem `+` ist der Commit).
- **Was hat ein Benutzer gesehen?** Jede Fehlerantwort trägt eine Kennung (`traceId`). Mit ihr findet man die Anfrage in Application Insights.
- **Protokoll der Anwendung:** App Service → Protokollstream, oder `az webapp log download`. Aufbewahrt werden sieben Tage.
- **E-Mail-Versand und Zustellung:** Log-Analytics-Arbeitsbereich, Tabellen `ACSEmailSendMailOperational` und `ACSEmailStatusUpdateOperational`. Die Anwendung protokolliert zu jeder E-Mail die Vorgangskennung.
- **Belegerkennung:** Protokoll der Anwendung mit Beleg-Kennung und Vorgangskennung des Dienstes („Recognition of Beleg … accepted as operation …“), nie Inhalte. Die Ressource `ai-humer-buchhaltung` schreibt Audit und Metriken in den Log-Analytics-Arbeitsbereich. Einstellungen und Ablauf: `docs/BELEGERKENNUNG.md`.
- **Postfachimport:** In der Anwendung Verwaltung → Postfach (Stand jeder Verbindung, letzter Abruf, Fehlercode des Anbieters) und je Mandant Belege → „Aus dem Postfach“. Im Protokoll der Anwendung stehen je Abruf Anbieter, Vorgang, Status, Fehlercode und Dauer sowie Kennungen der eigenen Zeilen – nie Betreff, Absender, Dateiname, Ordner, Konto oder der Name einer Firma. Der Key Vault `kv-humerbuchhaltung` schreibt jeden Zugriff in den Log-Analytics-Arbeitsbereich (Tabelle `AzureDiagnostics`, Kategorie `AuditEvent`). Einrichten und Beobachten: `docs/POSTFACH.md`, Abschnitte 9 und 10.
- **Wer hat was geändert?** In der Anwendung: Verwaltung → Protokoll und je Mandant das Änderungsprotokoll.
- **Kommt die Sicherung an?** In der Anwendung: Verwaltung → Sicherung. Nach 36 Stunden ohne Sicherung steht für Administratoren auf jeder Seite ein Hinweis. Alles Weitere: `docs/SICHERUNG.md`.

## Bekannte Eigenheiten

- Während eines Ausrollens werden die Dateien der laufenden Anwendung ersetzt. In den Sekunden davor kann der alte Prozess einzelne Fehler ins Protokoll schreiben (`BadImageFormatException`). Die neue Version startet danach sauber; die Zustandsprüfung im Workflow belegt das.
- E-Mails kommen von der Azure-eigenen Absenderdomain und landen bei manchen Anbietern im Spam-Ordner. Abhilfe ist eine eigene Absenderdomain.
- Die Schlüssel, mit denen Sitzungen und Links geschützt sind, liegen im Dateisystem des App Service. Sie überstehen Neustarts und Ausrollen; bei einem Neuaufbau des App Service müssen sich alle neu anmelden und offene Passwort-Links verfallen.
- Die Sicherung läuft seit 29.11.2026 auf der NAS, die Wiederherstellung von dort ist erprobt (`docs/SICHERUNG.md`).
- Die Sicherung meldet sich ohne Person an (Zugangsschlüssel der NAS). Ihre Anfragen stehen in Application Insights unter `/api/backup/…`; der Name eines Belegs im Pfad ist eine Kennung ohne Inhalt.

## Noch von Hand zu prüfen

- Nach dem ersten Ausrollen mit Telemetrie: In Application Insights nachsehen, dass Anfragen ankommen und weder Namen noch Adressen enthalten.
- Einmal eine Alarm-E-Mail auslösen oder die Bestätigung der Aktionsgruppe im Postfach abwarten.
- Sicherung: die Wiederherstellungsprobe mit Belegen wiederholen, sobald es welche gibt.
