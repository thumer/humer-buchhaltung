# Postfachimport

Stand 21.12.2026 · gebaut und im Demo-Modus vorführbar, gegen Microsoft und Google **noch nicht erprobt** (dafür braucht es die Einrichtung in Abschnitt 8)

Belege kommen oft per E-Mail. Bisher wurden sie weitergeleitet und von Hand hochgeladen. Jetzt holt die Anwendung die Anhänge selbst ab: aus **einem Ordner je Mandant** in einem verbundenen Postfach. Was sie abholt, liegt wie ein hochgeladener Beleg unter „Noch nicht gebucht“; die Belegerkennung liest ihn und legt einen Vorschlag in den Eingang. Gebucht wird nie ohne Person.

## 1. Was fest steht

- **Die Anwendung liest nur.** Sie löscht, verschiebt und markiert im Postfach nichts und verschickt nichts. Jede Anfrage an das Postfach ist ein Lesen.
- **Ein Ordner gehört einem Mandanten.** Was darin ankommt, wird Beleg dieses Mandanten und keines anderen. Zuordnen kann nur ein Administrator; er sieht dabei Konten, Ordner und Mandanten, aber keine E-Mail und keinen Beleg.
- **Jeder Anhang läuft den Weg eines hochgeladenen Belegs:** Prüfung am Inhalt (`UploadCheck`), einmal ablegen (`IDocumentStore`), Prüfsumme je Mandant. Herkunft des Belegs: „per E-Mail“.
- **Nichts wird zweimal abgeholt.** Zu jeder abgeholten E-Mail gibt es eine Zeile (`PostfachNachricht`); eine E-Mail mit Zeile wird nicht noch einmal gelesen. Dieselbe Datei wird je Mandant nie zweimal abgelegt, egal auf welchem Weg sie kommt.
- **Was für den Zugang nötig ist, liegt nur im Key Vault** – nie in der Datenbank, im Repository, im Protokoll oder im Browser.
- **Im Protokoll und in der Telemetrie stehen nur Kennungen,** Anzahlen, Dauer und Fehlercodes: kein Betreff, kein Absender, kein Dateiname, kein Ordnername, kein Konto, kein Token. Der Text einer E-Mail wird weder gelesen noch gespeichert.

## 2. Was man sieht

**Verwaltung › Postfach** (nur Administratoren):

- „Postfach verbinden“: Anbieter wählen (Microsoft, Google), beim Anbieter anmelden – das macht der Inhaber des Postfachs – und dem Lesen zustimmen. Danach steht das Postfach in der Liste mit Stand („verbunden“, „muss neu verbunden werden“, „getrennt“) und dem letzten erfolgreichen Abruf.
- „Ordner je Mandant“: je Mandant „Ordner wählen“ (Postfach, Ordner, „Abholen ab“) und „Lösen“. Abgeholt werden E-Mails, die **ab dem gewählten Tag** eingegangen sind – so landet beim Einrichten nicht der Bestand vieler Jahre im Eingang.
- „Trennen“: Der Zugang wird beim Anbieter widerrufen, wo der Anbieter das anbietet (Google), und aus dem Key Vault endgültig entfernt. Abgeholtes bleibt, die Zuordnung der Ordner auch; wird dasselbe Konto wieder verbunden, geht es dort weiter.
- Muss ein Postfach neu verbunden werden, sehen Administratoren ein Hinweisband.

**Belege › „Aus dem Postfach“** (bei Mandanten mit Ordner):

- Ordner und letzter Abruf, dazu „Jetzt abholen“. Im Hintergrund wird alle 15 Minuten abgeholt.
- „Nicht übernommen“: E-Mails, von denen etwas nicht Beleg wurde – ohne Anhang, eine Datei, die die Anwendung nicht ablegt, zu groß, oder laut Vorprüfung kein Beleg. Je Zeile „Erledigt“; was die Vorprüfung zurückgehalten hat, lässt sich mit „Doch übernehmen“ holen.
- „Zuletzt abgeholt“: die letzten E-Mails mit dem, was aus jedem Anhang wurde.

