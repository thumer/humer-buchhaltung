# Arbeitsregeln für dieses Repository

Gilt für Menschen und KI-Werkzeuge (Claude Code, Codex). `CLAUDE.md` verweist hierher.

## Worum es geht

Humer Buchhaltung ist eine österreichische Finanz- und Steuersoftware für drei konkrete Mandanten einer Familie: eine PV-Firma (GesbR), ein Einzelunternehmen (Vermittlung) und eine Arbeitnehmerveranlagung. Plan und Arbeitspakete: `docs/UMSETZUNGSPLAN.md`. Die ausführlichen Anforderungen liegen privat außerhalb des Repositorys.

## Unverhandelbar

1. **Keine echten Daten im Repository.** Keine echten Namen von Personen, Steuernummern, UID, IBAN, Adressen, Beträge aus echten Belegen, Belege oder Bescheide – auch nicht in Tests, Seeds, Kommentaren, Commit-Texten oder Screenshots. Fiktive Werte verwenden.
2. **Keine Buchung ohne menschliche Bestätigung.** KI und Importe erzeugen Vorschläge.
3. **Steuerbeträge rechnet der Fachkern**, nachvollziehbar und getestet. Ein Sprachmodell rechnet keine Erklärung.
4. **Gemeldetes bleibt stehen.** Eine Meldung und ihre gespeicherten Werte werden nie geändert; eine Korrektur ist eine eigene Meldung, die die berichtigte nennt. Eine Buchung bleibt änderbar und löschbar, bis ihr Jahr abgeschlossen ist; die UVA zeigt gemeldet, laut Büchern und den Unterschied (`docs/AENDERN-STATT-STORNO.md`).
5. **Mandantentrennung** gilt in jeder Abfrage und hat eigene Tests.

## Zugriff

