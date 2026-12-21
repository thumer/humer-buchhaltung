# Sicherung auf die NAS

Jede Nacht holt die NAS zu Hause eine vollständige, verschlüsselte Kopie der Anwendung ab: die ganze Datenbank und alle abgelegten Dateien (Belege). Diese Seite beschreibt, wie das funktioniert, wie man es einrichtet und wie man im Ernstfall alles wieder zurückbekommt.

**Die wichtigste Regel:** Die Datei mit dem privaten Schlüssel liegt an zwei sicheren Orten außerhalb von NAS und Anwendung. Ohne sie ist jede Sicherung wertlos, und es gibt keinen Weg, sie zu ersetzen.

## So funktioniert es

```
Anwendung in Azure                NAS zu Hause                      Du
──────────────────                ────────────                      ──
Datenbank ─┐                      holt jede Nacht ab                hast die Datei mit dem
Belege ────┼─ verschlüsselt ───►  und legt datiert ab               privaten Schlüssel
           │  für den öffentl.    (kann nichts davon lesen)         (nur damit lässt sich
öffentlicher  Schlüssel                                              etwas zurückspielen)
Schlüssel ─┘
```

- **Die Anwendung verschlüsselt, bevor etwas sie verlässt.** Sie kennt nur den öffentlichen Teil des Schlüssels. Damit kann man verschlüsseln, aber nicht entschlüsseln.
- **Die NAS holt ab** (nicht umgekehrt: die Anwendung muss die NAS nicht erreichen, es braucht keine Portfreigabe am Router). Sie meldet sich mit einem eigenen Zugangsschlüssel an, der nichts anderes öffnet als die Sicherung.
- **Die NAS kann nichts lesen.** Wird sie gestohlen oder der Zugangsschlüssel bekannt, sind nur verschlüsselte Dateien betroffen.
- **Die Datenbank wird als Ganzes zu einem Zeitpunkt gesichert**, auch wenn währenddessen jemand arbeitet.
- **Belege werden nur einmal übertragen.** Eine abgelegte Datei ändert sich nie; jede Nacht kommen nur die neuen dazu.
- **Jeder Beleg kommt mit seiner Datei zurück.** In der Datenbank steht zu jedem Beleg der Name seiner Datei (eine Kennung wie `beleg-0193….pdf`, nie der ursprüngliche Dateiname) und ihre Prüfsumme; nach der Wiederherstellung passen beide zusammen (Test T10). Verworfene Belege bleiben mit ihrer Datei erhalten und werden mitgesichert. Ganz selten liegt eine Datei ohne Beleg im Speicher, etwa wenn dieselbe Datei im selben Augenblick zweimal hochgeladen wurde; sie wird mitgesichert, in der Anwendung aber nirgends angeboten.
- **Eine Sicherung gilt erst, wenn sie vollständig da ist.** Bricht die Verbindung ab, bleibt die vorige Sicherung unberührt, und eine halbe taucht nie als Sicherung auf.
- **Die Anwendung merkt, wenn nichts ankommt.** Nach 36 Stunden ohne gemeldete Sicherung sehen Administratoren auf jeder Seite einen Hinweis.

### Was auf der NAS liegt

```
sets/2026-11-29T01-30-00Z/     eine Sicherung: database.hbk, manifest.json, SHA256SUMS
sets/2026-11-28T01-30-00Z/
store/                         die verschlüsselten Belege, von allen Sicherungen gemeinsam genutzt
incoming/                      nur während eine Sicherung gerade abgeholt wird
```

Die Namen der Sicherungen sind Zeitpunkte in Weltzeit (UTC). `manifest.json` nennt die Version der Anwendung, die Kennung des Schlüssels und die Prüfsumme (SHA-256) jeder Datei.

### Was aufgehoben wird

- die jeweils letzte Sicherung der letzten 30 Tage,
- die letzte Sicherung jedes der letzten 12 Monate,
- die letzte Sicherung jedes Jahres, ohne Ablauf.

Gezählt werden nur Tage, Monate und Jahre, an denen es eine Sicherung gibt. War die NAS drei Wochen aus, bleiben trotzdem 30 Tagesstände erhalten. Belege, auf die keine verbliebene Sicherung mehr verweist, werden entfernt.