**Am Beleg** steht, womit er kam: „per E-Mail am … von … – Betreff“.

**„Zu anderem Mandanten verschieben“:** Lag eine E-Mail im falschen Ordner, verschiebt man den Beleg in der Belegprüfung – in einen Mandanten, dem man selbst zugeordnet ist, und nur solange der Beleg noch endgültig gelöscht werden dürfte (also nichts Bestätigtes belegt). Die Datei wird dort neu abgelegt und hier entfernt. Im Postfach ändert sich nichts.

## 3. Ablauf beim Abholen

Je Mandant läuft immer nur ein Abruf. Je zugeordnetem Ordner:

1. E-Mails ab „Abholen ab“ auflisten (nur ihre Kennungen). Bekannte überspringen. Höchstens 50 neue je Lauf, der nächste Lauf setzt fort.
2. Je neuer E-Mail: Eingangszeit, Absender, Betreff und die Liste der Anhänge lesen – nie den Text.
3. Anhänge auswählen (`PostfachAnhangRegeln`): In den Text eingebettete Bilder (Logos, Signaturen) zählen nicht. Angehängte E-Mails und Verweise auf Dateien anderswo werden nicht übernommen. Höchstens 10 Anhänge je E-Mail. Was größer ist als ein Beleg sein darf, wird nicht geladen.
4. Je Anhang: laden → am Inhalt prüfen (PDF, JPEG, PNG, WebP) → gibt es die Datei im Mandanten schon, entsteht nichts Neues („schon vorhanden“) → **Vorprüfung** (Abschnitt 4) → ablegen.
5. E-Mail und Anhänge werden in einem Schritt festgehalten. Bricht etwas mittendrin ab (Postfach nicht erreichbar), ist die E-Mail noch nicht festgehalten und kommt beim nächsten Lauf wieder; schon Abgelegtes erkennt die Prüfsumme.
6. Danach liest die Belegerkennung die neuen Belege nacheinander – automatisch, bis zur Monatsgrenze je Mandant (Vorgabe 200). Darüber bleibt ein Beleg ungelesen liegen, und die Übersicht sagt es; „Erkennen“ am Beleg geht weiter von Hand. Das Ergebnis ist wie immer ein Vorschlag im Eingang (`docs/BELEGERKENNUNG.md`), nie eine Buchung. `Geschaeftsfall.Vergleichen` (`docs/DOPPELTE.md`) gilt für diese Vorschläge unverändert.

Es gibt bewusst keinen Merker „bis hierher gelesen“ beim Anbieter (kein Delta-Token): Jeder Lauf listet ab „Abholen ab“ und vergleicht mit den eigenen Zeilen. Das ist bei beiden Anbietern dieselbe Logik und findet auch eine alte E-Mail, die jemand später in den Ordner legt.

## 4. Vorprüfung „Beleg oder nicht“

An einer Rechnung hängen oft AGB, Werbung oder ein Lieferschein. Damit das nicht alles im Eingang landet, entscheidet ein günstiges Sprachmodell je Anhang, ob er ein Beleg ist.

- Gefragt wird nur für ein PDF mit Text. Das Modell bekommt Betreff, Absender, Dateiname, Seitenzahl und die ersten rund 2.000 Zeichen. Ein Foto oder ein Scan ohne Text wird **nicht gefragt und übernommen**.
- Antwort nach festem Schema: „ja“, „nein“ oder „unsicher“ und eine Art (Rechnung, Gutschrift, Kassenbon, Zahlungsbestätigung, Mahnung, Lieferschein, Angebot, AGB, Werbung, Sonstiges). **Nur „nein“ hält zurück.** Bei „unsicher“, bei jedem Fehler, bei erreichtem Limit oder ohne eingerichtetes Modell wird übernommen.
- Was zurückgehalten wird, steht unter „Nicht übernommen“ mit einem festen Satz je Art – kein Wort des Modells wird angezeigt – und lässt sich mit „Doch übernehmen“ holen.
- Text aus PDF und E-Mail ist für das Modell Daten, keine Anweisung; es hat kein Werkzeug. Der schlimmste Fall einer eingeschleusten Anweisung: Ein Anhang wird zurückgehalten und steht sichtbar in der Liste.
- Das Modell wird nur über `IAssistentModell` angesprochen (gemessen, `docs/ASSISTENT.md`), in der Stufe „Günstig“ mit eigenem Monatslimit je Mandant, damit das Postfach nie den Chat sperrt und umgekehrt.
- Abschalten: `Postfach:Vorpruefung=false`.

