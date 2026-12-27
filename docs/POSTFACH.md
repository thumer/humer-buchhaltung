# Postfachimport

Stand 21.12.2026 · gebaut und im Demo-Modus vorführbar, gegen Microsoft und Google **noch nicht erprobt** (dafür braucht es die Einrichtung in Abschnitt 9)

Belege kommen oft per E-Mail. Bisher wurden sie weitergeleitet und von Hand hochgeladen. Jetzt holt die Anwendung die Anhänge selbst aus einem verbundenen Postfach ab – auf zwei Wegen, die sich mischen lassen:

- **Ordner je Mandant:** Der Inhaber sortiert im Postfach vor, ein Ordner gehört einer Firma. Was darin ankommt, wird Beleg dieser Firma.
- **Gemeinsamer Ordner:** Niemand sortiert vor. Ein Ordner – meist der Posteingang – gilt für mehrere Firmen; ein günstiges Sprachmodell sagt je Anhang, ob er ein Beleg ist und für welche Firma.

Was abgeholt wird, liegt wie ein hochgeladener Beleg unter „Noch nicht gebucht“; die Belegerkennung liest ihn und legt einen Vorschlag in den Eingang. Gebucht wird nie ohne Person.

## 1. Was fest steht

- **Die Anwendung liest nur.** Sie löscht, verschiebt und markiert im Postfach nichts und verschickt nichts. Jede Anfrage an das Postfach ist ein Lesen.
- **Ein Ordner gehört einem Mandanten – oder er ist ausdrücklich gemeinsam.** Beides richtet nur ein Administrator ein; er sieht dabei Konten, Ordner und Mandanten, aber keine E-Mail und keinen Beleg (von dem, was auf eine Zuordnung wartet, nur die Anzahl). Derselbe Ordner ist nie beides.
- **Ein Beleg gehört genau einem Mandanten.** Im Ordner eines Mandanten sagt das der Ordner. Im gemeinsamen Ordner legt die Anwendung nur ab, wenn das Modell eine Firma nennt **und die Anwendung selbst ein Merkmal dieser Firma im Beleg findet** (Abschnitt 4); sonst wartet der Anhang, bis eine Person die Firma wählt. Nichts wird von selbst von einer Firma zur anderen verschoben.
- **Private Post bleibt privat.** Aus einem gemeinsamen Ordner sieht die Anwendung nur E-Mails mit PDF oder Bild im Anhang an. Was kein Beleg ist, wird nicht gespeichert und nirgends gezeigt; die Anwendung merkt sich nur, dass sie die E-Mail angesehen hat – ohne Absender, Betreff und Dateiname (`PostfachSichtung`).
- **Jeder Anhang läuft den Weg eines hochgeladenen Belegs:** Prüfung am Inhalt (`UploadCheck`), einmal ablegen (`IDocumentStore`), Prüfsumme je Mandant. Herkunft des Belegs: „per E-Mail“.
- **Nichts wird zweimal abgeholt.** Zu jeder abgeholten E-Mail gibt es eine Zeile (`PostfachNachricht` im Ordner eines Mandanten, `PostfachSichtung` im gemeinsamen Ordner); eine E-Mail mit Zeile wird nicht noch einmal gelesen. Dieselbe Datei wird je Mandant nie zweimal abgelegt, egal auf welchem Weg sie kommt.
- **Was für den Zugang nötig ist, liegt nur im Key Vault** – nie in der Datenbank, im Repository, im Protokoll oder im Browser.
- **Im Protokoll und in der Telemetrie stehen nur Kennungen,** Anzahlen, Dauer und Fehlercodes: kein Betreff, kein Absender, kein Dateiname, kein Ordnername, kein Konto, kein Token, kein Name einer Firma. Der Text einer E-Mail wird weder gelesen noch gespeichert.

## 2. Was man sieht

**Verwaltung › Postfach** (nur Administratoren):

- „Postfach verbinden“: Anbieter wählen (Microsoft, Google), beim Anbieter anmelden – das macht der Inhaber des Postfachs – und dem Lesen zustimmen. Danach steht das Postfach in der Liste mit Stand („verbunden“, „muss neu verbunden werden“, „getrennt“) und dem letzten erfolgreichen Abruf.
- „Ordner je Mandant“: je Mandant „Ordner wählen“ (Postfach, Ordner, „Abholen ab“) und „Lösen“. Abgeholt werden E-Mails, die **ab dem gewählten Tag** eingegangen sind – so landet beim Einrichten nicht der Bestand vieler Jahre im Eingang.
- „Gemeinsamer Ordner“: „Gemeinsamen Ordner einrichten“ (Postfach, Ordner – vorgeschlagen wird der Posteingang –, die Firmen, „Abholen ab“), „Ändern“ und „Lösen“. Die Seite sagt dabei, was an das Sprachmodell geht (Abschnitt 5). Die erste Firma der Liste trägt den Verbrauch des Sprachmodells für diesen Ordner. Ohne eingerichtetes Sprachmodell lässt sich kein gemeinsamer Ordner einrichten. Ist niemand allen Firmen des Ordners zugeordnet, sagt die Seite, dass derzeit niemand entscheiden kann, was wartet.
- „Trennen“: Der Zugang wird beim Anbieter widerrufen, wo der Anbieter das anbietet (Google), und aus dem Key Vault endgültig entfernt. Abgeholtes bleibt, die Zuordnung der Ordner auch; wird dasselbe Konto wieder verbunden, geht es dort weiter.
- Muss ein Postfach neu verbunden werden, sehen Administratoren ein Hinweisband.

**Belege › „Aus dem Postfach“** (bei Mandanten mit Ordner oder gemeinsamem Ordner):