- **Jeder Endpunkt verlangt eine Sitzung mit zweitem Faktor**, ohne dass man etwas dazuschreiben muss (Fallback-Regel in `Program.cs`). Ausnahmen werden an der Aktion oder am Controller ausdrücklich gesetzt und begründet: `[AllowAnonymous]` nur für Zustand, Anmeldung und Passwort-Link; `AuthPolicies.AnySession` nur für die Sitzung selbst und das Einrichten des zweiten Faktors; `AuthPolicies.Backup` nur für das Abholen der Sicherung. Ein Controller mit geschützten Aktionen trägt kein `[AllowAnonymous]` für alle.
- Die Verwaltung (`/api/admin/…` und die Benutzerverwaltung `/api/users`) verlangt `AuthPolicies.Admin` und prüft das Administratorrecht zusätzlich bei jeder Anfrage gegen die Datenbank (`ActiveAdminFilter`), weil die Sitzung einige Minuten alt sein kann. Beides trägt die Basisklasse `AdminApiController`; jeder Controller der Verwaltung leitet von ihr ab. Das Administratorrecht gibt keinen Zugriff auf Daten eines Mandanten.
- **Mandantentrennung:** Jeder Controller mit Daten eines Mandanten leitet von `MandantScopedController` ab; seine Adressen beginnen mit `MandantRoute` (`/api/mandanten/{mandantId}/…`). Dessen `MandantAccessFilter` prüft bei jeder Anfrage die Zuordnung, bevor die Anfrage gelesen wird, und öffnet erst dann genau diesen einen Mandanten im `MandantScope`. Ohne Zuordnung kommt 404, auch für Administratoren.
- Jede Tabelle mit Daten eines Mandanten setzt `IMandantOwned` um; der Datenbankkontext begrenzt dann jede Abfrage von selbst auf den geöffneten Mandanten. Ohne geöffneten Mandanten liefert sie nichts. `IgnoreQueryFilters` ist nur in der Verwaltung und nur mit ausdrücklicher Einschränkung erlaubt.
- **Änderungsprotokoll:** Entsteht automatisch beim Speichern (`AuditInterceptor`). Jede neue Datensatzart braucht dort eine Regel, sonst schlägt das Speichern fehl. Geheimnisse (Passwort-Hashes, Schlüssel, Tokens) werden nie mitgeschrieben. Einträge lassen sich weder ändern noch löschen; das verhindert ein Trigger in der Datenbank. Gespeichert wird nur asynchron (`SaveChangesAsync`).
- **Abgeschlossene Jahre** (`docs/JAHRESABSCHLUSS.md`): Ob ein Jahr abgeschlossen ist, sagt nur der Datensatz `AbgeschlossenesJahr`, gefragt über `Jahresabschluesse` bzw. `IJahresabschlussService`. Jede Änderung an Daten, die einem Jahr zugeordnet sind, fragt diese Auskunft und lehnt im abgeschlossenen Jahr mit einem Satz ab, was stattdessen geht. Das ist für Buchungen die einzige Sperre: „Gemeldet“ ist eine Auskunft, kein Schloss; storniert wird im laufenden Betrieb nur eine ausgestellte Rechnung (Stornorechnung).
- **Stammdaten:** Jede Art setzt `IStammdaten<TSelf, TData>` um (prüfen, anlegen, ändern, als Eingabeform zurückgeben) und läuft über `IStammdatenService` und eine kleine versiegelte Ableitung von `StammdatenController<TEntity, TData>`, die nur ihre Adresse nennt. Der Klassenname wird zum Namen ihrer Endpunkte (`PersonenController` → `ListPersonen`, `CreatePersonen` …); wer die Klasse umbenennt, benennt die Endpunkte um. Die Prüfung liefert Fehlercodes je Feld; den deutschen Satz dazu bildet `FieldErrorMessages.For`. Verweise auf andere Datensätze werden nur innerhalb des geöffneten Mandanten gefunden.
- Der Import (`IStammdatenImportService`, beschrieben in `docs/STAMMDATEN-IMPORT.md`) legt ausschließlich neue Mandanten an und rührt bestehende nie an. Die Datei mit echten Stammdaten liegt außerhalb des Repositorys.
- **Sicherung** (`docs/SICHERUNG.md`): Die Endpunkte unter `/api/backup` sind die eine Stelle, an der sich ein Gerät ohne Person anmeldet – mit einem Zugangsschlüssel, nur lesend. Alles, was sie herausgeben, ist für den hinterlegten öffentlichen Schlüssel verschlüsselt (`BackupEncryption`); auf diesem Weg verlässt nie Klartext die Anwendung, und ohne hinterlegten Schlüssel gar nichts. Der private Schlüssel kommt nie in die Anwendung, auf die NAS oder ins Repository. Vom Zugangsschlüssel wird nur der Hash gespeichert.
- Die Sicherung liest alle Tabellen; eine neue Tabelle gehört ohne Zutun dazu. Was sich nach einer Änderung nicht mehr unverändert zurückspielen lässt, zeigt der Test T10 (`BackupRestoreTests`).
- **Assistent** (`docs/ASSISTENT.md`): Ein Werkzeug des Sprachmodells (`IAssistentWerkzeug`) liest nur, nur den geöffneten Mandanten und nur über die bestehenden Services; keines schreibt, verschickt oder geht nach außen. Änderungen gibt es nur als Karte, die ein Mensch übernimmt. Er berät auch steuerlich (Rolle einer Steuerberatung) und trennt dabei Daten, hinterlegte Unterlagen und allgemeines Wissen des Modells erkennbar; Beträge für Meldungen und Erklärungen rechnet weiter nur der Fachkern, eine Wirkung nennt er höchstens als gekennzeichnete grobe Schätzung. Fragen, Antworten, Werkzeugergebnisse und Anweisungen kommen nie in Protokoll oder Telemetrie. Das Sprachmodell wird nur über `IAssistentModell` angesprochen; das ist immer das gemessene Modell (Monatslimit je Mandant, jeder Aufruf gezählt), die Anbindung selbst fordert nur es an.
- **Arbeitnehmerveranlagung** (`docs/VERANLAGUNG.md`): Die Ausfüllhilfe rechnet ausschließlich der Fachkern (`VeranlagungRechner`); der Service sammelt nur die Grundlagen, die Oberfläche zeigt nur, was der Server schickt. Eine Einreichung wird nie geändert oder gelöscht, nur einmal mit Grund zurückgenommen; eine Berichtigung ist eine neue Einreichung, die die gültige nennt (`AuditInterceptor` setzt das beim Speichern durch). Die Anwendung reicht selbst nichts ein.
- **Welcher Tag zählt** (`docs/WELCHER-TAG-ZAEHLT.md`): In welchem UVA-Zeitraum und in welchem Jahr der Einnahmen-Ausgaben-Rechnung eine Buchung zählt, bestimmt nur `Periodenzuordnung`; den Satz dazu bildet der Fachkern (`Zaehlauskunft`, `BuchungView.zaehlt`). Die Oberfläche zeigt ihn und bildet keinen eigenen. Eine Zahlung am Jahreswechsel ordnet nur eine Person dem anderen Jahr zu, nie die Anwendung.
- **Doppelte** (`docs/DOPPELTE.md`): Ob zwei Seiten – Buchungen oder das, was die Belegerkennung gelesen hat – derselbe Geschäftsfall sind, sagt nur `Geschaeftsfall.Vergleichen` im Fachkern; Belegnummern vergleicht nur `Belegnummern` (führende Nullen und Trennzeichen zählen nicht). Wer eine Buchung anlegt oder einen Vorschlag bestätigt, zu der es wahrscheinlich schon eine gibt, wird aufgehalten, bis eine Person entscheidet. „Zusammenführen“ (`IDoppelteService`) macht aus zwei Buchungen eine und löscht die andere ohne Storno; die Oberfläche zeigt vorher die Vorschau des Servers und vergleicht nicht selbst.
- **Postfach** (`docs/POSTFACH.md`): Die Anwendung liest ein Postfach nur – jede Anfrage über `IPostfach` ist ein Lesen; dort wird nichts gelöscht, verschoben, markiert oder verschickt. Ein Ordner gehört einem Mandanten (`PostfachOrdner`, in der Datenbank eindeutig) oder ist ausdrücklich gemeinsam für mehrere (`PostfachSammelordner`), nie beides; nur ein Administrator richtet das ein und sieht dabei keine E-Mail und keinen Beleg. Jeder Anhang geht den Weg eines hochgeladenen Belegs (`UploadCheck`, `IDocumentStore`, Prüfsumme je Mandant) und wird ein Beleg „noch nicht gebucht“ mit Herkunft E-Mail; einen Vorschlag daraus macht nur die Belegerkennung. Eine E-Mail mit Zeile (`PostfachNachricht`, im gemeinsamen Ordner `PostfachSichtung`) wird nie noch einmal abgeholt. Was Zugang gibt (Clientschlüssel, Refresh-Token), liegt nur im Key Vault (`IGeheimnisspeicher`) – nie in Datenbank, Protokoll oder Browser; der Code der Anmeldung kommt im Fragment der Adresse zurück. Betreff, Absender, Dateiname, Ordnername, Konto und der Name einer Firma kommen nie in Protokoll oder Telemetrie; der Text einer E-Mail wird nicht gelesen.
- **Postfach, Beurteilung durch das Sprachmodell:** Im Ordner eines Mandanten hält sie nur bei einem klaren Nein zurück, und eine Person kann den Anhang trotzdem übernehmen. Im gemeinsamen Ordner wird ohne Beurteilung nichts übernommen; angesehen werden nur E-Mails mit PDF oder Bild, und von dem, was kein Beleg ist, wird nichts gespeichert außer „angesehen“ (kein Absender, kein Betreff, kein Dateiname). Das Modell nennt eine Firma, aber **sicher ist sie nur, wenn die Anwendung selbst ein Merkmal dieser Firma und keiner anderen im Text des Belegs findet** (`PostfachMerkmalRegeln`); sonst wartet der Anhang (`PostfachZuordnung`), bis eine Person entscheidet. Was wartet, sieht und entscheidet nur, wer jedem Mandanten dieses Ordners zugeordnet ist – alle anderen bekommen 404, auch Administratoren. Nichts wird von selbst von einem Mandanten zum anderen verschoben, und kein Wort des Modells wird angezeigt.
- Ob ein Beleg noch auf eine Buchung wartet, sagt `BelegZuordnung` (`Wartend`, `Zugeordnet`): Das PDF eines Lohnzettels gilt als zugeordnet. Wer wartende Belege abfragt, verwendet diese Regeln und fragt nicht selbst nach `BuchungId`.
- Abgelegte Dateien (Belege) laufen über `IDocumentStore`. Eine Datei wird einmal geschrieben und nie verändert; ihr Name ist eine Kennung, nie der ursprüngliche Dateiname. Gelöscht wird eine Datei nur zusammen mit ihrem Beleg, wenn dieser endgültig gelöscht wird (`IBelegService.DeleteAsync`) – und das nur, wenn er keine bestätigte Buchung belegt, nie eine gemeldete oder festgeschriebene belegt hat und nicht von der Anwendung erzeugt ist –, oder mit einer Unterlage des Steuerwissens, die samt allen Fassungen endgültig gelöscht wird (`ISteuerwissenService.LoeschenAsync`).
- Zugänge werden nie gelöscht, nur deaktiviert. Einzige Ausnahme: Eine Einladung, die nie angenommen wurde (kein Passwort festgelegt, nie angemeldet), kann ein Administrator zurückziehen; der Zugang verschwindet dann samt seinen Zuordnungen, das Protokoll behält ihn. Am eigenen Zugang kann ein Administrator in der Benutzerverwaltung weder das Administratorrecht entziehen noch deaktivieren noch den zweiten Faktor zurücksetzen.
- Jeder Zugang kann eine zweite E-Mail-Adresse haben, an die der Passwort-Link ebenfalls gehen kann. Nur die Person selbst legt sie fest, mit Passwortbestätigung und Nachricht an die erste Adresse – nie ein Administrator, denn über diese Adresse käme er in fremde Mandanten. Angemeldet wird immer mit der ersten Adresse.
- Das eigene Passwort lässt sich unter „Mein Zugang“ ändern; das aktuelle bestätigt es, die laufende Sitzung bleibt, alle anderen enden.
- Über den Passwort-Link aus der E-Mail kann jede Person auf Wunsch auch den eigenen zweiten Faktor zurücksetzen (Handy verloren); Authenticator-App, Wiederherstellungscodes und Passkeys gehen dabei gemeinsam (`SecondFactorReset`). Wer das Postfach hat, kommt damit in den Zugang – das ist so entschieden und kein Versehen. Ohne ausdrücklichen Wunsch bleibt der zweite Faktor bei einem neuen Passwort bestehen.
- Ein Passkey gilt als vollständige Anmeldung, weil das Gerät die Person prüfen muss (Fingerabdruck, Gesicht, PIN); ohne diese Prüfung wird er abgelehnt. Einen Passkey hinzufügen verlangt zusätzlich das Passwort.
- Ändernde Anfragen unter `/api` brauchen den Kopf `X-HB-Client`; die Oberfläche setzt ihn in `api/client.ts`. Geprüft wird er in einer Middleware (`WebClientHeaderCheck`) nach der Anmeldung, für jeden Endpunkt ohne Zutun.
- Zahlen, Kennungen, Daten und Ja/Nein-Werte aus Adresse und Abfrage werden streng gelesen (`StrictSimpleValueBinderProvider`): ein leerer, nur aus Leerzeichen bestehender oder doppelt angegebener Wert ergibt 400, ein fehlender den Standardwert.
- Antworten auf Anmelde- und Passwortanfragen dürfen nicht verraten, ob es eine Adresse gibt. Bewusste Ausnahme: „Passwort vergessen“ zeigt die hinterlegten Adressen verkürzt (`t*****@example.org`). Für eine unbekannte Adresse sieht die Antwort aus wie für einen Zugang ohne zweite Adresse; nur ein Zugang mit zweiter Adresse ist an zwei Einträgen erkennbar. Der Link geht ausschließlich an eine hinterlegte Adresse, die vollständig eingetippt wurde.
- Kennwörter, Codes, Tokens und Links mit Tokens kommen nie in Protokolle. Dasselbe gilt für Namen, E-Mail-Adressen, Steuerkennungen und Inhalte von Datensätzen: Protokollzeilen tragen Kennungen. Die Argumente von Controller-Aktionen erreichen das Protokoll auf keiner Stufe (`ActionArgumentLogging`). Ein Test prüft das für die Abläufe rund um Zugänge.
- Personenbezogene Angaben stehen nie in Adressen (Pfad oder Abfrage); Adressen landen in der Telemetrie.
- Jede Antwort trägt die Sicherheitskopfzeilen aus `SecurityHeaders`. Skripte und Stile kommen nur von der eigenen Adresse; wer etwas von außen einbinden will, muss die Content-Security-Policy dort ausdrücklich ändern und begründen.
- Was ein Passwort oder einen Code prüft oder einen Link verschickt, bekommt `[EnableRateLimiting(AuthRateLimit.Policy)]`; `ArchitectureTests` prüft das für Anfragen mit Passwort, Code oder Token und für jeden Schritt der Anmeldung.
- Anfragen sind auf 1 MB begrenzt; ein Endpunkt, der mehr braucht, sagt das mit `[RequestSizeLimit]`. Hochgeladene Dateien werden mit `UploadCheck` am Inhalt geprüft, nie am Namen.