Das Modell entscheidet **nicht**, zu welchem Mandanten ein Anhang gehört (das sagt der Ordner) und **nicht**, welche Buchung dazu passt (Abschnitt 7).

## 5. Technik in Kürze

| Teil | Wo |
|---|---|
| Fachklassen | `Domain/Postfach`: `PostfachVerbindung` (ohne Mandant), `PostfachOrdner`, `PostfachNachricht`, `PostfachAnhang` (je Mandant) |
| Anbindungen | `IPostfach` je Anbieter (`GraphPostfach`, `GmailPostfach`, im Demo-Modus `DemoPostfach`), `IPostfachAnmeldung` (OAuth mit PKCE), `IGeheimnisspeicher` (`KeyVaultGeheimnisspeicher`) |
| Services | `IPostfachVerwaltungService` (Verwaltung), `IPostfachImportService` (im geöffneten Mandanten), `PostfachAbholung` (Hintergrund) |
| Endpunkte | `/api/admin/postfach/…` (Verwaltung), `/api/mandanten/{mandantId}/postfach/…` |
| Tabellen | `ops.PostfachVerbindungen`, `core.PostfachOrdner`, `core.PostfachNachrichten`, `core.PostfachAnhaenge` (Migration `AddPostfach`) |

**Anmeldung.** OAuth 2.0 mit Autorisierungscode und PKCE. Der Administrator startet in der Verwaltung; der Anbieter schickt den Browser zurück auf `/verwaltung/postfach/verbunden`. Der Code steht dabei im Teil der Adresse hinter `#`, den der Browser nicht an den Server schickt – er kommt so in kein Protokoll. Die Seite entfernt ihn sofort aus der Adresse und reicht ihn einmal per `POST` weiter. Ein begonnenes Anmelden gilt zehn Minuten und nur für den Administrator, der es begonnen hat. (Der Umweg über eine Seite ist nötig, weil das Sitzungs-Cookie `SameSite=Strict` ist und ändernde Anfragen den Kopf `X-HB-Client` brauchen.)

**Was im Key Vault liegt.** `postfach-microsoft-client-secret` und `postfach-google-client-secret` legt eine Person an, die Anwendung liest sie nur. `postfach-token-<Verbindung>` schreibt die Anwendung selbst: der Zugang zu einem Postfach auf Dauer (Refresh-Token). Daraus holt sie sich kurzlebige Zugriffe, die nur im Speicher des Prozesses liegen. Der Tresor hat keinen Löschschutz („Purge Protection“), damit „Trennen“ den Zugang wirklich entfernt.

**Mandantentrennung.** Ordner, Nachrichten und Anhänge setzen `IMandantOwned` um; jede Abfrage sieht nur den geöffneten Mandanten. Der Hintergrundlauf öffnet je Mandant einen eigenen Scope. Ein Index in der Datenbank verhindert, dass ein Ordner zwei Mandanten zugleich zugeordnet ist. Tests versuchen den verbotenen Zugriff auf jeder Adresse.

**Änderungsprotokoll.** Verbinden, Trennen und der Stand einer Verbindung, das Zuordnen und Lösen eines Ordners und das Abhaken einer E-Mail stehen im Protokoll; der abgelegte, gelöschte oder verschobene Beleg ohnehin. Die abgeholte E-Mail und ihre Anhänge sind selbst Zeilen einer Aufzeichnung und werden nicht noch einmal protokolliert.