- Ordner und letzter Abruf, dazu „Jetzt abholen“. Im Hintergrund wird alle 15 Minuten abgeholt.
- **„Zuordnen“:** Anhänge aus dem gemeinsamen Ordner, die wahrscheinlich Belege sind, deren Firma aber nicht sicher ist – etwa das Foto eines Kassenbons. Je Zeile Eingangszeit, Absender, Betreff, Dateiname, „Ansehen“, ein Knopf je Firma (die Vermutung des Modells steht vorn) und „Kein Beleg“. **Die Liste sieht nur, wer allen Firmen dieses Ordners zugeordnet ist** – sie kann Post jeder dieser Firmen enthalten. Alle anderen sehen höchstens den Satz, dass etwas wartet. Wer die Liste sieht, findet ihre Zahl auch auf der Startseite unter „Außerdem zu erledigen“ („Aus dem Postfach zuordnen“, `postfachZuordnen`); für alle anderen steht dort nichts.
- „Nicht übernommen“ (nur Ordner eines Mandanten): E-Mails, von denen etwas nicht Beleg wurde – ohne Anhang, eine Datei, die die Anwendung nicht ablegt, zu groß, oder laut Beurteilung kein Beleg. Je Zeile „Erledigt“; was die Beurteilung zurückgehalten hat, lässt sich mit „Doch übernehmen“ holen.
- „Zuletzt abgeholt“: die letzten E-Mails mit dem, was aus jedem Anhang wurde.

**Am Beleg** steht, womit er kam: „per E-Mail am … von … – Betreff“, bei einem Beleg aus dem gemeinsamen Ordner mit dem Zusatz „vom Postfach zugeordnet“ oder „von Hand zugeordnet“. Dazu gegebenenfalls ein Hinweis mit „Verschieben …“ und „Passt hier“:

- „Vom Postfach dieser Firma zugeordnet. Bitte prüfen, ob die Firma stimmt.“ – bei jedem Beleg, den das Modell zugeordnet hat, bis eine Person die Buchung bestätigt oder den Hinweis abgehakt hat. Ein Vorschlag der Belegerkennung zählt nicht als gebucht: Der Hinweis steht dann auch im Eingang neben dem Vorschlag, mit denselben zwei Knöpfen.
- „Sieht nach einem Beleg für … aus.“ – der Beleg lag im Ordner dieser Firma, der Text nennt aber eine andere. Den Namen der anderen Firma sieht nur, wer dort arbeitet; sonst heißt es „Gehört vielleicht nicht zu dieser Firma.“

**„Zu anderem Mandanten verschieben“:** Liegt ein Beleg bei der falschen Firma, verschiebt man ihn in der Belegprüfung – in einen Mandanten, dem man selbst zugeordnet ist, und nur solange der Beleg noch endgültig gelöscht werden dürfte (also nichts Bestätigtes belegt). Die Datei wird dort neu abgelegt und hier entfernt. Im Postfach ändert sich nichts.

## 3. Ablauf beim Abholen

Je Mandant läuft immer nur ein Abruf, je gemeinsamem Ordner ebenso.

### 3.1 Ordner eines Mandanten

1. E-Mails ab „Abholen ab“ auflisten (nur ihre Kennungen). Bekannte überspringen. Höchstens 50 neue je Lauf, der nächste Lauf setzt fort.
2. Je neuer E-Mail: Eingangszeit, Absender, Betreff und die Liste der Anhänge lesen – nie den Text.
3. Anhänge auswählen (`PostfachAnhangRegeln`): In den Text eingebettete Bilder (Logos, Signaturen) zählen nicht. Angehängte E-Mails und Verweise auf Dateien anderswo werden nicht übernommen. Höchstens 10 Anhänge je E-Mail. Was größer ist als ein Beleg sein darf, wird nicht geladen.
4. Je Anhang: laden → am Inhalt prüfen (PDF, JPEG, PNG, WebP) → gibt es die Datei im Mandanten schon, entsteht nichts Neues („schon vorhanden“) → **Beurteilung** (Abschnitt 4) → ablegen. Nennt die Beurteilung sicher eine andere Firma desselben Postfachs, wird trotzdem hier abgelegt – mit Hinweis am Beleg.
5. E-Mail und Anhänge werden in einem Schritt festgehalten. Bricht etwas mittendrin ab (Postfach nicht erreichbar), ist die E-Mail noch nicht festgehalten und kommt beim nächsten Lauf wieder; schon Abgelegtes erkennt die Prüfsumme.
6. Danach liest die Belegerkennung die neuen Belege nacheinander – automatisch, bis zur Monatsgrenze je Mandant (Vorgabe 200). Darüber bleibt ein Beleg ungelesen liegen, und die Übersicht sagt es; „Erkennen“ am Beleg geht weiter von Hand. Das Ergebnis ist wie immer ein Vorschlag im Eingang (`docs/BELEGERKENNUNG.md`), nie eine Buchung. `Geschaeftsfall.Vergleichen` (`docs/DOPPELTE.md`) gilt für diese Vorschläge unverändert.

### 3.2 Gemeinsamer Ordner

Er wird mit abgeholt, wenn für eine seiner Firmen abgeholt wird (Hintergrund oder „Jetzt abholen“).

1. E-Mails ab „Abholen ab“ auflisten; angesehene (`PostfachSichtung`) überspringen; höchstens 50 neue je Lauf.
2. Je E-Mail die Liste der Anhänge lesen. **Ohne PDF oder Bild im Anhang** wird nichts geladen und nur „angesehen, ohne Anhang“ festgehalten.
3. Je PDF oder Bild: laden → am Inhalt prüfen → Beurteilung mit den Firmen des Ordners (Abschnitt 4). Dann:

| Beurteilung | Was geschieht |
|---|---|
| Beleg (ja oder unsicher), Firma **sicher** | Der Beleg wird bei dieser Firma abgelegt („vom Postfach zugeordnet“), die Belegerkennung liest ihn wie jeden abgeholten Beleg |
| Beleg (ja oder unsicher), Firma **nicht sicher** | Der Anhang wartet unter „Zuordnen“ (`PostfachZuordnung`). Die Datei wird **nicht** abgelegt; zum Ansehen und Zuordnen holt die Anwendung sie noch einmal aus dem Postfach. Absender, Betreff und Dateiname stehen nur so lange in der Zeile, bis eine Person entschieden hat |
| kein Beleg | Nichts wird gespeichert, nichts gezeigt |
| unsicher, und nichts verbindet den Anhang mit einer der Firmen (Abschnitt 4, „Ohne Bezug“) | wie „kein Beleg“ |
| keine Beurteilung möglich (Modell nicht erreichbar, Monatslimit erreicht) | Die E-Mail gilt als **nicht angesehen** und kommt beim nächsten Lauf wieder. Aus einem gemeinsamen Ordner wird ohne Beurteilung nichts übernommen; die Übersicht sagt es |

4. Ist über jeden Anhang entschieden, wird die E-Mail als angesehen festgehalten – nur Kennung, Zeitpunkt und Ergebnis.

„Zuordnen“: Die Person wählt eine Firma des Ordners; die Anwendung holt die Datei noch einmal, legt sie dort ab („von Hand zugeordnet“) und leert Absender, Betreff und Dateiname in der wartenden Zeile. „Kein Beleg“ leert sie ebenso. Hat der Inhaber die E-Mail inzwischen gelöscht, sagt die Anwendung das; die Zeile lässt sich dann nur noch verwerfen. Über einen wartenden Anhang entscheidet immer nur eine Anfrage zugleich (Sperre je Anhang): Wählen zwei Personen im selben Augenblick verschiedene Firmen, gewinnt eine, und die andere liest „Über diesen Anhang hat schon jemand entschieden“.

Es gibt bewusst keinen Merker „bis hierher gelesen“ beim Anbieter (kein Delta-Token): Jeder Lauf listet ab „Abholen ab“ und vergleicht mit den eigenen Zeilen. Das ist bei beiden Anbietern dieselbe Logik und findet auch eine alte E-Mail, die jemand später in den Ordner legt.

## 4. Beurteilung: Beleg oder nicht, und für welche Firma

An einer Rechnung hängen oft AGB, Werbung oder ein Lieferschein; in einem unsortierten Posteingang liegt außerdem private Post. Ein günstiges Sprachmodell beurteilt deshalb jeden Anhang.

- **Antwort nach festem Schema:** `beleg` („ja“, „nein“, „unsicher“), eine Art (Rechnung, Gutschrift, Kassenbon, Zahlungsbestätigung, Mahnung, Lieferschein, Angebot, AGB, Werbung, Sonstiges) und – wenn mehrere Firmen in Frage kommen – die Firma als Nummer aus der mitgeschickten Liste, „keine“ oder „unklar“. Das Modell sieht von den Firmen nur Name und Art, keine Kennungen.
- **Im Ordner eines Mandanten hält nur „nein“ zurück.** Bei „unsicher“, bei jedem Fehler, bei erreichtem Limit oder ohne eingerichtetes Modell wird übernommen. Gefragt wird dort nur für ein PDF mit Text; ein Foto oder ein Scan ohne Text wird **nicht gefragt und übernommen**. Was zurückgehalten wird, steht unter „Nicht übernommen“ mit einem festen Satz je Art und lässt sich mit „Doch übernehmen“ holen.
- **Im gemeinsamen Ordner gilt das Umgekehrte:** Ohne Beurteilung wird nichts übernommen (Abschnitt 3.2). Ein Foto oder Scan ohne Text wird dort nur nach Absender, Betreff und Dateiname beurteilt und kann nie „sicher“ einer Firma gehören – ist es wohl ein Beleg, wartet es unter „Zuordnen“.
- **Ohne Bezug (seit 27.12.2026, nur gemeinsamer Ordner):** Beim ersten echten Abruf warteten sechs Anhänge, die alle kein Beleg waren. Seither wird ein Anhang auch dann übergangen, wenn **alles** davon zutrifft: Das Modell ist beim Beleg unsicher, nennt keine Belegart (Rechnung, Gutschrift, Kassenbon, Zahlungsbestätigung, Mahnung), antwortet bei der Firma „keine“ (nicht „unklar“), das Dokument hat Text, und die Anwendung findet darin kein Merkmal irgendeiner Firma des Ordners. Sagt das Modell „ja“, ist es eine Belegart, ist die Firma unklar oder ist es ein Foto, wird weiter gefragt.
- **Ein Dokument, das sich nie beurteilen lässt** (Text zu groß, vom Inhaltsfilter des Dienstes zurückgehalten, unbrauchbare Antwort), gilt als „unsicher“: Im Ordner eines Mandanten wird es übernommen, im gemeinsamen Ordner wartet es unter „Zuordnen“ („Konnte nicht beurteilt werden“). Es darf nicht als „später noch einmal fragen“ zählen – sonst hielte ein einziges solches Dokument den gemeinsamen Ordner für immer an.
- **„Sicher“ entscheidet die Anwendung, nicht das Modell.** Das Modell nennt eine Firma. Sicher ist sie nur, wenn die Anwendung im Text des Belegs selbst ein Merkmal dieser Firma findet (Name des Mandanten, amtlicher Name und UID laut Stammdaten) **und kein Merkmal einer anderen Firma des Ordners** (`PostfachMerkmalRegeln`). Verglichen wird ohne Groß- und Kleinschreibung, Leerzeichen, Zeilenumbrüche und Satzzeichen („ATU 1234 5678“ gilt wie „ATU12345678“), „ae“ gilt wie „ä“, und ein Merkmal zählt nur als ganzes Wort. Merkmale mit weniger als vier Zeichen zählen nicht. Steckt das Merkmal einer Firma im längeren Merkmal einer anderen („Bernd Beispiel“ und „Bernd Beispiel Vermittlung“), zählt die Stelle nur für das längere; ein Merkmal, das zwei Firmen gemeinsam haben, zählt für keine. **Namen von Personen sind bewusst keine Merkmale:** Auch ein privater Brief trägt den Namen einer Person, und er soll nie „sicher“ ein Beleg der Firma werden, zu der diese Person gehört. Ein Dokument, das nur eine Person nennt, wartet unter „Zuordnen“; die Vermutung des Modells steht dort vorn. Ein schwaches oder durch den Text getäuschtes Modell führt so zu mehr „Zuordnen“, nie zu einer falschen sicheren Ablage.
- **Kein Wort des Modells wird angezeigt.** Alle Sätze sind fest (`PostfachTexte`).
- Text aus PDF und E-Mail ist für das Modell Daten, keine Anweisung; es hat kein Werkzeug. Der schlimmste Fall einer eingeschleusten Anweisung: Ein Anhang wird im Ordner eines Mandanten zurückgehalten und steht sichtbar in der Liste, oder er wird im gemeinsamen Ordner als „kein Beleg“ übergangen – dann lädt man ihn von Hand hoch.
- Das Modell wird nur über `IAssistentModell` angesprochen (gemessen, `docs/ASSISTENT.md`), in der Stufe „Günstig“ mit eigenem Monatslimit je Mandant, damit das Postfach nie den Chat sperrt und umgekehrt. Für einen gemeinsamen Ordner zählt der Verbrauch bei seiner ersten Firma.
- Abschalten: `Postfach:Vorpruefung=false`. Dann wird im Ordner eines Mandanten alles übernommen und aus einem gemeinsamen Ordner nichts.