## Sprache

- **Code ist englisch:** Bezeichner, Kommentare, Dateinamen, Testnamen, Bicep, Workflows, Protokollmeldungen und technische Fehlermeldungen.
- **Österreichische Fachbegriffe bleiben deutsch**, auch mitten im englischen Code, weil sie sich nicht sauber übersetzen lassen: `Mandant`, `Buchung`, `Beleg`, `Kennzahl`, `Umsatzsteuer`, `Vorsteuer`, `Meldezeitraum`, `Anlage`, `Abschreibung`, `Eigenverbrauch`, Formularnamen wie `U30` oder `E6a`. Beispiel: `BuchungService.GetByMandantAsync`, `MoneyRounding.Umsatzsteuer`.
- Fachbegriffe in Bezeichnern ohne Umlaute und ß (`ae`, `oe`, `ue`, `ss`).
- **Deutsch (Österreich) mit echten Umlauten** sind: alles, was Benutzer sehen (Oberfläche, Meldungen an Benutzer, E-Mails, Exporte), sowie README, diese Datei, der Umsetzungsplan und Commit-Texte.
- API-Pfade: technische englisch (`/api/health`), fachliche mit dem deutschen Fachbegriff (`/api/mandanten`).

## Schichten

- `Domain` kennt nichts außer sich selbst. Keine Pakete, keine Datenbank, keine Uhrzeit aus dem System (Zeit wird hereingereicht).
- `Application` kennt `Domain` und definiert Schnittstellen für alles Äußere.
- `Infrastructure` setzt diese Schnittstellen um (EF Core, Dateien, E-Mail, später KI).
- `Api` verdrahtet und stellt HTTP bereit. Keine Fachlogik in Controllern: eine Aktion liest die Anfrage, ruft einen Service und bildet sein Ergebnis mit `TypedResults` auf die Antwort ab. Die `Api` verwendet weder `UserManager`, `SignInManager` und `AppUser` noch den Datenbankkontext, sondern ruft Services auf; `ArchitectureTests` prüft das.
- **Controller:** Jeder Endpunkt unter `/api` ist eine Aktion eines Controllers; Minimal APIs gibt es nur noch für die Rückfallantworten (404 unter `/api`, sonst die Oberfläche) und die OpenAPI-Beschreibung. Ein Controller ist `public sealed`, steht in einer eigenen Datei im Ordner seines Fachbereichs, bekommt seine Services über den Konstruktor und leitet von `ApiController` ab – für die Verwaltung von `AdminApiController`, für Daten eines Mandanten von `MandantScopedController`. Ein neuer Endpunkt bekommt `[Http…("…", Name = "…")]` und `[EndpointSummary("…")]`; das Verzeichnis aller Endpunkte (`EndpointInventoryTests`) zeigt die Änderung und wird nach Durchsicht übernommen. Schritte der Anmeldung tragen `[SignInStep]` und fehlen im Demo-Modus.
- `Backup` (Format der Sicherung) kennt nur sich selbst; die Anwendung und das Abholprogramm `tools/HumerBuchhaltung.BackupTool` verwenden es beide. Das Abholprogramm kennt die Anwendung nur über `/api/backup`.
- `Web` spricht ausschließlich mit `/api`.
- **Services:** Ein Ablauf, den die `Api` aufruft und der Datenbank, Anmeldung oder E-Mail braucht, ist ein Service: die Schnittstelle `I<Gegenstand>Service` in `Application`, die Umsetzung `<Gegenstand>Service` (`internal sealed`) in `Infrastructure`, zum Beispiel `IStammdatenService` und `StammdatenService`. Jede Service-Schnittstelle und jede Service-Klasse steht in einer eigenen Datei, die heißt wie sie; kleine Datentypen (Records, Enums), die dazugehören, dürfen in derselben Datei stehen.
- Keine Services sind: reine Regeln (statische Klassen ohne Schnittstelle, Fachregeln in `Domain`, Regeln der Anwendung wie `UserRules` in `Application`), Anbindungen nach außen (sie heißen nach dem, was sie anbinden: `IEmailSender`, `IDocumentStore`, `IDatabaseStatus`), Helfer innerhalb von `Infrastructure` (`AccountMailer`, `SecondFactorReset`) sowie Zustand und Kontext einer Anfrage (`MandantScope`, `IActorProvider`).