**Sicherung.** Die neuen Tabellen gehören zur Sicherung. Der Key Vault gehört nicht dazu: Nach dem Zurückspielen in eine neue Umgebung werden die Postfächer neu verbunden; nichts wird doppelt abgeholt.

## 6. Einstellungen

Abschnitt `Postfach` (in Azure als `Postfach__…`, gesetzt über Bicep aus GitHub-Variablen):

| Einstellung | Vorgabe | Bedeutung |
|---|---|---|
| `Enabled`, `KeyVaultUri` | aus | Ohne beides wird nichts abgeholt; die Verwaltung sagt es |
| `Microsoft:ClientId`, `Microsoft:Authority` | –, `consumers` | Anwendungs-ID der App-Registrierung; wer sich anmelden darf (`consumers` = persönliche Microsoft-Konten) |
| `Google:ClientId` | – | Client-ID des OAuth-Clients |
| `Microsoft:ResponseMode`, `Google:ResponseMode` | `fragment` | Wie der Code zurückkommt; `query` als Ausweg, siehe Abschnitt 9 |
| `AbholenAlleMinuten` | 15 | 0 schaltet den Hintergrundlauf ab |
| `MaxNachrichtenJeLauf`, `MaxNachrichtenJeOrdner`, `MaxAnhaengeJeNachricht` | 50, 5.000, 10 | Grenzen eines Laufs |
| `MonatslimitErkennungen` | 200 | Automatische Belegerkennungen je Mandant und Monat |
| `Vorpruefung` | ein | Vorprüfung „Beleg oder nicht“ |

## 7. Zuordner mit Sprachmodell – jetzt nicht

Geprüft wurde auch, ob ein Sprachmodell Beleg, Buchung und Bankzeile zusammenbringen soll, wo die festen Regeln nichts finden. Einschätzung: **in diesem Schritt nicht bauen.**

- Die festen Regeln (`Geschaeftsfall.Vergleichen`, `Bankabgleich.Kandidaten`) verlangen den gleichen Betrag (oder die gleiche Belegnummer beim selben Partner). Sie finden nichts bei: abweichendem Betrag (Skonto, Spesen, Fremdwährung, Trinkgeld), einem Dritten als Partner (PayPal, Kreditkarte), einem frei formulierten Verweis ohne Nummer, einer Sammelzahlung über viele Buchungen oder mehrere Partner.
- Gerade der häufigste dieser Fälle – der Betrag weicht ab – ließe sich nach einem Treffer des Modells nicht abschließen: Zuordnen und Zusammenführen verlangen gleiche Beträge, Skonto kennt der Fachkern nicht. Dort hilft zuerst eine feste Regel, kein Modell.
- Aus der echten Nutzung ist kein solcher Fall belegt; alles Beobachtete finden die Regeln seit Teil B.
- Die Naht bleibt: ein weiterer `IBankVorschlaggeber` und ein Zusatz zu „passende Buchungen“. Wenn er kommt: nur über `IAssistentModell.StrukturiertAsync`, nur Kennungen, die mitgeschickt wurden, nie „eindeutig“, nie gesammelt bestätigbar – eine Person bestätigt.

## 8. Einrichten (einmalig, von Hand)

Zugangsdaten tippt nur eine Person ein, nie die Anwendung und nie ein Werkzeug. Die Rückkehradresse ist die öffentliche Adresse der Anwendung mit `/verwaltung/postfach/verbunden`, zum Beispiel `https://humer-buchhaltung.azurewebsites.net/verwaltung/postfach/verbunden` – ohne Schrägstrich am Ende, genau so bei beiden Anbietern eintragen.

### 8.1 Microsoft (Outlook.com, Microsoft 365)