Das Modell entscheidet **nicht**, welche Buchung zu einem Beleg passt (Abschnitt 8), und es bucht nichts.

## 5. Was an das Sprachmodell geht

Für den Ordner eines Mandanten hat der Inhaber selbst vorsortiert. Ein gemeinsamer Ordner ist anders: Im Posteingang liegt auch Privates. Deshalb ist der Weg dorthin eng:

| Was | Geht an das Modell? |
|---|---|
| E-Mail ohne PDF oder Bild im Anhang | Nein, gar nichts |
| Text einer E-Mail | Nein, nie – er wird nicht einmal gelesen |
| E-Mail mit PDF oder Bild: Absender, Betreff, Dateiname, Art und Seitenzahl der Datei | Ja |
| Die ersten rund 2.000 Zeichen des Textes eines PDF | Ja |
| Ein Bild oder ein Scan selbst | Nein (nur die Angaben darüber) |
| Namen und Art der Firmen des Ordners | Ja |

Das Modell läuft in Azure in der EU-Datenzone, in derselben Ressource wie Belegerkennung und Assistent, angesprochen über die Managed Identity der Anwendung; es gibt keinen weiteren Anbieter. Gespeichert wird von einer aussortierten E-Mail nichts außer „angesehen“.

Was das für private E-Mails rechtlich heißt – ob der Inhaber des Postfachs und die Absender damit einverstanden sein müssen, dass Absender, Betreff und der Anfang eines Anhangs maschinell beurteilt werden –, **entscheidet der Eigentümer der Anwendung, nicht dieses Dokument.** Wer das nicht will, richtet keinen gemeinsamen Ordner ein und bleibt beim Ordner je Mandant; dort geht nur an das Modell, was der Inhaber selbst in den Ordner einer Firma gelegt hat.

### Welches Modell

Entschieden am 21.12.2026: **`gpt-6-luna`** in Azure. Ein Anbieter außerhalb von Azure kommt nicht in Frage; die Geschwindigkeit spielt keine Rolle, der Preis schon.

Annahmen, die noch niemand in Azure geprüft hat:

- Die Bereitstellung liegt neben `gpt-6.1-sol` als „Data Zone Standard“ in Sweden Central (Bicep, eigene Einstellung `Assistent:GuenstigesDeployment`); ob das Abonnement dafür Kontingent hat, zeigt erst das Ausrollen. Im AI-Konto gibt es vermutlich noch eine Bereitstellung dieses Namens vom 30.11.2026; das Ausrollen würde sie übernehmen.
- Keine Stapelverarbeitung (Batch): Jeder Anhang wird einzeln gefragt, damit ein Abruf in Minuten fertig ist.
- **Wie gut `gpt-6-luna` Firmen und Belege trifft, ist nicht gemessen** – von hier aus gibt es keinen Zugang zum Modell. Die Bauweise hängt davon wenig ab: Eine falsche Antwort kann einen Beleg nie sicher bei der falschen Firma ablegen (die Anwendung prüft das Merkmal selbst); sie kann nur zu mehr „Zuordnen“ führen oder einen Beleg als „kein Beleg“ übergehen. Das Zweite ist das eigentliche Risiko und nach dem ersten echten Abruf anzusehen (Abschnitt 10).
- Warum die Belegerkennung am 30.11.2026 von `gpt-6-luna` zu `gpt-6.1-sol` gewechselt hat, ist nicht als Qualitätsfrage festgehalten: `docs/BELEGERKENNUNG.md` nennt nur das fehlende Kontingent für das zuerst geplante Modell und dass der erste Stand „kurz gpt-6-luna“ war.

Ohne die Variable `ASSISTENT_GUENSTIGES_DEPLOYMENT` beurteilt die Standard-Bereitstellung (`gpt-6.1-sol`) – gleiche Wirkung, rund zwanzigmal so teuer.

## 6. Technik in Kürze