## Einrichten

Einmalig, in dieser Reihenfolge. Die ersten zwei Schritte passieren in der Anwendung unter **Verwaltung → Sicherung**.

### 1. Schlüssel einrichten

„Schlüssel einrichten“ → „Schlüssel erzeugen“. Der Schlüssel entsteht im Browser. Die Datei mit dem privaten Teil (`humer-buchhaltung-sicherung-….privat.pem`) wird sofort gespeichert; an die Anwendung geht nur der öffentliche Teil.

Die Datei gehört an **zwei** Orte, zum Beispiel:

- als Anhang in den Passwortmanager,
- auf einen USB-Stick, der nicht neben der NAS liegt.

Nicht auf die NAS, nicht in ein Postfach, nicht in dieses Repository (Dateien mit `.privat.` im Namen werden hier ohnehin abgewiesen).

Die angezeigte **Kennung** (16 Zeichen) notieren: Sie steht auch in jeder Sicherung und sagt später, welche Schlüsseldatei zu welcher Sicherung gehört.

### 2. Zugang für die NAS anlegen

„Zugang anlegen“, eine Bezeichnung vergeben. Der Zugangsschlüssel (beginnt mit `hbk_`) wird **nur dieses eine Mal** angezeigt und wird im nächsten Schritt auf der NAS hinterlegt. Ging er verloren: Zugang sperren, neuen anlegen.

### 3. Abholprogramm auf der NAS starten

Das Programm ist ein Container (`ghcr.io/thumer/humer-buchhaltung-backup`), gebaut für Intel/AMD und ARM. Eingerichtet ist es auf der Synology DS916+ (DSM 7.2, Container Manager) über SSH; die Befehle gelten für jede Synology mit Container Manager.

**Projektordner** `/volume1/docker/hb-backup/` mit drei Dateien (die ersten beiden liegen im Repository unter `tools/HumerBuchhaltung.BackupTool/nas/`):

- `docker-compose.yml` – die Beschreibung des Containers (unten),
- `token` – der Zugangsschlüssel aus Schritt 2, nur für den Besitzer lesbar,
- `set-token.sh` – fragt den Zugangsschlüssel ab, ohne ihn anzuzeigen, und schreibt ihn in `token`.

```yaml
services:
  hb-backup:
    image: ghcr.io/thumer/humer-buchhaltung-backup:latest
    container_name: hb-backup
    restart: unless-stopped
    user: "1024:100"                 # Benutzer der NAS statt root (id <Benutzer> zeigt die Nummern)
    environment:
      HB_URL: https://humer-buchhaltung.azurewebsites.net
      HB_TOKEN_FILE: /run/hb/token   # der Zugangsschlüssel steht in der Datei "token"
      HB_TIME: "02:30"               # Uhrzeit der täglichen Sicherung
      TZ: Europe/Vienna
      HOME: /tmp
    volumes:
      - /volume2/Storage/Sicherungen/Humer-Buchhaltung:/backup
      - ./token:/run/hb/token:ro
```

Der Ordner links vom ersten Doppelpunkt ist der Ordner der NAS, in dem danach die Sicherungen liegen (Freigabe „Storage“, Ordner `Sicherungen\Humer-Buchhaltung`).

**Einmalig auf der NAS** (als Benutzer, der zur Gruppe `docker` gehört; `docker` liegt unter `/usr/local/bin`):

```sh
# Anmeldung bei der Registry von GitHub. Das Repository ist privat, deshalb braucht die NAS
# ein Zugriffstoken mit dem Recht read:packages (GitHub → Settings → Developer settings →
# Personal access tokens → Tokens (classic)). Es wird als Passwort eingegeben.
docker login ghcr.io -u <GitHub-Benutzername>

# Zugangsschlüssel der Sicherung hinterlegen
/volume1/docker/hb-backup/set-token.sh

# Abbild holen und starten
cd /volume1/docker/hb-backup && docker-compose pull && docker-compose up -d
```

Die Datei `token` muss es geben, bevor der Container startet; sonst legt Docker an ihrer Stelle einen Ordner an.

Nach dem Start holt der Container sofort die erste Sicherung und danach jede Nacht zur eingestellten Zeit. Schlägt ein Abholen fehl, versucht er es alle 30 Minuten wieder.