1. Im Microsoft Entra Admin Center (`entra.microsoft.com`) › „App-Registrierungen“ › „Neue Registrierung“.
2. Name: zum Beispiel „Humer Buchhaltung Postfach“. Unterstützte Kontotypen: **„Konten in einem beliebigen Organisationsverzeichnis und persönliche Microsoft-Konten“**. Umleitungs-URI: Plattform **Web**, die Rückkehradresse von oben. Registrieren.
3. „API-Berechtigungen“ › „Berechtigung hinzufügen“ › Microsoft Graph › **Delegierte Berechtigungen**: `Mail.Read`, `offline_access`, `User.Read`. Keine Anwendungsberechtigungen. Eine Administratorzustimmung ist nicht nötig.
4. „Zertifikate & Geheimnisse“ › „Neuer geheimer Clientschlüssel“ (Laufzeit höchstens 24 Monate – Ablauf im Kalender vormerken). Den **Wert** sofort kopieren; er wird nur einmal gezeigt.
5. Von der Übersicht die „Anwendungs-ID (Client)“ notieren – sie ist kein Geheimnis.

### 8.2 Google (Gmail)

1. In der Google Cloud Console (`console.cloud.google.com`) ein Projekt anlegen, zum Beispiel „Humer Buchhaltung“.
2. „APIs & Dienste“ › „Bibliothek“ › **Gmail API** aktivieren.
3. „Google Auth Platform“ (Zustimmungsbildschirm) einrichten: Nutzertyp **Extern**, App-Name und Kontaktadresse. Unter „Datenzugriff“ den Bereich `https://www.googleapis.com/auth/gmail.readonly` hinzufügen. Unter „Zielgruppe“ den Status auf **„In Produktion“** stellen – nicht „Testing“ lassen: Dort verfällt der Zugang nach sieben Tagen. Die App bleibt ungeprüft; beim Zustimmen zeigt Google deshalb eine Warnseite („Google hat diese App nicht überprüft“), über „Erweitert“ geht es weiter. Das ist für wenige, persönlich bekannte Nutzer vorgesehen (höchstens 100).
4. „Clients“ › „Client erstellen“ › Typ **Webanwendung**, autorisierte Weiterleitungs-URI: die Rückkehradresse von oben.
5. Client-ID notieren (kein Geheimnis) und den Clientschlüssel kopieren.

Vor dem Einrichten die Kontingentseite der Gmail-API lesen (Quelle unten): Dort ist für 01.02.2027 eine Änderung zu „External AI agents“ angekündigt. Diese Anwendung liest ein Postfach mit Zustimmung seines Inhabers und gibt den Inhalt nicht an ein Sprachmodell weiter, außer den ersten Zeichen eines Anhangs für die Vorprüfung; ob die Ankündigung sie betrifft, ist offen.

### 8.3 Azure

1. Im Repository auf GitHub unter „Settings › Secrets and variables › Actions › Variables“ setzen: `POSTFACH_ENABLED` = `true`, `POSTFACH_MICROSOFT_CLIENT_ID`, `POSTFACH_GOOGLE_CLIENT_ID` und – damit man die zwei Clientschlüssel selbst in den Tresor legen darf – `POSTFACH_SECRETS_ADMIN_OBJECT_ID` (die Objekt-ID des eigenen Kontos: `az ad signed-in-user show --query id -o tsv`). Für die Vorprüfung optional `ASSISTENT_GUENSTIGES_DEPLOYMENT` = `gpt-6-luna`.
2. Den Workflow „Deploy infrastructure“ von `main` laufen lassen. Er legt den Key Vault an, gibt der Anwendung Zugriff und setzt die Einstellungen.
3. Die zwei Clientschlüssel in den Tresor legen – im Portal (Key Vault › „Geheimnisse“ › „Generieren/Importieren“) unter genau diesen Namen: `postfach-microsoft-client-secret` und `postfach-google-client-secret`. So steht der Wert in keiner Befehlszeile.
4. In der Anwendung: Verwaltung › Postfach › „Postfach verbinden“. Der Inhaber des Postfachs meldet sich an und stimmt zu. Danach je Mandant den Ordner wählen.