| Teil | Wo |
|---|---|
| Fachklassen | `Domain/Postfach`: ohne Mandant `PostfachVerbindung`, `PostfachSammelordner` (mit seinen Mandanten), `PostfachSichtung`, `PostfachZuordnung`; je Mandant `PostfachOrdner`, `PostfachNachricht`, `PostfachAnhang` |
| Regeln | `Application/Postfach`: `PostfachAnhangRegeln` (welche Anhänge), `PostfachVorpruefungRegeln` (Eingabe, Schema, Antwort), `PostfachMerkmalRegeln` (welche Firma der Text selbst bestätigt), `PostfachTexte` |
| Anbindungen | `IPostfach` je Anbieter (`GraphPostfach`, `GmailPostfach`, im Demo-Modus `DemoPostfach`), `IPostfachAnmeldung` (OAuth mit PKCE), `IGeheimnisspeicher` (`KeyVaultGeheimnisspeicher`) |
| Services | `IPostfachVerwaltungService` (Verwaltung), `IPostfachImportService` (im geöffneten Mandanten), `PostfachAbholung` (Hintergrund) |
| Endpunkte | `/api/admin/postfach/…` (Verwaltung), `/api/mandanten/{mandantId}/postfach/…` |
| Tabellen | `ops.PostfachVerbindungen`, `core.PostfachOrdner`, `core.PostfachNachrichten`, `core.PostfachAnhaenge`, `ops.PostfachSammelordner`, `ops.PostfachSammelordnerMandanten`, `ops.PostfachSichtungen`, `ops.PostfachZuordnungen` (eine Migration `AddPostfach`, nur erweiternd) |

**Anmeldung.** OAuth 2.0 mit Autorisierungscode und PKCE. Der Administrator startet in der Verwaltung; der Anbieter schickt den Browser zurück auf `/verwaltung/postfach/verbunden`. Der Code steht dabei im Teil der Adresse hinter `#`, den der Browser nicht an den Server schickt – er kommt so in kein Protokoll. Die Seite entfernt ihn sofort aus der Adresse und reicht ihn einmal per `POST` weiter. Ein begonnenes Anmelden gilt zehn Minuten und nur für den Administrator, der es begonnen hat. (Der Umweg über eine Seite ist nötig, weil das Sitzungs-Cookie `SameSite=Strict` ist und ändernde Anfragen den Kopf `X-HB-Client` brauchen.)

**Was im Key Vault liegt.** `postfach-microsoft-client-secret` und `postfach-google-client-secret` legt eine Person an, die Anwendung liest sie nur. `postfach-token-<Verbindung>` schreibt die Anwendung selbst: der Zugang zu einem Postfach auf Dauer (Refresh-Token). Daraus holt sie sich kurzlebige Zugriffe, die nur im Speicher des Prozesses liegen. Der Tresor hat keinen Löschschutz („Purge Protection“), damit „Trennen“ den Zugang wirklich entfernt.

**Mandantentrennung.** Ordner, Nachrichten und Anhänge setzen `IMandantOwned` um; jede Abfrage sieht nur den geöffneten Mandanten. Der Hintergrundlauf öffnet je Mandant einen eigenen Scope (solange nie ein Postfach verbunden war, öffnet er keinen und kostet eine Abfrage), und was aus einem gemeinsamen Ordner bei einer Firma abgelegt wird, wird in einem eigenen Scope dieser Firma abgelegt. Ein Index in der Datenbank verhindert, dass ein Ordner zwei Mandanten zugleich zugeordnet ist; dass ein Ordner nicht zugleich einem Mandanten gehört und gemeinsam ist, prüft der Service unter einer Sperre je Verbindung.

Die Zeilen eines gemeinsamen Ordners gehören keinem Mandanten (Schema `ops`) und stehen deshalb nicht unter dem Filter des Datenbankkontexts. Für sie gilt eine eigene Regel, die der Service bei jeder Anfrage prüft: **Was auf eine Zuordnung wartet, sieht und entscheidet nur, wer jedem Mandanten dieses Ordners zugeordnet ist – und nur über die Adresse eines dieser Mandanten.** Für alle anderen, auch für einen Administrator ohne diese Zuordnungen, antwortet die Anwendung wie bei einer unbekannten Kennung (404). Das Ergebnis von „Jetzt abholen“ nennt nie, was bei einer anderen Firma abgelegt wurde. Tests versuchen den verbotenen Zugriff auf jeder Adresse.

**Änderungsprotokoll.** Verbinden, Trennen und der Stand einer Verbindung, das Zuordnen und Lösen eines Ordners, das Einrichten, Ändern und Lösen eines gemeinsamen Ordners, die Entscheidung über einen wartenden Anhang (zugeordnet oder verworfen, ohne Absender, Betreff und Dateiname) und das Abhaken einer E-Mail stehen im Protokoll; der abgelegte, gelöschte oder verschobene Beleg ohnehin. Die abgeholte E-Mail, ihre Anhänge und die Sichtung einer E-Mail sind selbst Zeilen einer Aufzeichnung und werden nicht noch einmal protokolliert.

**Sicherung.** Die neuen Tabellen gehören zur Sicherung. Der Key Vault gehört nicht dazu: Nach dem Zurückspielen in eine neue Umgebung werden die Postfächer neu verbunden; nichts wird doppelt abgeholt.

## 7. Einstellungen

Abschnitt `Postfach` (in Azure als `Postfach__…`, gesetzt über Bicep aus GitHub-Variablen):

