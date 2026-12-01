# Humer Buchhaltung

Webanwendung der Familie Humer für Einnahmen, Ausgaben, Belege, Anlagen und alles, was daraus für das Finanzamt entsteht (UVA, Jahreserklärungen als Ausfüllhilfe, Arbeitnehmerveranlagung).

Der Stand der Umsetzung und die Arbeitspakete stehen in [docs/UMSETZUNGSPLAN.md](docs/UMSETZUNGSPLAN.md).

## Aufbau

| Ordner | Inhalt |
|---|---|
| `src/HumerBuchhaltung.Domain` | Fachkern: Regeln und Berechnungen, ohne Abhängigkeiten |
| `src/HumerBuchhaltung.Application` | Anwendungsfälle, Berechtigungen, Schnittstellen nach außen |
| `src/HumerBuchhaltung.Infrastructure` | Datenbank (EF Core) samt Migrationen, Dateiablage, E-Mail, Export (Excel, PDF) |
| `src/HumerBuchhaltung.Backup` | Format der Sicherung: Verschlüsselung und Datenbank-Abzug |
| `src/HumerBuchhaltung.DbMigrator` | Bringt eine Datenbank auf den aktuellen Stand und berechtigt die Anwendung |
| `src/HumerBuchhaltung.Api` | ASP.NET-Core-Host: API unter `/api`, liefert die Oberfläche aus |
| `src/HumerBuchhaltung.Web` | Oberfläche: React, TypeScript, Vite |
| `tools/HumerBuchhaltung.BackupTool` | Abholprogramm für die NAS: holt Sicherungen, prüft sie und stellt wieder her ([docs/SICHERUNG.md](docs/SICHERUNG.md)) |
| `tools/HumerBuchhaltung.Uebernahme` | Liest die bisherigen Quartalsmappen (`.xlsx`) einmalig lokal in eine Übergabedatei für die Seite „Übernahme“ ([docs/UEBERNAHME.md](docs/UEBERNAHME.md)) |
| `tests/` | Tests je Schicht |
| `infra/` | Azure-Infrastruktur als Bicep |
| `docs/` | Umsetzungsplan, Betrieb, Sicherung, Stammdaten-Import |
| `.github/workflows/` | PR-Build, Infrastruktur ausrollen, Anwendung ausrollen, Abbild des Abholprogramms bauen |

## Voraussetzungen

- .NET SDK 11 (siehe `global.json`)
- Node.js 26 mit npm
- SQL Server LocalDB (Windows) für Tests und lokale Entwicklung

Pakete kommen ausschließlich von nuget.org (`nuget.config`), unabhängig von Quellen am Rechner.

## Arbeiten

```powershell
# Backend bauen und testen
dotnet build HumerBuchhaltung.slnx
dotnet test HumerBuchhaltung.slnx

# Oberfläche prüfen und bauen
cd src/HumerBuchhaltung.Web
npm ci
npm run lint
npm run typecheck
npm run build
```

Entwicklungsbetrieb in zwei Fenstern:

```powershell
# Fenster 1: API auf http://localhost:5280
#   Profil demo:  erfundene Daten, automatisch als fiktive Person angemeldet
#   Profil local: echte Anmeldung
#   Beide brauchen ihre LocalDB-Datenbank; vorher den DbMigrator laufen lassen, siehe unten.
dotnet run --project src/HumerBuchhaltung.Api --launch-profile demo

# Fenster 2: Oberfläche auf http://localhost:5173 (leitet /api an die API weiter)
cd src/HumerBuchhaltung.Web
npm run dev
```

Veröffentlichen baut die Oberfläche mit und legt sie in `wwwroot` ab:

```powershell
dotnet publish src/HumerBuchhaltung.Api -c Release -o publish/api
```

## Datenbank

Die Anwendung startet nur mit einer Datenbank auf aktuellem Stand. Das Schema legt der DbMigrator an, nie die Anwendung selbst:

```powershell
# Datenbank des Profils local (echte Anmeldung)
dotnet run --project src/HumerBuchhaltung.DbMigrator -- --connection "Server=(localdb)\MSSQLLocalDB;Database=HumerBuchhaltung_Dev;Integrated Security=true;TrustServerCertificate=true"

# Datenbank des Profils demo (erfundene Daten)
dotnet run --project src/HumerBuchhaltung.DbMigrator -- --connection "Server=(localdb)\MSSQLLocalDB;Database=HumerBuchhaltung_Demo;Integrated Security=true;TrustServerCertificate=true"
```

