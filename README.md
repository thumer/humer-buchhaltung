# Humer Buchhaltung

Webanwendung der Familie Humer für Einnahmen, Ausgaben, Belege, Anlagen und alles, was daraus für das Finanzamt entsteht (UVA, Jahreserklärungen als Ausfüllhilfe, Arbeitnehmerveranlagung).

Der Stand der Umsetzung und die Arbeitspakete stehen in [docs/UMSETZUNGSPLAN.md](docs/UMSETZUNGSPLAN.md).

## Aufbau

| Ordner | Inhalt |
|---|---|
| `src/HumerBuchhaltung.Domain` | Fachkern: Regeln und Berechnungen, ohne Abhängigkeiten |
| `src/HumerBuchhaltung.Application` | Anwendungsfälle, Berechtigungen, Schnittstellen nach außen |
| `src/HumerBuchhaltung.Infrastructure` | Datenbank (EF Core), Export (Excel, PDF), später Blob-Ablage und E-Mail |
| `src/HumerBuchhaltung.Api` | ASP.NET-Core-Host: API unter `/api`, liefert die Oberfläche aus |
| `src/HumerBuchhaltung.Web` | Oberfläche: React, TypeScript, Vite |
| `tests/` | Tests je Schicht |
| `docs/` | Umsetzungsplan |
| `.github/workflows/` | Build und später Deployment |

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
# Fenster 1: API im Demo-Modus auf http://localhost:5280
dotnet run --project src/HumerBuchhaltung.Api --launch-profile demo

# Fenster 2: Oberfläche auf http://localhost:5173 (leitet /api an die API weiter)
cd src/HumerBuchhaltung.Web
npm run dev
```

Veröffentlichen baut die Oberfläche mit und legt sie in `wwwroot` ab:

```powershell
dotnet publish src/HumerBuchhaltung.Api -c Release -o publish/api
```

## Demo-Modus

Mit `Anwendung__Modus=Demo` (Startprofil `demo`) läuft die Anwendung für Vorführung und Browser-Tests: fiktive Daten, keine Außendienste. Der Modus ist nie mit echten Daten zu verwenden.

## Echte Daten gehören nicht ins Repository

Namen, Steuernummern, UID, Bankverbindungen, Belege und Bescheide stehen ausschließlich in privaten Dateien außerhalb der Versionsverwaltung (`*.privat.*`, `privat/`, `dokumente/` sind in `.gitignore` gesperrt). Tests, Seeds, Screenshots und Beispiele verwenden fiktive Werte.

## Hinweise zu Bibliotheken

- **QuestPDF** wird unter der Community-Lizenz verwendet (private Nutzung).
- **LocalDB auf Windows ARM64:** Ein ARM64-Prozess kann `(localdb)\…` nicht direkt öffnen. `LocalDbVerbindung.Aufloesen` ersetzt die Serverangabe automatisch durch die Named Pipe der Instanz.
- **Excel:** Aus Excel gelesene Beträge werden immer auf Cent gerundet, weil Excel Zahlen als Gleitkommawert speichert.