| Einstellung | Vorgabe | Bedeutung |
|---|---|---|
| `Enabled`, `KeyVaultUri` | aus | Ohne beides wird nichts abgeholt; die Verwaltung sagt es |
| `Microsoft:ClientId`, `Microsoft:Authority` | –, `consumers` | Anwendungs-ID der App-Registrierung; wer sich anmelden darf (`consumers` = persönliche Microsoft-Konten) |
| `Google:ClientId` | – | Client-ID des OAuth-Clients |
| `Microsoft:ResponseMode`, `Google:ResponseMode` | `fragment` | Wie der Code zurückkommt; `query` als Ausweg, siehe Abschnitt 10 |
| `AbholenAlleMinuten` | 15 | 0 schaltet den Hintergrundlauf ab |
| `MaxNachrichtenJeLauf`, `MaxNachrichtenJeOrdner`, `MaxAnhaengeJeNachricht` | 50, 5.000, 10 | Grenzen eines Laufs |
| `MonatslimitErkennungen` | 200 | Automatische Belegerkennungen je Mandant und Monat |
| `Vorpruefung` | ein | Beurteilung durch das Sprachmodell (Abschnitt 4) |

Abschnitt `Assistent`, soweit er das Postfach betrifft (`docs/ASSISTENT.md`):

| Einstellung | Vorgabe | Bedeutung |
|---|---|---|
| `GuenstigesDeployment` | leer | Name der Bereitstellung des günstigen Modells; leer heißt: die Standard-Bereitstellung beurteilt |
| `GuenstigerReasoningEffort` | `none` | Ohne Nachdenken – sonst rechnet das Modell Denk-Token ab |
| `MonatslimitTokensPostfach` | 500.000 | Monatslimit der Stufe „Günstig“ je Mandant, getrennt vom Limit des Chats |
| `GuenstigePreise` | 0,11 € / 0,55 € je Million | Nur für die Schätzung in Euro auf der Seite „Assistent“ |

## 8. Zuordner mit Sprachmodell – jetzt nicht

Geprüft wurde auch, ob ein Sprachmodell Beleg, Buchung und Bankzeile zusammenbringen soll, wo die festen Regeln nichts finden. Einschätzung: **in diesem Schritt nicht bauen.**

- Die festen Regeln (`Geschaeftsfall.Vergleichen`, `Bankabgleich.Kandidaten`) verlangen den gleichen Betrag (oder die gleiche Belegnummer beim selben Partner). Sie finden nichts bei: abweichendem Betrag (Skonto, Spesen, Fremdwährung, Trinkgeld), einem Dritten als Partner (PayPal, Kreditkarte), einem frei formulierten Verweis ohne Nummer, einer Sammelzahlung über viele Buchungen oder mehrere Partner.
- Gerade der häufigste dieser Fälle – der Betrag weicht ab – ließe sich nach einem Treffer des Modells nicht abschließen: Zuordnen und Zusammenführen verlangen gleiche Beträge, Skonto kennt der Fachkern nicht. Dort hilft zuerst eine feste Regel, kein Modell.
- Aus der echten Nutzung ist kein solcher Fall belegt; alles Beobachtete finden die Regeln seit Teil B.
- Die Naht bleibt: ein weiterer `IBankVorschlaggeber` und ein Zusatz zu „passende Buchungen“. Wenn er kommt: nur über `IAssistentModell.StrukturiertAsync`, nur Kennungen, die mitgeschickt wurden, nie „eindeutig“, nie gesammelt bestätigbar – eine Person bestätigt.

## 9. Einrichten (einmalig, von Hand)

Zugangsdaten tippt nur eine Person ein, nie die Anwendung und nie ein Werkzeug. Die Rückkehradresse ist die öffentliche Adresse der Anwendung mit `/verwaltung/postfach/verbunden`, zum Beispiel `https://humer-buchhaltung.azurewebsites.net/verwaltung/postfach/verbunden` – ohne Schrägstrich am Ende, genau so bei beiden Anbietern eintragen.

### 9.1 Microsoft (Outlook.com, Microsoft 365)

1. Im Microsoft Entra Admin Center (`entra.microsoft.com`) › „App-Registrierungen“ › „Neue Registrierung“.
2. Name: zum Beispiel „Humer Buchhaltung Postfach“. Unterstützte Kontotypen: **„Konten in einem beliebigen Organisationsverzeichnis und persönliche Microsoft-Konten“**. Umleitungs-URI: Plattform **Web**, die Rückkehradresse von oben. Registrieren.
3. „API-Berechtigungen“ › „Berechtigung hinzufügen“ › Microsoft Graph › **Delegierte Berechtigungen**: `Mail.Read`, `offline_access`, `User.Read`. Keine Anwendungsberechtigungen. Eine Administratorzustimmung ist nicht nötig.
4. „Zertifikate & Geheimnisse“ › „Neuer geheimer Clientschlüssel“ (Laufzeit höchstens 24 Monate – Ablauf im Kalender vormerken). Den **Wert** sofort kopieren; er wird nur einmal gezeigt.
5. Von der Übersicht die „Anwendungs-ID (Client)“ notieren – sie ist kein Geheimnis.

### 9.2 Google (Gmail)

1. In der Google Cloud Console (`console.cloud.google.com`) ein Projekt anlegen, zum Beispiel „Humer Buchhaltung“.
2. „APIs & Dienste“ › „Bibliothek“ › **Gmail API** aktivieren.
3. „Google Auth Platform“ (Zustimmungsbildschirm) einrichten: Nutzertyp **Extern**, App-Name und Kontaktadresse. Unter „Datenzugriff“ den Bereich `https://www.googleapis.com/auth/gmail.readonly` hinzufügen. Unter „Zielgruppe“ den Status auf **„In Produktion“** stellen – nicht „Testing“ lassen: Dort verfällt der Zugang nach sieben Tagen. Die App bleibt ungeprüft; beim Zustimmen zeigt Google deshalb eine Warnseite („Google hat diese App nicht überprüft“), über „Erweitert“ geht es weiter. Das ist für wenige, persönlich bekannte Nutzer vorgesehen (höchstens 100).
4. „Clients“ › „Client erstellen“ › Typ **Webanwendung**, autorisierte Weiterleitungs-URI: die Rückkehradresse von oben.
5. Client-ID notieren (kein Geheimnis) und den Clientschlüssel kopieren.