Im Postfach selbst legt der Inhaber die Ordner an (zum Beispiel einen je Firma) und sorgt mit Regeln oder von Hand dafür, dass die E-Mails mit Belegen dort landen. Bei Gmail sind die Ordner „Labels“.

### 8.4 Später

- **Clientschlüssel läuft ab:** neuen erzeugen, im Tresor unter demselben Namen als neue Version ablegen. Verbinden muss niemand neu.
- **„Muss neu verbunden werden“:** Der Inhaber hat das Passwort geändert, die Zustimmung entzogen, oder der Zugang ist abgelaufen. Verwaltung › Postfach › „Neu verbinden“. Ordner und Abgeholtes bleiben.
- **Zustimmung entziehen ohne die Anwendung:** in den Kontoeinstellungen des Anbieters unter den verbundenen Apps.

## 9. Beim ersten echten Verbinden beobachten

Alles ist nach der Dokumentation der Anbieter gebaut (gelesen am 21.12.2026) und gegen nachgespielte Antworten getestet, aber nicht gegen die echten Dienste. Beim ersten Mal ansehen:

| Was | Erwartet | Wenn nicht |
|---|---|---|
| Rückkehr nach der Anmeldung | Adresse endet auf `/verwaltung/postfach/verbunden`, der Code steht hinter `#` und verschwindet sofort | `Postfach:Microsoft:ResponseMode` bzw. `Google:ResponseMode` auf `query` stellen (GitHub-Variable `POSTFACH_…_RESPONSE_MODE`). Dann steht der Code einmal in der Adresse einer Anfrage; er gilt einmal und nützt ohne Clientschlüssel und PKCE-Wert nichts |
| Microsoft, persönliches Konto: Kennungen bleiben gleich, wenn eine E-Mail verschoben wird | Eine abgeholte E-Mail wird nach dem Verschieben in einen anderen Ordner desselben Mandanten nicht noch einmal abgeholt | Sie käme als „schon vorhanden“ zurück – es entsteht kein doppelter Beleg, nur eine Zeile mehr |
| Lebensdauer des Zugangs | Bleibt bestehen, solange er genutzt wird (alle 15 Minuten) | Stand „muss neu verbunden werden“ und Hinweisband; neu verbinden. Für persönliche Microsoft-Konten nennt die Dokumentation keine Dauer |
| Google-Warnseite | Erscheint einmal beim Zustimmen | – |
| Ordnerliste | Alle Ordner mit Pfad, bei Gmail die eigenen Labels und „Posteingang“ | Fehlercode in der Verwaltung notieren |
| Erster Abruf | Belege unter „Noch nicht gebucht“ mit Absender und Betreff; im Protokoll (Application Insights) nur Kennungen | – |
| Günstiges Modell | Bereitstellung `gpt-6-luna` entsteht (Data Zone Standard, Sweden Central) | Fehlt das Kontingent, Variable leer lassen: Dann entscheidet die Standard-Bereitstellung, rund ein halber Cent statt 0,02 Cent je Anhang |

## 10. Kosten

- Key Vault: je 10.000 Zugriffe rund 0,03 US-Dollar; bei einem Abruf alle 15 Minuten wenige Cent im Monat.
- Microsoft Graph und Gmail-API: keine Gebühr in diesem Umfang.
- Vorprüfung: `gpt-6-luna`, Listenpreis am 21.12.2026 0,11 € je Million Eingabe- und 0,55 € je Million Ausgabe-Token – rund 0,02 Cent je Anhang.
- Belegerkennung: wie bisher je Seite (`docs/BELEGERKENNUNG.md`); neu ist nur, dass sie für abgeholte Belege von selbst läuft, bis zur Monatsgrenze.

## 11. Nicht in diesem Schritt

- Zuordner mit Sprachmodell (Abschnitt 7).
- Geschäftspartner aus der Absenderadresse – bei weitergeleiteten E-Mails steht dort die weiterleitende Person.
- Der Text einer E-Mail als Beleg; als Anhang weitergeleitete E-Mails.
- Löschen, Verschieben oder Markieren im Postfach.
- Ein Beleg, der endgültig gelöscht wurde, kommt nicht von selbst wieder: Die E-Mail gilt als abgeholt. Wer ihn doch braucht, lädt die Datei hoch.