**Später:**

| Wozu | Befehl im Projektordner |
|---|---|
| Protokoll ansehen | `docker logs hb-backup` |
| Neue Version des Programms holen | `docker-compose pull && docker-compose up -d` |
| Sicherungen auflisten und prüfen | `docker exec hb-backup dotnet hb-backup.dll list` und `… verify` |
| Neuen Zugangsschlüssel hinterlegen | `./set-token.sh`, danach `docker-compose restart` |

### 4. Prüfen, dass es läuft

- In der Anwendung steht unter **Verwaltung → Sicherung** „In Ordnung“ mit Datum und Uhrzeit.
- Im Protokoll des Containers steht eine Zeile wie `Stored: database … bytes, … files`.
- Auf der NAS gibt es unter `sets/` einen Ordner mit dem heutigen Datum.

### 5. Wiederherstellung proben

Erst nach einer gelungenen Probe gilt die Sicherung als erprobt (siehe unten). Vorher kommen keine echten Daten in die Anwendung.

## Einstellungen des Programms

| Einstellung | Bedeutung |
|---|---|
| `HB_URL` | Adresse der Anwendung, immer `https://` |
| `HB_TOKEN` | der Zugangsschlüssel; statt dessen `HB_TOKEN_FILE` mit dem Pfad einer Datei, die ihn enthält |
| `HB_DIR` | Ordner der Sicherungen, im Container `/backup` |
| `HB_TIME` | Uhrzeit der täglichen Sicherung in Ortszeit (`TZ`), Vorgabe `02:30` |

Befehle (im Container `docker exec <name> dotnet hb-backup.dll <Befehl>`, am PC `dotnet run --project tools/HumerBuchhaltung.BackupTool -- <Befehl>`):

| Befehl | Wirkung |
|---|---|
| `pull` | läuft dauerhaft und holt täglich ab; `pull --once` holt einmal und endet |
| `list` | zeigt die vorhandenen Sicherungen |
| `verify` | prüft alle Sicherungen: vollständig, unverändert, jede Datei bis zum Ende vorhanden. Braucht keinen Schlüssel |
| `restore` | spielt eine Sicherung zurück (siehe unten). Braucht den privaten Schlüssel |
| `keygen` | erzeugt ein Schlüsselpaar am PC, als Alternative zum Erzeugen im Browser |

## Wiederherstellen

Gebraucht werden: der Ordner mit den Sicherungen (von der NAS kopiert oder als Netzlaufwerk), die Datei mit dem privaten Schlüssel, ein PC mit diesem Repository und dem .NET SDK.

**1. Sicherung wählen und prüfen**

```powershell
dotnet run --project tools/HumerBuchhaltung.BackupTool -- list --dir D:\Sicherung
dotnet run --project tools/HumerBuchhaltung.BackupTool -- verify --dir D:\Sicherung
```

`list` zeigt zu jeder Sicherung die Version der Anwendung und die Kennung des Schlüssels.

**2. Den passenden Stand des Repositorys auschecken**

In `manifest.json` der Sicherung steht `appVersion`, zum Beispiel `0.1.0+a1806f1…`. Der Teil nach dem `+` ist der Commit:

```powershell
git checkout a1806f1
dotnet build HumerBuchhaltung.slnx
```

Eine Sicherung passt nur in eine Datenbank mit genau dem Aufbau, den sie beim Sichern hatte. Das Werkzeug prüft das und sagt sonst, welcher Stand nötig ist.

**3. Leere Datenbank anlegen**

```powershell
dotnet run --project src/HumerBuchhaltung.DbMigrator -- --connection "<Verbindung zur neuen, leeren Datenbank>"
```

**4. Zurückspielen**

```powershell
dotnet run --project tools/HumerBuchhaltung.BackupTool -- restore --dir D:\Sicherung --key E:\humer-buchhaltung-sicherung-….privat.pem --database "<dieselbe Verbindung>" --files D:\Wiederhergestellt\belege
```

Ohne `--set` wird die neueste Sicherung genommen. Die Datenbank wird in einem Zug gefüllt: Geht etwas schief, ist sie danach so leer wie vorher. In eine Datenbank, in der schon etwas steht, wird nie zurückgespielt.