Nach jeder neuen Migration sind beide Befehle zu wiederholen. Mit dem Zusatz `--recreate true` wird die Datenbank vorher gelöscht und neu angelegt; das geht nur für Datenbanken, deren Name auf `_Demo` oder `_Dev` endet.

Im Profil `local` gibt es den fiktiven Admin `admin@example.invalid`. Ein Passwort legt man über „Passwort vergessen“ fest; die E-Mail wird lokal nicht verschickt, sondern samt Link ins Protokoll der API geschrieben.

Neue Migration nach einer Modelländerung:

```powershell
dotnet ef migrations add <Name> --project src/HumerBuchhaltung.Infrastructure --startup-project src/HumerBuchhaltung.DbMigrator --output-dir Persistence/Migrations
```

## Azure

Die Anwendung läuft unter <https://humer-buchhaltung.azurewebsites.net>. Die gesamte Infrastruktur steht in `infra/main.bicep`.

**Jeder Merge auf `main` rollt automatisch aus** (Workflow *Deploy application*): bauen und testen, bei Änderungen unter `infra/` zuerst die Infrastruktur, dann Datenbankmigration, Veröffentlichung und eine Prüfung, dass die neue Version antwortet und ihre Datenbank erreicht. Reine Dokumentationsänderungen lösen kein Ausrollen aus.

*Deploy infrastructure* gibt es zusätzlich von Hand, etwa für ein What-if.

Die Workflows melden sich per OIDC mit einer Deployer-Identität an. Es gibt keine gespeicherten Kennwörter oder Schlüssel; Abonnement, Mandant und Identität stehen als Variablen im GitHub-Repository. Die Anwendung selbst greift mit ihrer Managed Identity auf Datenbank, Speicher und E-Mail-Dienst zu.

## Demo-Modus

Mit `App__Mode=Demo` (Startprofil `demo`) läuft die Anwendung für Vorführung und Browser-Tests: dieselben Dienste wie im echten Betrieb, aber auf einer eigenen Datenbank mit erfundenen Daten, mit automatischer Anmeldung als „Demo-Benutzerin“ und ohne Außendienste. Der Modus ist nie mit echten Daten zu verwenden und startet in der Umgebung `Production` nicht.

Eine leere Demo-Datenbank wird beim Start einmal mit erfundenen Personen gefüllt; danach bleibt sie, wie sie ist. Für einen frischen Stand den DbMigrator für `HumerBuchhaltung_Demo` mit `--recreate true` laufen lassen. Die erfundenen Mandanten stehen in `src/HumerBuchhaltung.Infrastructure/Stammdaten/seed.demo.json` und kommen über denselben Import ins System wie später die echten (`docs/STAMMDATEN-IMPORT.md`). Wo der Demo-Modus ein Passwort verlangt (etwa beim Hinzufügen eines Passkeys), lautet es `demo-passwort-2026`.

## Echte Daten gehören nicht ins Repository

Namen, Steuernummern, UID, Bankverbindungen, Belege und Bescheide stehen ausschließlich in privaten Dateien außerhalb der Versionsverwaltung (`*.privat.*`, `privat/`, `dokumente/` sind in `.gitignore` gesperrt). Tests, Seeds, Screenshots und Beispiele verwenden fiktive Werte.

## Hinweise zu Bibliotheken

- **QuestPDF** wird unter der Community-Lizenz verwendet (private Nutzung).
- **SQL-Client und Entra:** Seit Microsoft.Data.SqlClient 7 braucht die Entra-Anmeldung das Zusatzpaket `Microsoft.Data.SqlClient.Extensions.Azure`; ein Test prüft, dass es vorhanden ist.
- **LocalDB auf Windows ARM64:** Ein ARM64-Prozess kann `(localdb)\…` nicht direkt öffnen. `LocalDbConnection.Resolve` ersetzt die Serverangabe automatisch durch die Named Pipe der Instanz.
- **Excel:** Aus Excel gelesene Beträge werden immer auf Cent gerundet, weil Excel Zahlen als Gleitkommawert speichert.