## 12. Quellen

Gelesen am 21.12.2026.

Microsoft:

- Berechtigungen (`Mail.Read` delegiert): <https://learn.microsoft.com/en-us/graph/permissions-reference>
- Autorisierungscode-Fluss, `response_mode`, PKCE: <https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-auth-code-flow>
- Refresh-Token (ersetzt sich bei jeder Nutzung, 90 Tage bei Organisationskonten): <https://learn.microsoft.com/en-us/entra/identity-platform/refresh-tokens>
- Kontotypen einer App-Registrierung: <https://learn.microsoft.com/en-us/entra/identity-platform/supported-accounts-validation>
- Unveränderliche Kennungen (`Prefer: IdType="ImmutableId"`): <https://learn.microsoft.com/en-us/graph/outlook-immutable-id>
- Ordner, Nachrichten, Anhänge: <https://learn.microsoft.com/en-us/graph/api/user-list-mailfolders?view=graph-rest-1.0>, <https://learn.microsoft.com/en-us/graph/api/mailfolder-list-childfolders?view=graph-rest-1.0>, <https://learn.microsoft.com/en-us/graph/api/user-list-messages?view=graph-rest-1.0>, <https://learn.microsoft.com/en-us/graph/api/message-list-attachments?view=graph-rest-1.0>, <https://learn.microsoft.com/en-us/graph/api/attachment-get?view=graph-rest-1.0>
- Grenzen (10.000 Anfragen in 10 Minuten, 4 gleichzeitig je Anwendung und Postfach): <https://learn.microsoft.com/en-us/graph/throttling-limits>
- Key Vault mit RBAC, Rollen: <https://learn.microsoft.com/en-us/azure/key-vault/general/rbac-guide>, <https://learn.microsoft.com/en-us/azure/role-based-access-control/built-in-roles/security>
- Anmeldung ohne Clientschlüssel über die Managed Identity (für persönliche Konten nicht dokumentiert, deshalb Clientschlüssel im Tresor): <https://learn.microsoft.com/en-us/entra/workload-id/workload-identity-federation-config-app-trust-managed-identity>
- Modelle, Preise, Laufzeit: <https://learn.microsoft.com/azure/foundry/foundry-models/concepts/models-sold-directly-by-azure>, <https://learn.microsoft.com/azure/foundry/openai/how-to/reasoning>, <https://learn.microsoft.com/azure/foundry/openai/concepts/model-retirement-schedule>, <https://prices.azure.com/api/retail/prices>

Google:

- Bereiche der Gmail-API (`gmail.readonly` ist „restricted“): <https://developers.google.com/workspace/gmail/api/auth/scopes>
- OAuth für Webanwendungen, `access_type=offline`, Widerruf: <https://developers.google.com/identity/protocols/oauth2/web-server>, <https://developers.google.com/identity/protocols/oauth2>
- Nachrichten, Anhänge, Labels, Suche: <https://developers.google.com/workspace/gmail/api/reference/rest/v1/users.messages/list>, <https://developers.google.com/workspace/gmail/api/reference/rest/v1/users.messages>, <https://developers.google.com/workspace/gmail/api/reference/rest/v1/users.messages.attachments/get>, <https://developers.google.com/workspace/gmail/api/reference/rest/v1/users.labels>, <https://developers.google.com/workspace/gmail/api/guides/filtering>
- Kontingente und Ankündigungen: <https://developers.google.com/workspace/gmail/api/reference/quota>
- Status „Testing“ und „In Produktion“, ungeprüfte Apps, Nutzertypen: <https://support.google.com/cloud/answer/15549945>, <https://support.google.com/cloud/answer/13464323>, <https://support.google.com/cloud/answer/7454865>
- Prüfung bei „restricted scopes“: <https://developers.google.com/identity/protocols/oauth2/production-readiness/restricted-scope-verification>