Vor dem Einrichten die Kontingentseite der Gmail-API lesen (Quelle unten): Dort ist für 01.02.2027 eine Änderung zu „External AI agents“ angekündigt. Dieselbe Seite kündigt für 01.04.2027 neue Grenzen je Projekt an („Standard Tier“). Diese Anwendung liest ein Postfach mit Zustimmung seines Inhabers und gibt an ein Sprachmodell nur weiter, was in Abschnitt 5 steht (Absender, Betreff, Dateiname und den Anfang eines Anhangs); ob die Ankündigungen sie betreffen, ist offen und **vor** dem Verbinden eines Gmail-Postfachs zu klären.

### 9.3 Azure

1. Im Repository auf GitHub unter „Settings › Secrets and variables › Actions › Variables“ setzen (keine davon ist ein Geheimnis):

   | Variable | Wert | Wofür |
   |---|---|---|
   | `POSTFACH_ENABLED` | `true` | Legt den Key Vault an und setzt die Einstellungen. Ohne sie ändert sich in Azure nichts |
   | `POSTFACH_MICROSOFT_CLIENT_ID` | Anwendungs-ID aus 9.1 | Microsoft-Postfächer |
   | `POSTFACH_GOOGLE_CLIENT_ID` | Client-ID aus 9.2 | Gmail-Postfächer; leer lassen, wenn keines verbunden wird |
   | `POSTFACH_SECRETS_ADMIN_OBJECT_ID` | Objekt-ID des eigenen Kontos (`az ad signed-in-user show --query id -o tsv`) | Damit man die zwei Clientschlüssel selbst in den Tresor legen darf |
   | `ASSISTENT_GUENSTIGES_DEPLOYMENT` | `gpt-6-luna` | Bereitstellung des günstigen Modells; leer: die Standard-Bereitstellung beurteilt |
   | `POSTFACH_MICROSOFT_AUTHORITY` | leer (= `consumers`) | Nur für ein Postfach in einer Organisation: `common`, `organizations` oder die Mandanten-ID |
   | `POSTFACH_MICROSOFT_RESPONSE_MODE`, `POSTFACH_GOOGLE_RESPONSE_MODE` | leer (= `fragment`) | Ausweg `query`, siehe Abschnitt 10 |
   | `ASSISTENT_GUENSTIGES_MODELL_VERSION`, `ASSISTENT_GUENSTIGES_KAPAZITAET` | leer (= `2026-09-22`, 50) | Version und Kontingent (in 1.000 Token je Minute) der Bereitstellung |
   | `ASSISTENT_GUENSTIGE_PREISE_EINGABE`, `…_GECACHT`, `…_AUSGABE`, `…_STAND` | leer | Andere Preise für die Schätzung in Euro |

2. Den Workflow „Deploy infrastructure“ von `main` laufen lassen – Variablen setzen allein rollt nichts aus. Er legt den Key Vault an, gibt der Anwendung Zugriff und setzt die Einstellungen. Bis die neue Berechtigung überall gilt, können einige Minuten vergehen.
3. Die zwei Clientschlüssel in den Tresor legen – im Portal (Key Vault › „Geheimnisse“ › „Generieren/Importieren“) unter genau diesen Namen: `postfach-microsoft-client-secret` und `postfach-google-client-secret`. So steht der Wert in keiner Befehlszeile.
4. In der Anwendung: Verwaltung › Postfach › „Postfach verbinden“. Der Inhaber des Postfachs meldet sich an und stimmt zu. Danach je Mandant den Ordner wählen, oder einen gemeinsamen Ordner einrichten, oder beides.

**Ordner je Mandant:** Im Postfach selbst legt der Inhaber die Ordner an (zum Beispiel einen je Firma) und sorgt mit Regeln oder von Hand dafür, dass die E-Mails mit Belegen dort landen. Bei Gmail sind die Ordner „Labels“.

**Gemeinsamer Ordner:** Im Postfach ist nichts vorzubereiten. Vorher zu entscheiden ist, ob der Inhaber mit Abschnitt 5 einverstanden ist, und wer „Zuordnen“ erledigt: mindestens ein Zugang muss allen Firmen des Ordners zugeordnet sein. „Abholen ab“ auf heute lassen, sonst wird der Bestand des Posteingangs beurteilt.

### 9.4 Später

- **Clientschlüssel läuft ab:** neuen erzeugen, im Tresor unter demselben Namen als neue Version ablegen. Verbinden muss niemand neu.
- **„Muss neu verbunden werden“:** Der Inhaber hat das Passwort geändert, die Zustimmung entzogen, oder der Zugang ist abgelaufen. Verwaltung › Postfach › „Neu verbinden“. Ordner und Abgeholtes bleiben.
- **Zustimmung entziehen ohne die Anwendung:** in den Kontoeinstellungen des Anbieters unter den verbundenen Apps.

## 10. Beim ersten echten Verbinden beobachten

Alles ist nach der Dokumentation der Anbieter gebaut (gelesen am 21.12.2026) und gegen nachgespielte Antworten getestet.

**Stand 27.12.2026:** Ein persönliches Microsoft-Konto ist verbunden, sein Posteingang ist gemeinsamer Ordner für zwei Mandanten. Rückkehr nach der Anmeldung (`fragment`), Ordnerliste, Abruf, `gpt-6-luna` und die Ablage im Key Vault gehen wie erwartet. Vom ersten Abruf (100 E-Mails, davon 6 mit wartendem Anhang) war keiner der sechs ein Beleg; daraus ist „Ohne Bezug“ in Abschnitt 4 entstanden, und die Anweisung an das Modell nennt mehr Beispiele für „kein Beleg“. Ob das reicht, zeigen die nächsten Wochen: Die geänderte Anweisung ist gegen das echte Modell nicht erprobt. Eine Rechnung kam sicher bei der richtigen Firma an und wurde gelesen. Gmail ist noch nicht verbunden.