**5. Belege an ihren Platz bringen**

- In Azure: den Ordner in den Container `belege` des Speicherkontos hochladen
  (`az storage blob upload-batch --auth-mode login --account-name <Konto> --destination belege --source D:\Wiederhergestellt\belege`).
- Lokal: die Anwendung mit `Storage__LocalPath=D:\Wiederhergestellt\belege` starten.

**6. Auf den aktuellen Stand bringen und prüfen**

`git checkout main`, den DbMigrator noch einmal laufen lassen (er ergänzt, was seit der Sicherung dazugekommen ist), Anwendung starten, anmelden, Stichproben ansehen: ein Mandant, ein Beleg, das Änderungsprotokoll.

Die Zugänge der Personen (Passwort, zweiter Faktor, Passkeys) sind Teil der Sicherung und funktionieren danach wie zuvor. Passkeys sind an die Adresse der Anwendung gebunden und gelten nur unter derselben Adresse.

## Wiederherstellungsprobe

Die Probe läuft bei jedem Build automatisch (Abnahmebeispiel T10, `BackupRestoreTests`): Eine Anwendung mit Daten und Dateien wird vom Abholprogramm gesichert, die Sicherung in eine leere Datenbank und einen leeren Ordner zurückgespielt und danach jede Zeile jeder Tabelle und jede Datei verglichen. Dazu die Störfälle: abgebrochene Übertragung, veränderte Datei auf der NAS, falscher Schlüssel, falscher Stand der Datenbank.

Zusätzlich von Hand, mindestens einmal im Jahr und nach jeder größeren Änderung an der Sicherung: die Schritte aus „Wiederherstellen“ mit einer echten Sicherung von der NAS in eine Wegwerf-Datenbank am PC.

| Datum | Was | Ergebnis |
|---|---|---|
| 29.11.2026 | Am Entwicklungsrechner gegen den Demo-Modus: Schlüssel im Browser erzeugt, mit dem Werkzeug abgeholt, geprüft, in eine leere LocalDB-Datenbank zurückgespielt | 120 Zeilen in 22 Tabellen und 2 Dateien zurück, Dateien bitgleich; zweites Zurückspielen in die gefüllte Datenbank wurde abgelehnt |
| 29.11.2026 | Mit der NAS (DS916+) und der Anwendung in Azure: erste Sicherung vom Container abgeholt, auf der NAS und am PC geprüft, mit der Schlüsseldatei in eine leere LocalDB-Datenbank zurückgespielt | 12 Zeilen in 22 Tabellen zurück (Zugang, Schlüssel und Zugang der Sicherung, Protokoll). Belege gab es noch keine; mit Belegen ist die Probe zu wiederholen, sobald es welche gibt (S1-3) |

## Besondere Fälle

- **Schlüssel ersetzen:** Verwaltung → Sicherung → „Schlüssel ersetzen“. Neue Sicherungen brauchen die neue Datei, alle älteren weiterhin die alte. Beide aufheben, bis keine alte Sicherung mehr gebraucht wird (Jahresstände laufen nie ab).
- **Private Schlüsseldatei verloren:** Sofort einen neuen Schlüssel einrichten und eine Sicherung abholen lassen. Die bisherigen Sicherungen sind unlesbar.
- **Private Schlüsseldatei in falsche Hände geraten:** Neuen Schlüssel einrichten. Die bisherigen Sicherungen auf der NAS sind für diese Person lesbar, sobald sie auch an die NAS kommt; im Zweifel dort löschen, nachdem eine neue Sicherung da ist.
- **Zugangsschlüssel bekannt geworden oder NAS ersetzt:** Zugang sperren, neuen anlegen. Wer den Zugangsschlüssel hatte, konnte nur Verschlüsseltes abholen.
- **Hinweis „überfällig“ in der Anwendung:** Läuft die NAS? Läuft der Container (Protokoll ansehen)? Hat die NAS Internet? Ist der Zugang gesperrt worden?
- **Datei zwischen Plan und Abholen gelöscht:** Das Abholprogramm setzt dann einmal mit frischem Plan neu an (der Beleg ist aus der Datenbank schon fort, bevor seine Datei geht); was es schon abgeholt hat, holt es dabei nicht noch einmal. Verschwindet auch beim zweiten Anlauf eine Datei, scheitert der Lauf wie jeder andere und die Anwendung warnt.