## Oberfläche

- Stil: ruhig und klar. Viel Weißraum, eine Akzentfarbe, je Ansicht höchstens eine Hauptaktion (`Button variant="primary"`), große gut lesbare Beträge.
- Farben, Schrift und Rundungen stehen einmal als Tokens in `src/index.css` (hell und dunkel) und werden über Tailwind-Klassen wie `bg-surface` oder `text-ink-muted` verwendet. Seiten legen keine eigenen Farben fest.
- Seiten bestehen aus den Bausteinen in `src/ui` (Knopf, Felder, Dialog, Tabelle, Hinweise, Menü, Betrag). Fehlt etwas, kommt es dort dazu und auf die Seite „Bausteine“ (`/bausteine`).
- Beträge und Daten immer über `src/ui/format.ts` (1.234,56 € und 29.11.2026), Beträge rechtsbündig in Tabellenziffern (`Amount`).
- Adressen: `src/app/router.tsx`. Seiten eines Mandanten liegen unter `/m/<Mandant>/…`; das gewählte Jahr steht als `?jahr=` in der Adresse (`useMandantId`, `useJahr`).
- Daten vom Server laufen über TanStack Query (`src/api/queries.ts`); nach einer Änderung den betroffenen Schlüssel für ungültig erklären. „Was ist zu tun?“ (Startseite und Zahl am Eingang) erklärt der Query-Client nach jeder erfolgreichen Änderung selbst für ungültig. Formulare mit mehreren Feldern nutzen React Hook Form mit Zod.
- Begriffe: Ein Beleg ist „noch nicht gebucht“, eine Buchung „unbezahlt“, eine Bankzeile „ungeklärt“. „Offen“ steht für keines der drei, weil es alle drei heißen könnte. Wie eine Buchung entstanden ist, sagt `buchungHerkunft` (`src/prototype/buchung/herkunftTexte.ts`).
- Jedes Feld hat eine sichtbare Beschriftung, Fehlermeldungen sagen, was zu tun ist, und alles ist mit der Tastatur bedienbar. Jede Seite wird bei 375 px Breite geprüft.
- Die Arbeitsseiten eines Mandanten (Start, Eingang, Buchungen, Belege, UVA, Anlagen) sind aus dem klickbaren Prototyp entstanden und liegen noch in `src/prototype`; sie laufen vollständig auf der API und sind im echten Betrieb erreichbar. Es gibt dort keinen Speicher im Browser und keine eigenen Berechnungen mehr: `calc.ts` addiert nur, was der Server schickt, `model.ts` hält die gemeinsamen Typen der Formulare. Was neu dazukommt, bekommt einen eigenen Ordner nach seinem Fachbereich (wie `src/fahrten`).
- Das Menü zeigt nur Auswertungen, die für den Mandanten im gewählten Jahr gelten können (`src/app/bereiche.ts`: UVA laut Steuerprofil, Einnahmen-Ausgaben-Rechnung, Anlagen, Fahrten und Export mit Gewinnermittlung, Eigenverbrauch mit Standort, Arbeitnehmerveranlagung für eine Privatperson). Das ist Bequemlichkeit, kein Schutz; den Zugriff prüft der Server.