Weiter anzusehen, bei Gmail beim ersten Mal:

| Was | Erwartet | Wenn nicht |
|---|---|---|
| Rückkehr nach der Anmeldung | Adresse endet auf `/verwaltung/postfach/verbunden`, der Code steht hinter `#` und verschwindet sofort | `Postfach:Microsoft:ResponseMode` bzw. `Google:ResponseMode` auf `query` stellen (GitHub-Variable `POSTFACH_…_RESPONSE_MODE`). Dann steht der Code einmal in der Adresse einer Anfrage; er gilt einmal und nützt ohne Clientschlüssel und PKCE-Wert nichts |
| Microsoft, persönliches Konto: Kennungen bleiben gleich, wenn eine E-Mail verschoben wird | Eine abgeholte E-Mail wird nach dem Verschieben in einen anderen Ordner desselben Mandanten nicht noch einmal abgeholt | Sie käme als „schon vorhanden“ zurück – es entsteht kein doppelter Beleg, nur eine Zeile mehr |
| Lebensdauer des Zugangs | Bleibt bestehen, solange er genutzt wird (alle 15 Minuten) | Stand „muss neu verbunden werden“ und Hinweisband; neu verbinden. Für persönliche Microsoft-Konten nennt die Dokumentation keine Dauer |
| Google-Warnseite | Erscheint einmal beim Zustimmen | – |
| Ordnerliste | Alle Ordner mit Pfad, bei Gmail die eigenen Labels und „Posteingang“ | Fehlercode in der Verwaltung notieren |
| Erster Abruf | Belege unter „Noch nicht gebucht“ mit Absender und Betreff; im Protokoll (Application Insights) nur Kennungen | – |
| Günstiges Modell | Bereitstellung `gpt-6-luna` entsteht (Data Zone Standard, Sweden Central) | Fehlt das Kontingent, Variable leer lassen: Dann entscheidet die Standard-Bereitstellung, rund ein halber Cent statt 0,02 Cent je Anhang |
| Gemeinsamer Ordner, erste Tage | Rechnungen mit Firmenname oder UID liegen bei der richtigen Firma; Fotos und Unklares stehen unter „Zuordnen“; von privater Post ist nichts zu sehen | Liegt etwas bei der falschen Firma: verschieben und den Fall festhalten (welches Merkmal stand im Text?). Fehlt ein Beleg ganz: Er wurde als „kein Beleg“ übergangen – von Hand hochladen und festhalten; häuft sich das, ist `gpt-6-luna` zu schwach, dann die Variable leeren (Standard-Bereitstellung) |
| Microsoft: E-Mails nur mit eingebettetem Bild | Werden als „ohne Anhang“ angesehen | – |
| Microsoft, persönliches Konto: Adresse des Kontos | Steht in der Verwaltung (bei einem persönlichen Konto oft der Anmeldename statt einer Postadresse) | Liefert Microsoft keines von beiden, scheitert das Verbinden mit dem Fehlercode `malformed` – dann ist die Anbindung nachzubessern |
| Gmail, Status der App | „In Produktion“ | Bei „Testing“ verfällt der Zugang nach sieben Tagen: Stand „muss neu verbunden werden“ |

## 11. Kosten

- Key Vault: je 10.000 Zugriffe rund 0,03 US-Dollar; bei einem Abruf alle 15 Minuten wenige Cent im Monat.
- Microsoft Graph und Gmail-API: keine Gebühr in diesem Umfang.
- Beurteilung: `gpt-6-luna`, Listenpreis am 21.12.2026 0,11 € je Million Eingabe- und 0,55 € je Million Ausgabe-Token – rund 0,02 Cent je Anhang. Im gemeinsamen Ordner wird jede E-Mail mit PDF oder Bild beurteilt, auch private; bei 300 solchen Anhängen im Monat sind das rund 6 Cent. Das Monatslimit der Stufe „Günstig“ (500.000 Token je Mandant) reicht für einige hundert Anhänge; darüber wartet der gemeinsame Ordner bis zum nächsten Monat, oder das Limit wird angehoben.
- Belegerkennung: wie bisher je Seite (`docs/BELEGERKENNUNG.md`); neu ist nur, dass sie für abgeholte Belege von selbst läuft, bis zur Monatsgrenze.

## 12. Nicht in diesem Schritt

- Zuordner mit Sprachmodell (Abschnitt 8).
- Geschäftspartner aus der Absenderadresse – bei weitergeleiteten E-Mails steht dort die weiterleitende Person.
- Der Text einer E-Mail als Beleg; als Anhang weitergeleitete E-Mails.
- Löschen, Verschieben oder Markieren im Postfach.
- Ein Beleg, der endgültig gelöscht wurde, kommt nicht von selbst wieder: Die E-Mail gilt als abgeholt. Wer ihn doch braucht, lädt die Datei hoch.
- Eine Liste dessen, was aus einem gemeinsamen Ordner als „kein Beleg“ übergangen wurde: Sie müsste Absender und Betreff privater Post speichern und zeigen. Ein übergangener Beleg wird von Hand hochgeladen.
- „Zuordnen“ als nächster Schritt oder in der Zahl am Eingang: Die Startseite nennt die Zahl nur ruhig unter „Außerdem zu erledigen“.
- Bilder und Scans selbst an das günstige Modell schicken (es bekäme dann auch private Fotos zu sehen).

## 13. Quellen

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
