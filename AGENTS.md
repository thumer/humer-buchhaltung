# Arbeitsregeln für dieses Repository

Gilt für Menschen und KI-Werkzeuge (Claude Code, Codex). `CLAUDE.md` verweist hierher.

## Worum es geht

Humer Buchhaltung ist eine österreichische Finanz- und Steuersoftware für drei konkrete Mandanten einer Familie: eine PV-Firma (GesbR), ein Einzelunternehmen (Vermittlung) und eine Arbeitnehmerveranlagung. Plan und Arbeitspakete: `docs/UMSETZUNGSPLAN.md`. Die ausführlichen Anforderungen liegen privat außerhalb des Repositorys.

## Unverhandelbar

1. **Keine echten Daten im Repository.** Keine echten Namen von Personen, Steuernummern, UID, IBAN, Adressen, Beträge aus echten Belegen, Belege oder Bescheide – auch nicht in Tests, Seeds, Kommentaren, Commit-Texten oder Screenshots. Fiktive Werte verwenden.
2. **Keine Buchung ohne menschliche Bestätigung.** KI und Importe erzeugen Vorschläge.
3. **Steuerbeträge rechnet der Fachkern**, nachvollziehbar und getestet. Ein Sprachmodell rechnet keine Erklärung.
4. **Gemeldetes bleibt stehen.** Nach einer Meldung wird nichts stillschweigend geändert; Korrekturen sind eigene Vorgänge.
5. **Mandantentrennung** gilt in jeder Abfrage und hat eigene Tests.

## Sprache

- Oberfläche, Fehlermeldungen, Dokumentation und Kommentare: Deutsch (Österreich) mit echten Umlauten.
- Fachbegriffe im Code auf Deutsch (`Mandant`, `Buchung`, `Beleg`, `Meldezeitraum`), technische Begriffe wie üblich englisch (`Controller`, `Options`, `Async`).
- **Bezeichner ohne Umlaute und ß:** `ae`, `oe`, `ue`, `ss` (`Oberflaeche`, `Aufloesen`). In Texten und Kommentaren dagegen immer echte Umlaute.

## Schichten

- `Domain` kennt nichts außer sich selbst. Keine Pakete, keine Datenbank, keine Uhrzeit aus dem System (Zeit wird hereingereicht).
- `Application` kennt `Domain` und definiert Schnittstellen für alles Äußere.
- `Infrastructure` setzt diese Schnittstellen um (EF Core, Dateien, E-Mail, später KI).
- `Api` verdrahtet und stellt HTTP bereit. Keine Fachlogik in Endpunkten.
- `Web` spricht ausschließlich mit `/api`.

## Geld und Rundung

- Beträge sind `decimal` mit zwei Nachkommastellen (`decimal(18,2)` in der Datenbank). Kein `double` für Geld.
- Gerundet wird je Position kaufmännisch auf Cent über `Rundung.AufCent`; Summen entstehen aus gerundeten Positionen.
- Die Umsatzsteuer laut Beleg ist maßgeblich. Die rechnerische Umsatzsteuer dient als Vorschlag und Prüfung.
- Aus Excel gelesene Beträge immer auf Cent runden.
- Regeln, Sätze und Kennzahlen hängen am Veranlagungsjahr.

## Befehle

```powershell
dotnet build HumerBuchhaltung.slnx
dotnet test HumerBuchhaltung.slnx
dotnet run --project src/HumerBuchhaltung.Api --launch-profile demo
```

```powershell
cd src/HumerBuchhaltung.Web
npm ci
npm run lint
npm run typecheck
npm run build
npm run dev
```

Warnungen sind Fehler (`TreatWarningsAsErrors`). Paketversionen stehen zentral in `Directory.Packages.props`.

## Umgebung am Entwicklungsrechner

- Windows auf ARM64. LocalDB wird über `LocalDbVerbindung.Aufloesen` angesprochen.
- Tests gegen die Datenbank nutzen LocalDB oder die Verbindung aus der Umgebungsvariable `HB_TEST_SQL` (GitHub Actions).
- Browser- und Oberflächentests laufen im Demo-Modus.

## Tests

- MSTest. Datei `*Tests.cs`, Methode `Gegenstand_Erwartung`, Aufbau Vorbereiten – Ausführen – Prüfen.
- Rechenregeln werden gegen fiktive, aber realistisch aufgebaute Fälle getestet.
- Jede Berechtigungsregel hat einen Test, der den verbotenen Zugriff versucht.

## Erledigt heißt

Tests grün, Lint und Typprüfung sauber, im Demo-Modus vorführbar, im Handy-Format geprüft, keine echten Daten im Repository, Umsetzungsplan aktualisiert.

## Commits

Kurze Betreffzeile im Imperativ, bei Bedarf mit Bereich: `Api: Zustandsabfrage ergänzen`. Ein Commit je zusammenhängender Änderung.