## Geld und Rundung

- Beträge sind `decimal` mit zwei Nachkommastellen (`decimal(18,2)` in der Datenbank). Kein `double` für Geld.
- Gerundet wird je Position kaufmännisch auf Cent über `MoneyRounding.ToCents`; Summen entstehen aus gerundeten Positionen.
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

- Windows auf ARM64. LocalDB wird über `LocalDbConnection.Resolve` angesprochen; alle SQL-Zugriffe laufen über `UseAppSqlServer`.
- Tests gegen die Datenbank nutzen LocalDB oder die Verbindung aus der Umgebungsvariable `HB_TEST_SQL` (GitHub Actions).
- Browser- und Oberflächentests laufen im Demo-Modus. Er nutzt dieselben Dienste wie der echte Betrieb auf der Datenbank `HumerBuchhaltung_Demo` mit erfundenen Daten (`DemoDataSeeder`); es gibt keine zweite Umsetzung „für die Demo“. Neue Funktionen bekommen dort erfundene Beispieldaten.
- Nach einer neuen Migration den DbMigrator für `HumerBuchhaltung_Dev` und `HumerBuchhaltung_Demo` laufen lassen (Befehle im README).
- Der Vorschau-Server der Claude-App erreicht LocalDB nur, wenn er die Instanz selbst gestartet hat. Meldet die API beim Start „reports no pipe name“ mit Zustand „Stopped“: `sqllocaldb stop MSSQLLocalDB` ausführen und die Vorschau neu starten.