## Was die Sicherung nicht enthält

- Die Anwendung selbst und die Azure-Infrastruktur: Beides steht vollständig in diesem Repository und wird per Workflow ausgerollt.
- Einstellungen in GitHub (Variablen des Repositorys) und die Anmeldung der Workflows bei Azure.
- Den Key Vault des Postfachimports (`docs/POSTFACH.md`): die zwei Clientschlüssel und den Zugang zu jedem verbundenen Postfach. Nach dem Zurückspielen in eine neue Umgebung werden die Clientschlüssel neu hinterlegt und die Postfächer neu verbunden; Ordner, Abgeholtes und Angesehenes stehen in der Datenbank, es wird nichts doppelt abgeholt. Die Sicherung enthält dagegen Absender, Betreff und Dateiname jeder abgeholten E-Mail und – solange sie auf eine Zuordnung warten – der Anhänge aus einem gemeinsamen Ordner.
- Endgültig gelöschte Belege ab ihrer Löschung: Ein Beleg, der keine Buchung belegt (wartend, verworfen oder nur an einem unbestätigten Vorschlag der Belegerkennung), lässt sich samt Datei endgültig löschen. Sicherungen von davor enthalten ihn weiterhin, bis sie nach der Staffelung wegfallen; das Änderungsprotokoll behält den gelöschten Beleg mit seinen Angaben. Im Blob-Speicher ist die Datei danach nicht sofort fort: Weil der Speicher Versionen führt, wird sie beim Löschen zu einer früheren Version, und dafür gilt die Frist des Papierkorbs nicht (Microsoft Learn, „Blob versioning“, Abschnitt „Deleting a blob or version“, Stand der Seite 02.10.2026, abgerufen 01.12.2026). Eine Regel des Speichers (`infra/modules/storage.bicep`) löscht frühere Versionen im Container `belege`, sobald sie 30 Tage alt sind – gezählt ab dem Hochladen, nicht ab dem Löschen, und Azure wendet solche Regeln etwa einmal am Tag an; danach liegt die Datei noch 30 Tage im Papierkorb des Speichers (Microsoft Learn, „Lifecycle management policy structure“ und „Soft delete for blobs“). Endgültig fort ist sie also rund 30 Tage nach dem Löschen, wenn der Beleg schon länger als 30 Tage lag, und ein frisch geschickter Testscan rund 60 Tage nach dem Hochladen. Aktuelle Dateien berührt die Regel nie; Belege werden nie überschrieben, frühere Versionen gibt es also nur von gelöschten.
- Endgültig gelöschte Unterlagen des Steuerwissens ab ihrer Löschung (`docs/ASSISTENT.md`, Abschnitt 13.1): Eine Unterlage geht samt allen Fassungen, Abschnitten und Dateien. Ihre Dateien liegen im selben Container `belege`; für sie gilt dasselbe wie für gelöschte Belege – Sicherungen von davor enthalten sie, das Änderungsprotokoll behält jede Fassung mit ihren Angaben (ohne Text), und im Blob-Speicher ist die Datei nach derselben Regel erst nach rund 30 bis 60 Tagen fort.

Unabhängig davon hebt Azure SQL von sich aus Stände der letzten Tage auf. Das ist eine zweite Linie, kein Ersatz: Sie liegt beim selben Anbieter und im selben Konto.

## Für Entwickler

- Format der verschlüsselten Dateien und der Datenbank-Abzug: `src/HumerBuchhaltung.Backup` (`BackupEncryption`, `DatabaseDump`).
- Endpunkte: `/api/backup/…` für das Gerät (Richtlinie `AuthPolicies.Backup`), `/api/admin/backup/…` für die Verwaltung.
- Der Abzug liest alle Tabellen der Datenbank; eine neue Tabelle ist ohne weiteres Zutun Teil der Sicherung. Ein Spaltentyp, den `DatabaseDump` noch nicht kennt, lässt die Sicherung mit einer klaren Meldung scheitern – und damit T10.
- Abgelegte Dateien laufen über `IDocumentStore`. Eine Datei wird einmal geschrieben und nie verändert; darauf verlässt sich die Sicherung.