## Datenbank

- Schemaänderungen ausschließlich über EF-Core-Migrationen:
  `dotnet ef migrations add <Name> --project src/HumerBuchhaltung.Infrastructure --startup-project src/HumerBuchhaltung.DbMigrator --output-dir Persistence/Migrations`
- Angewendet werden sie vom `DbMigrator` (lokal von Hand, in Azure durch den Workflow), nie beim Start der Anwendung.
- Die Anwendung hat in Azure nur Lese- und Schreibrechte auf Daten, keine Schemarechte.

## Azure

- **Jeder Merge auf `main` rollt automatisch aus** (Workflow „Deploy application“): bauen, testen, bei Änderungen unter `infra/` zuerst die Infrastruktur, dann Datenbankmigration und Veröffentlichung. Reine Dokumentationsänderungen (`docs/`, `*.md`) lösen kein Ausrollen aus.
- Auf `main` kommt deshalb nur, was ausgerollt werden darf. Änderungen laufen über Pull Requests mit grünem PR-Build.
- Migrationen müssen zur laufenden Version passen: zuerst erweitern, erst in einem späteren Schritt entfernen.
- Infrastruktur steht vollständig in `infra/` (Bicep) und wird nur über Workflows ausgerollt, nie von Hand im Portal. „Deploy infrastructure“ gibt es zusätzlich für ein What-if oder ein gezieltes Ausrollen von Hand.
- Keine Kennwörter, Schlüssel oder Verbindungsgeheimnisse: Anwendung und Workflows melden sich über Managed Identities an.
- Abonnement, Mandant und Deployer-Identität stehen als GitHub-Variablen im Repository, nicht in Dateien.

## Tests

- MSTest. Datei `*Tests.cs`, Methode `Subject_Expectation`, Aufbau Arrange – Act – Assert.
- Rechenregeln werden gegen fiktive, aber realistisch aufgebaute Fälle getestet.
- Jede Berechtigungsregel hat einen Test, der den verbotenen Zugriff versucht.

## Erledigt heißt

Tests grün, Lint und Typprüfung sauber, im Demo-Modus vorführbar, im Handy-Format geprüft, keine echten Daten im Repository, Umsetzungsplan aktualisiert.

## Commits

Kurze Betreffzeile im Imperativ, bei Bedarf mit Bereich: `Api: Zustandsabfrage ergänzen`. Ein Commit je zusammenhängender Änderung.
