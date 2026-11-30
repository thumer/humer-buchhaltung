# Humer Buchhaltung – Umsetzungsplan Stufe 0 und 1

Stand 29.11.2026 · abgestimmt, Stufe 0 umgesetzt und in Betrieb.

## Stand der Umsetzung

| Paket | Stand | Anmerkung |
|---|---|---|
| S0-1 Grundgerüst | erledigt | Solution, vier Projekte, React-Oberfläche, Demo-Profil, Arbeitsregeln. Bibliotheken auf .NET 11 und Windows ARM64 durch Tests belegt (EF Core mit SQL Server, ClosedXML, QuestPDF) |
| S0-2 PR-Build | erledigt | Erster Lauf auf GitHub grün (Backend mit SQL-Server-Container, Oberfläche, Sperre gegen private Dateien). Der Nachweis, dass ein absichtlicher Fehler den Lauf rot macht, steht noch aus |
| S0-3 Infrastruktur | erledigt | App Service (.NET 11), Azure SQL Basic mit reiner Entra-Anmeldung, Speicher, Protokollierung und E-Mail-Dienst sind über Bicep ausgerollt. Die Anwendung läuft unter `humer-buchhaltung.azurewebsites.net` und erreicht ihre Datenbank per Managed Identity. Jeder Merge auf `main` rollt automatisch aus |
| S0-4 Datenbank | erledigt | EF-Core-Migrationen, `DbMigrator`, Zustandsabfrage meldet die Datenbank; Tests gegen LocalDB und SQL-Server-Container; Migration und Berechtigung der Anwendung laufen im Deployment |
| S0-5 Anmeldung | erledigt | **Teil 1:** Benutzer und Sitzung, Anmelden und Abmelden, Sperre nach fünf Fehlversuchen, Begrenzung der Anfragen, Passwort über Link festlegen, erster Admin wird beim Start angelegt. **Teil 2:** E-Mail-Versand über Azure Communication Services mit der Managed Identity der Anwendung; die Zustellung an ein echtes Postfach ist belegt, die Nachricht landete dort aber im Spam-Ordner (siehe Erkenntnisse). **Teil 3:** Zweiter Faktor ist Pflicht: Ohne ihn liefert kein Endpunkt Daten (Fallback-Regel), Einrichtung mit Authenticator-App und QR-Code, zehn Wiederherstellungscodes, vertrautes Gerät für 30 Tage. **Teil 4a:** Benutzerverwaltung für Administratoren (Seite „Benutzer“): Zugang anlegen und per E-Mail einladen, Name und Administratorrecht ändern, Link erneut senden, Sperre aufheben, deaktivieren und aktivieren, zweiten Faktor zurücksetzen (mit Benachrichtigung an die betroffene Person). Im Demo-Modus mit erfundenen Benutzern vorführbar. **Teil 4b:** Passkeys: Anmelden ohne Passwort und Code über „Mit Passkey anmelden“, Verwalten auf der Seite „Mein Zugang“ (hinzufügen mit Passwortbestätigung und Hinweis per E-Mail, entfernen). Die Abläufe sind mit einem nachgebauten Authenticator getestet; die Probe mit echtem Fingerabdruck am Handy steht noch aus |
| S0-6 Rechte und Protokoll | erledigt | Mandant mit Art, Zuordnung von Zugängen je Mandant, Zugriffsprüfung bei jeder Anfrage, Begrenzung jeder Abfrage auf den geöffneten Mandanten, Administrator ohne fachliche Rechte. Änderungsprotokoll entsteht automatisch beim Speichern (wer, wann, was, vorher und nachher) und ist in der Datenbank gegen Ändern und Löschen gesperrt. Seiten „Mandanten“ und „Protokoll“ für Administratoren, Änderungsprotokoll je Mandant für Zugeordnete. T8 besteht als automatischer Test, soweit es schon Daten je Mandant gibt (Belege und Chat folgen später und fallen unter denselben Schutz) |
| S0-8 Design-Grundlage | erledigt | Farben, Schrift und Rundungen als Tokens für hell und dunkel; Bausteine für Knöpfe, Felder, Dialog, Tabelle, Listen, Hinweise, Menü und Beträge; Bausteinseite unter `/bausteine`. Rahmen mit Navigation, Mandanten- und Jahreswahl auf jeder Seite, am Handy als ausklappbares Menü. Router mit Adressen je Mandant (`/m/<Mandant>/…?jahr=`). Alle bisherigen Seiten sind umgestellt. Die Abstimmung des Aussehens mit der Hauptbenutzerin folgt mit dem Prototyp |
| S0-7 Mandanten und Stammdaten | erledigt | Stammdaten je Mandant: Bezeichnung, Anschrift und Steuernummern, Personen, Beteiligungen mit Gültigkeit, Steuerprofil mit Gültigkeit, Bankkonten, Geschäftspartner mit Erkennungsmerkmalen, Standorte, technische Anlagen, Zählpunkte, Kategorien mit Kennzahlen je Jahr. Eingabeprüfung (IBAN, UID-Nummer, Zählpunkt, Anteile ergeben 100 %), Verweise nur innerhalb des Mandanten, alles im Änderungsprotokoll. Import ganzer Mandanten aus einer Datei mit Probelauf (`docs/STAMMDATEN-IMPORT.md`). Die echten Stammdaten der drei Mandanten sind seit 29.11.2026 eingespielt, nachdem die Sicherung von der NAS erprobt war; die Zugänge der Beteiligten sind angelegt und zugeordnet. Offen bleiben beim zweiten Mandanten Gewerbewortlaut, Rechnungsbild und Nummernkreis. Standard-Steuerschlüssel je Geschäftspartner und die Zuordnung der Kategorien zu Kennzahlen folgen mit dem Regelwerk (S1-1) |
| S0-10 Betrieb | erledigt | Sicherheitskopfzeilen, neutrale Fehlerantworten mit Kennung, Telemetrie in Application Insights ohne Inhalte, Alarme per E-Mail bei Ausfall, Größenbegrenzung der Anfragen, Prüfung hochgeladener Dateien am Inhalt (für die Belege vorbereitet), Test gegen Adressen und Tokens im Protokoll. Checkliste und Hinweise für den Betrieb: `docs/BETRIEB.md`. Von Hand offen: Blick in Application Insights und Empfang einer Alarm-E-Mail |
| S0-9 Sicherung | erledigt | Die Anwendung gibt Datenbank und Belege nur verschlüsselt für einen hinterlegten öffentlichen Schlüssel heraus; der private Schlüssel entsteht im Browser und bleibt beim Administrator. Die NAS holt mit einem eigenen Zugang ab, der nichts anderes öffnet. Abholprogramm `hb-backup` als Container für Intel/AMD und ARM: datierte Stände mit Prüfsummen, Belege nur einmal, Staffelung 30 Tage / 12 Monate / Jahresstände, Prüfen ohne Schlüssel, Wiederherstellen in eine leere Datenbank. Seite „Sicherung“ in der Verwaltung mit Stand, Schlüssel, Zugängen und Verlauf; Hinweis auf jeder Seite, wenn 36 Stunden nichts ankam. T10 besteht als automatischer Test (jede Zeile und jede Datei verglichen, dazu Störfälle) und wurde am Entwicklungsrechner von Hand durchgespielt. Anleitung: `docs/SICHERUNG.md`. Seit 29.11.2026 holt die NAS (Synology DS916+) jede Nacht ab; die Wiederherstellung von der NAS in eine leere Datenbank ist gelungen. Offen: die Probe mit Belegen wiederholen, sobald es welche gibt (S1-3) |
| Umbau auf Controller und Services | erledigt | Auf Wunsch (29.11.2026): Endpunkte in Controller-Klassen, Abläufe einheitlich als `…Service` hinter einer Schnittstelle, reine Fachregeln in `Domain`; nach außen ändert sich nichts. Fünf einzeln ausrollbare Schritte. Erledigt: Sicherheitsnetz aus Tests (Verzeichnis aller Endpunkte mit Zugriffsregeln), einheitliche Namen der Services, Logik aus den Endpunkten in Services gezogen (Anmeldung, Passwort-Link, zweiter Faktor, eigener Zugang, Sicherung; reine Regeln in `Domain` und `UserRules`). Danach alle Endpunkte in Controllern, in zwei Teilen: zuerst Verwaltung, Sicherung und Zustand, dann Mandanten, Stammdaten, Anmeldung und eigener Zugang. Basisklassen tragen die Prüfungen (`AdminApiController`, `MandantScopedController`); Minimal APIs bleiben nur für die Rückfallantworten und die OpenAPI-Beschreibung. |
| Prototyp | erledigt | Alle acht Bildschirme sind gebaut und laufen im Demo-Modus mit erfundenen Daten 2026 eines PV-Betriebs (Q1–Q3 gemeldet): Start, Eingang, Buchung erfassen, Buchungsliste, Belegprüfung, Anlagen, UVA und Beleg aufnehmen am Handy. Nur im Demo-Modus sichtbar; sonst antworten die Adressen wie unbekannte. Alles Prototyp-Eigene liegt in `src/prototype`: Typen in der Form der künftigen API, ein Speicher im Browser (bestätigen, verwerfen, rückgängig, stornieren, melden, Dubletten, Dateien als Beleg) und vorläufige Berechnungen in ganzen Cent als Platzhalter für den Fachkern. Fehlende Bausteine sind dazugekommen (Leiste unten, Aufklappen, breite Arbeitsseite, Sortieren in Tabellen). Am 29.11.2026 angesehen und als gute Basis befunden; dabei festgelegt: „Beleg aufnehmen“ wird ein echter Scan mit automatischer Entzerrung, mehrseitig (S1-13). Der Durchgang mit der Hauptbenutzerin ist erfolgt: passt vorerst, die Fachlogik hinter den Bildschirmen kann gebaut werden |
| S1-13 Scannen am Handy | gebaut, Test am iPhone offen | „Beleg aufnehmen“ scannt: „Scannen“ öffnet die Kamera in der Seite, der Umriss wird erkannt und bei ruhigem Bild von selbst aufgenommen, die nächste Seite gleich danach; „Fertig“ zeigt die Seiten (drehen, ordnen, entfernen mit „Rückgängig“, Ecken nachziehen, einzelne Seite neu aufnehmen, Darstellung Original/Farbe/Graustufen/Schwarz-Weiß, Vorgabe „Farbe“); „Ablegen“ schickt ein PDF mit Fortschritt an die Belege, ein Fehlschlag behält alles und bietet „Noch einmal“, eine Dublette wird in Worten gemeldet. Vorhandenes PDF oder Foto bleibt als stille Alternative, ein Foto lässt sich vorher gerade ziehen. Ohne Live-Kamera (verweigert, kein Gerät, keine sichere Verbindung) sagt die Seite das und nimmt die Kamera-App oder die Dateiauswahl. Seiten bis zum Ablegen auf dem Gerät gehalten (IndexedDB, je Person, Mandant und Bildschirm, nach 7 Tagen gelöscht), höchstens 20 Seiten je Scan; zu dunkle Seiten werden gemeldet. Seiten bis 5 Megapixel (A4 etwa 225 dpi), JPEG 0,85, Seitengröße wie das Original in A4 eingepasst. Wiederverwendbar über `useBelegScan` (Vollbild, liefert das PDF als Datei) für Belegprüfung und Buchung. Versuchsseite entfernt; „Technische Angaben“ mit „Angaben kopieren“ unten auf der Seite. Eigener Code ohne Bibliothek, nur auf dieser Seite geladen, Sicherheitskopfzeilen unverändert. Prüfungen: `npm run scan:check` (Geometrie, Seiten, PDF, Helligkeit) und `npm run scan:benchmark` (Erkennung, alle zwölf Fälle). Ob es am iPhone gut genug ist, entscheidet der Test mit echten Belegen; sonst wird die iPhone-App geplant |
| S1-3 Belege | in Arbeit | Service und API: Hochladen (PDF, JPEG, PNG, WebP bis 25 MB, am Inhalt geprüft; HEIC wird mit Hinweis abgewiesen, weil nur Safari es anzeigt), Ablage über den Dokumentenspeicher unter einer Kennung, Liste nach Zustand, Anzeige und Herunterladen, zu einer Buchung legen und lösen, verwerfen und zurücknehmen. Dieselbe Datei zweimal wird über die Prüfsumme erkannt, auch wenn sie verworfen ist; Hinweise auf doppelt erfasste Buchungen über Partner + Belegnummer oder Betrag + Datum. Ein PDF erscheint im Rahmen der eigenen Seite: Nur die Antwort mit der Datei darf von der Anwendung eingebettet werden und lädt selbst nichts. Erfundene Demo-Belege, Tests für jeden verbotenen Zugriff und die Sicherung (T10 mit Belegen). „Beleg aufnehmen“ läuft auf der echten API; Bausteine zum Anzeigen und Hochladen liegen in `src/belege`. Offen: Belegprüfung und Buchungsformular an die echten Belege anschließen (mit den Buchungen), Probe der Sicherung von der NAS mit Belegen |
| S1-5 Anlagen und Abschreibung | in Arbeit | Fachkern rechnet Plan, Übernahme zum 31.12.2025 mit Befund bei abweichendem Buchwert, Abgang und Anlagenverzeichnis; die Regeln des Jahres kommen aus dem Regelwerk (eine Halbjahresregel statt zwei). Service und API unter `…/wirtschaftsgueter`: Verzeichnis eines Jahres, Plan, erfassen, übernehmen, ändern, löschen, Abgang erfassen und zurücknehmen, mit Version und Sperre für abgeschlossene Jahre (eine Buchung des Jahres ist festgeschrieben). Der Bildschirm „Anlagen“ läuft auf der API, noch hinter der Demo-Sperre; Demo-Daten wie im Prototyp. Offen: Zugang aus einer Eingangsrechnung (Verknüpfung mit Buchungen, S1-1), T2 mit dem echten Verzeichnis, Regelwerk 2027 |
| S1-4 Vorlagen und Stammdaten zum Regelwerk | in Arbeit | Stammdaten ergänzt: Versteuerungsart im Steuerprofil (Istbesteuerung als Vorgabe), je Kategorie die Zeile der Einnahmen-Ausgaben-Rechnung je Jahr, „regelmäßig wiederkehrend“ und die allgemeine nicht ansetzbare Kostenart, üblicher Steuerschlüssel je Geschäftspartner – alles in den Formularen, im Import und im Protokoll. Eine Änderung lässt Felder, die sie nicht nennt, unverändert. Vorlagen als Stammdaten mit der Liste „Fehlt noch“ (20 Tage nach Ende des Zeitraums, nach Leistungsdatum) und einer aus der Vorlage vorbereiteten Buchung über die API; der Demo-Mandant hat die Vorlagen des Prototyps. Offen: Start und Buchungsformular auf die echte API umstellen |
| S1-6 Einnahmen-Ausgaben-Rechnung | in Arbeit | Fachkern rechnet das Jahr (`Domain/Auswertung`): Jahr nach dem Tag der Zahlung, 15-Tage-Regel nur bei als wiederkehrend markierter Kategorie, netto, Privatanteil je Position auf Cent, Storno im Jahr seiner Zahlung, Vorschläge nie. Zeilen des Regelwerks mit ihren Posten und der Aufteilung nach Anlage, Abschreibung samt Restbuchwert beim Abgang aus dem Anlagenverzeichnis, Ergebnis und Anteile der Beteiligten (bei Wechsel im Jahr nach Tagen, auf den Cent). Sichtbar statt still falsch: „nicht zugeordnet“, „noch nicht bezahlt“, Vorschläge; Kauf eines Wirtschaftsguts (Buchung, die ein Wirtschaftsgut nennt) zählt nicht als Ausgabe, Hinweise bei Anlagenkauf als Ausgabe und über der GWG-Grenze. Grundfreibetrag nur zur Information. API `…/einnahmen-ausgaben?jahr=`, Bildschirm „Einnahmen-Ausgaben-Rechnung“ hinter der Demo-Sperre. Offen: Rechenprobe mit den Zahlen 2025, Durchsicht der mit „Steuerberater“ markierten Punkte, Eigenverbrauch ohne Zahlung, Bewirtung zur Hälfte |
| S1-7 UVA | in Arbeit | Welcher Voranmeldungszeitraum zu einer Buchung gehört, sagt eine Stelle für Buchungsliste, Sperre und UVA (`BuchungPerioden`): Versteuerungsart aus dem Steuerprofil am Leistungsdatum, monatlich oder vierteljährlich nach dem Profil am Quartalsbeginn. Service und API unter `…/uva`: Zeiträume eines Jahres mit Fälligkeit und Ergebnis, je Zeitraum jede Kennzahl mit Posten vom Regelwerk berechnet, was noch nicht zählt (Vorschläge, offene Belege, Unbezahltes, ohne Beleg). „Gemeldet“ speichert den Stand und sperrt die Buchungen in einem Schritt (laufender Zeitraum nur mit Bestätigung). Ein vergessener Beleg kommt nur ausdrücklich als Nachtrag in einen gemeldeten Zeitraum; die Seite zeigt dann den Unterschied je Kennzahl mit den Buchungen dahinter, die Werte für die Berichtigung und markiert sie als eigene Meldung. Der Bildschirm „UVA“ läuft auf der API, noch hinter der Demo-Sperre; im Demo-Modus sind Q1–Q3 2026 gemeldet. Offen: Fragen an die Steuerberatung (Zeitpunkt bei Ist-Besteuerung und Übergang der Steuerschuld, Wechsel der Versteuerungsart, Berichtigung oder Nachholen im laufenden Zeitraum), T1/T5/T18 mit echten Zahlen |
| S1-2 Buchungen: Eingang | in Arbeit | Vorschläge reicht ein Import über `IVorschlagService` ein (Herkunft „Uebernahme“, Bezeichnung der Übernahme), alle oder keinen; gespeichert wird nur, was die Datenbank hält (Partner, Kategorien und Anlage müssen im Mandanten bestehen, Beträge stimmen), die Regeln des Jahres prüft erst das Bestätigen. Service und API unter `…/vorschlaege`: Liste mit Zeitraum, Dublettenhinweisen und Regelverstößen; bestätigen (einzeln, mehrere oder mit Korrektur) prüft wie eine von Hand erfasste Buchung, mehrere nur alle oder keinen; ablehnen löscht den Vorschlag, sein Beleg geht zurück in die Belegprüfung; Rückgängig (zurücknehmen, wiederherstellen) eine Stunde lang und nur für dieselbe Person, Herkunft und Eingang eines zurückgeholten Vorschlags kommen aus dem Änderungsprotokoll. Der Bildschirm „Eingang“ und „Im vollständigen Formular bearbeiten“ laufen auf der API; im Demo-Modus warten sechs erfundene Vorschläge. Offen: Hochladen der Übergabedatei der Übernahme (S1-11) ruft `ProposeAsync`, Zähler am Menüpunkt und Startseite auf die API umstellen, Aufräumen des Prototyp-Eingangs |
| Scan-Versuch (vor S1-13) | gebaut, Test am iPhone offen | Seite „Scan-Versuch“ unter Verwaltung, nur für Administratoren, auch im echten Betrieb. Live-Kamera im Browser mit erkanntem Umriss und Auslösen von selbst, Kamera-App oder vorhandenes Foto als Ausweg; Ecken nachziehen mit Lupe und Tastatur; Entzerren mit den echten Seitenverhältnissen; Original, Farbe, Graustufen, Schwarz-Weiß; mehrere Seiten drehen, ordnen, entfernen mit „Rückgängig“; ein PDF über das Teilen-Menü. Alles auf dem Gerät, nichts wird hochgeladen. Erkennung, Entzerren und PDF sind eigener Code ohne Bibliothek (OpenCV.js verworfen: mehrere MB und `'wasm-unsafe-eval'` in der Content-Security-Policy); Sicherheitskopfzeilen unverändert. Mit erfundenen Fotos gemessen (`npm run scan:benchmark`): alle zwölf Fälle erkannt, Ecken unter einem halben Pixel genau, Seitenverhältnis unter 1 % daneben. Ob es am iPhone gut genug ist, entscheidet der Versuch mit echten Belegen; sonst wird die iPhone-App geplant |
| S1-3 Belege | in Arbeit | Service und API: Hochladen (PDF, JPEG, PNG, WebP bis 25 MB, am Inhalt geprüft; HEIC wird mit Hinweis abgewiesen, weil nur Safari es anzeigt), Ablage über den Dokumentenspeicher unter einer Kennung, Liste nach Zustand, Anzeige und Herunterladen, zu einer Buchung legen und lösen, verwerfen und zurücknehmen. Dieselbe Datei zweimal wird über die Prüfsumme erkannt, auch wenn sie verworfen ist; Hinweise auf doppelt erfasste Buchungen über Partner + Belegnummer oder Betrag + Datum. Ein PDF erscheint im Rahmen der eigenen Seite: Nur die Antwort mit der Datei darf von der Anwendung eingebettet werden und lädt selbst nichts. Erfundene Demo-Belege, Tests für jeden verbotenen Zugriff und die Sicherung (T10 mit Belegen). „Beleg aufnehmen“ läuft auf der echten API; Bausteine zum Anzeigen und Hochladen liegen in `src/belege`. Buchungsformular und Belegprüfung laufen auf den echten Belegen: Belege neben der Buchung hochladen (auch per Ziehen), zuordnen, lösen und verwerfen mit „Rückgängig“; eine neue Buchung nimmt ihre Belege beim Speichern in einem Schritt mit (`belegIds`), bis dahin warten sie in der Belegprüfung; Dubletten-Hinweise beim Tippen. Ein Endpunkt für das Regelwerk (`GET /api/regelwerke`), die Beträge beim Tippen rechnet der Fachkern (`POST /api/regelwerke/{jahr}/betraege`). Offen: Probe der Sicherung von der NAS mit Belegen; Belegerkennung (Stufe 3) |
| S1-5 Anlagen und Abschreibung | in Arbeit | Fachkern rechnet Plan, Übernahme zum 31.12.2025 mit Befund bei abweichendem Buchwert, Abgang und Anlagenverzeichnis; die Regeln des Jahres kommen aus dem Regelwerk (eine Halbjahresregel statt zwei). Service und API unter `…/wirtschaftsgueter`: Verzeichnis eines Jahres, Plan, erfassen, übernehmen, ändern, löschen, Abgang erfassen und zurücknehmen, mit Version und Sperre für abgeschlossene Jahre (eine Buchung des Jahres ist festgeschrieben). Der Bildschirm „Anlagen“ läuft auf der API, noch hinter der Demo-Sperre; Demo-Daten wie im Prototyp. Offen: Zugang aus einer Eingangsrechnung (Verknüpfung mit Buchungen, S1-1), T2 mit dem echten Verzeichnis, Regelwerk 2027 |
| S1-4 Vorlagen und Stammdaten zum Regelwerk | in Arbeit | Stammdaten ergänzt: Versteuerungsart im Steuerprofil (Istbesteuerung als Vorgabe), je Kategorie die Zeile der Einnahmen-Ausgaben-Rechnung je Jahr, „regelmäßig wiederkehrend“ und die allgemeine nicht ansetzbare Kostenart, üblicher Steuerschlüssel je Geschäftspartner – alles in den Formularen, im Import und im Protokoll. Eine Änderung lässt Felder, die sie nicht nennt, unverändert. Vorlagen als Stammdaten mit der Liste „Fehlt noch“ (20 Tage nach Ende des Zeitraums, nach Leistungsdatum) und einer aus der Vorlage vorbereiteten Buchung über die API; der Demo-Mandant hat die Vorlagen des Prototyps. Das Buchungsformular startet aus der Vorlage über die API. Offen: Start auf die echte API umstellen |
| S1-8 Fahrtenliste | gebaut, im Demo-Modus vorführbar | Gespeicherte Strecken als Stammdaten, Fahrten je Jahr (Datum, Strecke oder freie Angabe, hin und zurück, Zweck, Fahrer aus den Personen, Mitfahrer), das Kilometergeld rechnet der Fachkern je Fahrt mit dem Regelwerk des Jahres und zeigt die Jahresgrenze von 30.000 km. Bildschirm „Fahrten“ (noch hinter der Demo-Sperre): Summe groß, Eintragen mit Enter Fahrt um Fahrt, Strecken auf derselben Seite. Die Übernahme legt einmal im Jahr eine Ausgabe „Fahrtenliste <Jahr>“ über den Buchungsservice an (ohne Vorsteuer, privat ausgelegt) und hält Zahlen und Sätze fest; danach bleiben die Fahrten des Jahres gesperrt, bis die Übernahme zurückgenommen wird, was nur geht, solange die Buchung nicht gemeldet ist. Offen: Probe mit der echten Liste 2025 (privat), eine Kategorie für Reise- und Fahrtspesen in den echten Stammdaten |
| S1-9 Eigenverbrauch | gebaut, im Demo-Modus vorführbar | Eigenverbrauch je Jahr und Standort mit Quellen je Menge (eine gilt, die Abweichung der anderen steht daneben), von Hand eingegebenen Lieferantenrechnungen (anteilig nach Tagen im Jahr), Preisbestandteilen und Umsatzsteuer-Behandlung mit Begründung. Der Fachkern rechnet den Durchschnittspreis (auf Zehntelcent gerundet, aus dem ungerundeten Quotienten; der genaue Preis zur Information), den Betrag einmal auf Cent und die Befunde: Ertrag je kWp (700 bis 1.400 kWh), Eigenverbrauchsanteil, Rechnungen gegen Zukauf, Preis, Vorjahr – Hinweise, keine Sperren. Regelwerk 2025/2026: Steuerschlüssel „EVohneUSt“ (berührt die UVA nicht) neben „USt20“. Die Übernahme bucht in einer Transaktion eine Einnahme „Eigenverbrauch <Jahr>“ am 31.12. mit Zahlungsweg „Entnahme“ (zählt so in der E/A) und legt die Berechnung als PDF-Beleg ab; Zurücknehmen verwirft das PDF, gelöscht wird nichts. Buchungen aus Fahrtenliste und Eigenverbrauch sind in den Buchungen schreibgeschützt. Bildschirm „Eigenverbrauch“ hinter der Demo-Sperre. Offen: Umsatzsteuer mit dem Steuerberater klären (Kennzahl 001), Übernahme in einen schon gemeldeten Zeitraum, eigene Herkunft für erzeugte Belege |
| S1-12 Startseite | in Arbeit | „Was ist zu tun?“ läuft auf der API `…/offene-punkte?jahr=`: Eingang (Vorschläge), Belege zur Prüfung, Buchungen ohne Beleg (dieselbe Regel wie der Filter der Buchungsliste: kein Beleg und kein Storno), fehlende Buchungen laut Vorlagen, Fristen (UVA-Zeiträume, die begonnen haben und nicht gemeldet sind; das Vorjahr nur, wenn dort schon in der Anwendung gebucht oder gemeldet wurde), der laufende Zeitraum mit dem Ergebnis bisher und dem Stand der regelmäßigen Buchungen. Jede Zahl kommt vom Service, dem sie gehört, und führt zur Liste dahinter. Den nächsten Schritt bestimmt der Server (`NaechsterSchrittRegel`, getestet), die Seite sagt ihn in Worten. Ohne UVA (kein Steuerprofil, Kleinunternehmer) fehlen Fristen und Ergebnis; ohne Regelwerk des Jahres heißt das Ergebnis „noch nicht gerechnet“. Offen: Eingang, Belegprüfung und „Buchung aus Vorlage“ im Formular hängen noch am Prototyp-Speicher (andere Pakete); die Zahl am Menüpunkt „Eingang“ soll `eingang.anzahl` lesen; weitere Fristen (Erklärungen) |
| S1-10 Export | in Arbeit | Service und API unter `…/export`: Excel-Mappe eines Jahres (Übersicht mit Exportzeitpunkt, Person und Version und den Kennzahlen der Anwendung neben den Summen der Blätter samt Differenz; Einnahmen-Ausgaben-Rechnung im Aufbau der bisherigen Mappe mit Einnahmen nach Anlage und Summen als Formeln; auf Wunsch ein Blatt „Begründungen“ wie die bisherige zweite Mappe; je begonnenem Voranmeldungszeitraum ein Blatt wie die Quartalsmappe, gemeldete mit den gemeldeten Zahlen und einem Hinweis, wenn die Buchungen heute abweichen; Anlagenverzeichnis nach dem Formular der Kammer, linear). PDF je Auswertung (A4, Kopf und Fuß mit Mandant, Jahr, Seite x von y, Exportzeitpunkt): Einnahmen-Ausgaben-Rechnung mit oder ohne Begründungen, UVA je Zeitraum, Anlagenverzeichnis mit den Abschreibungsplänen im Anhang. Jahresmappe als ZIP `Mandant/Jahr/…` mit Auswertungen, Belegen nach Quartal der Buchung, Ordner „Ohne Buchung“, Belegverzeichnis mit Verweisen und Markierung „ohne Beleg“; wird beim Erstellen gestreamt und vom Browser direkt gespeichert, Grenze 5.000 Belege und 2 GB, 30 Minuten, je Person eine Mappe zugleich; Belege an Vorschlägen und in der Belegprüfung stehen mit ihrem Wartezustand im Verzeichnis. Bei der Übernahme der Fahrtenliste wird sie als PDF zum Beleg ihrer Buchung (Zurücknehmen verwirft es). Lange Abschreibungspläne laufen über mehrere Seiten. Seite „Export“ im Demo-Modus. Offen: degressive und Gebäude-AfA im Verzeichnis (kennt der Fachkern noch nicht), eigenes Feld für die Begründung eines Wirtschaftsguts (bisher die Notiz) |

Erkenntnisse aus S0-1:
- LocalDB lässt sich aus einem ARM64-Prozess nur über die Named Pipe der Instanz ansprechen; `LocalDbConnection.Resolve` erledigt das.
- Aus Excel gelesene Beträge tragen einen Gleitkomma-Rest und werden immer auf Cent gerundet.
- Am Entwicklungsrechner ist zusätzlich eine DevExpress-Paketquelle eingerichtet; `nuget.config` beschränkt dieses Repository auf nuget.org.
- Microsoft.Data.SqlClient 7 enthält die Entra-Anmeldung nicht mehr; ohne das Zusatzpaket `Microsoft.Data.SqlClient.Extensions.Azure` wäre die Anmeldung per Managed Identity erst in Azure gescheitert. Ein Test sichert das ab.
- Identity legt die Passkey-Tabelle nur an, wenn die Schema-Version 3 den Datenbankkontext erreicht. Außerhalb der Webanwendung (Migrator, EF-Werkzeuge, Tests) geschieht das nur über `StandaloneAppDbContext.Create`; Tests sichern ab, dass Anwendung und Migrator dasselbe Modell bauen.
- `dotnet ef migrations remove --no-build` arbeitet mit dem zuletzt gebauten Stand und kann so die falsche Migration entfernen. Vorher immer bauen.
- Wiederherstellungscodes von Identity enthalten einen Bindestrich, der zum Code gehört; bei der Eingabe dürfen nur Leerzeichen entfernt werden.
- Die Sitzung wird alle 30 Minuten aus der Datenbank neu aufgebaut. Dabei ginge die Kennzeichnung „zweiter Faktor vorgelegt“ verloren, wenn sie nicht ausdrücklich übernommen wird; ein Test deckt das ab.
- Entscheidungen zur Anmeldung (28.11.2026): zweiter Faktor ist Pflicht für alle; Sitzung 12 Stunden, mit „Angemeldet bleiben“ 30 Tage; kein Selbstregistrieren, Zugänge legt der Admin an.
- Entscheidungen zur Benutzerverwaltung (29.11.2026): Zugänge werden nie gelöscht, nur deaktiviert. Am eigenen Zugang kann ein Administrator weder das Administratorrecht entziehen noch deaktivieren noch den zweiten Faktor zurücksetzen; verliert der einzige Administrator Handy und Wiederherstellungscodes, hilft nur ein zweiter Administrator. Es sollte deshalb immer zwei Administratoren geben.
- Sitzungen werden alle fünf Minuten gegen die Datenbank geprüft; so lange kann ein deaktivierter Zugang höchstens noch arbeiten. Die Benutzerverwaltung prüft das Administratorrecht bei jeder Anfrage sofort.
- Einladung und „Passwort vergessen“ verwenden denselben Link mit 24 Stunden Gültigkeit; ein abgelaufener Link lässt sich auf der Anmeldeseite selbst erneuern.
- Entscheidungen zu Rechten und Protokoll (29.11.2026): Ohne Zuordnung antwortet die Anwendung wie bei einem Mandanten, den es nicht gibt (404). Änderungen an Mandanten, Zuordnungen und Zugängen gelten als Verwaltung und stehen im Protokoll der Verwaltung; was innerhalb eines Mandanten erfasst wird, sehen nur Zugeordnete. Einträge von Anfragen ohne Sitzung (etwa „Passwort festgelegt“ über den Link) tragen den Urheber „System“.
- Entscheidungen zu Passkeys (29.11.2026): Ein Passkey ersetzt Passwort und Code, weil das Gerät die Person prüfen muss; ohne diese Prüfung wird er abgelehnt. Hinzufügen verlangt das Passwort, damit niemand an einem offenen Rechner einen eigenen Passkey hinterlegt. Die Sperre nach falschen Passwörtern gilt für Passkeys nicht, ein deaktivierter Zugang bleibt gesperrt. Das Zurücksetzen des zweiten Faktors entfernt auch die Passkeys.
- Ein Passkey ist an die Domain gebunden, unter der er angelegt wurde (derzeit `humer-buchhaltung.azurewebsites.net`). Bei einem Umzug auf eine eigene Domain müssen alle Passkeys neu angelegt werden; Passwort und Authenticator-App funktionieren weiter.
- Der Demo-Modus lief zuerst ohne Datenbank; jede Funktion hätte dafür eine zweite Umsetzung im Speicher gebraucht. Seit 29.11.2026 nutzt er die echten Dienste auf einer eigenen Datenbank mit erfundenen Daten, nur die Anmeldung ist ersetzt.
- Die österreichische Ländereinstellung der Browser gruppiert Tausender mit Leerzeichen („1 234,56“). Angezeigt wird wie auf Kontoauszügen und in FinanzOnline: „1.234,56 €“.
- Der Rahmen ist eine Design-Entscheidung von mir ohne Rückfrage (29.11.2026): Navigation links, Mandantenwahl darüber, Jahreswahl und Benutzermenü oben rechts; Akzentfarbe Grün. Das wird beim Prototyp mit der Hauptbenutzerin überprüft.
- Die Laufzeitkennung des App Service lautet ab .NET 11 `dotnet|11` (bis .NET 10 `DOTNETCORE|10.0`).
- GitHub schickt bei OIDC ein Subject mit festen Kennungen für Konto und Repository (`repo:<konto>@<id>/<repo>@<id>:environment:<name>`). Das Vertrauen an der Deployer-Identität muss genau dieses Subject tragen.
- GitHub-Runner fallen nicht unter die SQL-Firewallregel für Azure-Dienste. Der Workflow öffnet die Firewall für seine eigene Adresse und schließt sie danach wieder.
- E-Mails von der Azure-eigenen Absenderdomain (`…azurecomm.net`) werden zugestellt, landen bei großen Anbietern aber leicht im Spam-Ordner. Abhilfe auf Dauer ist eine eigene Absenderdomain mit SPF, DKIM und DMARC; bis dahin müssen Empfänger den Absender einmal als „kein Spam“ markieren.
- Der E-Mail-Dienst nimmt eine Nachricht nur an; ob sie zugestellt wurde, steht erst in seinen Protokollen (`EmailStatusUpdateOperational` im Log-Analytics-Arbeitsbereich). Die Anwendung protokolliert dazu die Vorgangskennung, nie Empfänger oder Inhalt.
- Ohne eingeschaltete Protokollierung am App Service bleiben nur Startmeldungen erhalten; sie ist deshalb in Bicep festgeschrieben.
- Code ist englisch, österreichische Fachbegriffe bleiben deutsch (Entscheidung vom 28.11.2026); Dokumentation und Commits bleiben deutsch.
- Die rechnerische Umsatzsteuer weicht in Einzelfällen um einen Cent vom Beleg ab. Maßgeblich ist der Betrag laut Beleg; die Rechnung dient als Vorschlag und Prüfung.
- Auf GitHub-Runnern antwortet der Metadatendienst für verwaltete Identitäten manchmal mit „nicht berechtigt“ statt gar nicht. Die Anmeldebibliothek bricht dann ab, bevor sie die Azure-CLI-Anmeldung des Workflows versucht, und die Migration scheitert (29.11.2026). Der Workflow legt den Anmeldeweg deshalb mit `AZURE_TOKEN_CREDENTIALS=AzureCliCredential` fest.
- Die Dateiablage im Dateisystem schrieb neue Dateien zuerst unter einem Zwischennamen in denselben Ordner; eine Sicherung konnte diesen Namen in ihrem Plan sehen. Geschrieben wird jetzt in einen eigenen Unterordner. Aufgefallen durch einen sporadisch roten Test.
- Entscheidungen zu Zugängen (29.11.2026, auf Wunsch): (1) Statt eines zweiten Administrators gibt es je Zugang eine zweite E-Mail-Adresse für den Passwort-Link. „Passwort vergessen“ zeigt die hinterlegten Adressen verkürzt und verlangt, die gewünschte vollständig einzutippen. Damit ist an der Zahl der Einträge erkennbar, ob ein Zugang eine zweite Adresse hat; das ist der Preis des Hinweises. Zusammen mit dem Zurücksetzen des zweiten Faktors über den Link heißt das: Jedes der beiden Postfächer öffnet den Zugang. (2) Das Passwort lässt sich angemeldet ändern. (3) Eine Einladung, die nie angenommen wurde, lässt sich zurückziehen – die eine Ausnahme von „Zugänge werden nie gelöscht“. (4) Mindestlänge des Passworts 10 statt 12 Zeichen.
- Nach dem Neustart des Entwicklungsrechners war die LocalDB-Instanz neu angelegt und die Datenbanken nicht mehr eingehängt; die Dateien lagen noch im Benutzerordner und ließen sich mit `CREATE DATABASE … FOR ATTACH` wieder anbinden.
- Entscheidung zum verlorenen Handy (29.11.2026, auf Wunsch): Über den Passwort-Link lässt sich zusammen mit dem Passwort auch der zweite Faktor zurücksetzen, samt Wiederherstellungscodes und Passkeys. Das ist bequem und macht das Postfach zum Schlüssel für den Zugang: Wer die E-Mails einer Person lesen kann, kommt hinein, bei einem Administrator bis zur Verwaltung. Die betroffene Person bekommt eine Nachricht, der Vorgang steht im Protokoll. Davor ging das nur über einen zweiten Administrator.
- Entscheidungen zur Sicherung (29.11.2026), von mir ohne Rückfrage getroffen: Die NAS holt ab, die Anwendung schickt nichts (keine Portfreigabe zu Hause nötig). Verschlüsselt wird in der Anwendung für einen öffentlichen Schlüssel, damit weder die NAS noch ein gestohlener Zugang etwas lesen können. Gesichert wird über die Anwendung und nicht über einen Datenbank-Export von Azure, weil die Datenbank keine Kennwort-Anmeldung zulässt und die Sicherung unabhängig vom Anbieter lesbar sein soll.
- Eine Sicherung passt nur in eine Datenbank mit demselben Stand der Migrationen. Der Stand steht in der Sicherung; zum Wiederherstellen wird der passende Commit ausgecheckt (`docs/SICHERUNG.md`).
- Die Wiederherstellungsprobe von Hand hat einen Fehler gefunden, den kein Test sah: Das Abholprogramm lief mit einer Einstellung, mit der der SQL-Server-Treiber keine Verbindung öffnet. Seither startet ein Test das gebaute Programm als eigenen Prozess.
- Ein Schlüsselobjekt (`RSA`) darf nicht von mehreren Tests gleichzeitig benutzt werden; der Schlüssel entsteht sonst zweimal. Tests halten Schlüssel deshalb als Text und bauen je Verwendung ein eigenes Objekt.

Dieser Plan enthält keine echten Personen- oder Steuerdaten und darf ins Repository. Die Anforderungen mit den Kürzeln (A-01, C-14, N-05 …), die Abnahmebeispiele (T1 …) und die offenen Fragen (F-13 …) stehen in der privaten Datei `ANFORDERUNGEN.privat.md`. „M1“ ist die PV-Firma, „M2“ die Vermittlung, „M3“ die Arbeitnehmerveranlagung.

## 1. Umfang

| Abschnitt | Inhalt | Ergebnis |
|---|---|---|
| **Stufe 0 – Fundament** | Repository, Azure-Infrastruktur, Deployment, Anmeldung mit zweitem Faktor, Mandanten und Stammdaten, Rechte, Änderungsprotokoll, Design-Grundlage, Sicherung auf die NAS | Man kann sich an der Azure-Adresse anmelden, die drei Mandanten sind angelegt, und eine Sicherung lässt sich nachweislich wiederherstellen |
| **Prototyp** | Klickbare Kernbildschirme mit fiktiven Daten in der echten Oberfläche | Abläufe und Aussehen sind mit der Hauptbenutzerin von M1 abgestimmt |
| **Stufe 1 – PV-Firma** | Erfassung, Belege, Scannen am Handy, Anlagen und Abschreibung, Einnahmen-Ausgaben-Rechnung, UVA-Ausfüllhilfe, Eigenverbrauch (Grundform), Export, Übernahme 2026 | Ein Quartal von M1 lässt sich vollständig im System führen und stimmt mit der Excel-Mappe überein |

**Nicht in diesen Stufen:** Belegerkennung, Bank- und Postfachimport, Chat und Prüflauf (Stufe 3), Rechnungen und M2 (Stufe 2), M3 (Stufe 4), Jahreserklärungen und Bescheid-Abgleich (Stufe 5), MCP (Stufe 6). Die Architektur sieht sie vor, gebaut wird nichts auf Vorrat.

Von den 85 Muss-Anforderungen decken Stufe 0 und 1 50 ab; das Scannen am Handy (M-03) ist seit 29.11.2026 eine davon. Die übrigen 35 sind späteren Stufen zugeordnet:

| Stufe | Muss-Anforderungen |
|---|---|
| 2 – Rechnungen und M2 | H-01 bis H-03, H-05 bis H-07, H-10 bis H-14, D-11 |
| 3 – Erkennung, Import, Assistent | D-01 bis D-03, D-10, E-01, E-02, E-04, I-01 bis I-07 |
| 4 – M3 | G-07, G-17 |
| 5 – Jahreserklärungen, Eigenverbrauchs-Assistent | G-03, G-05, G-18, N-04, N-08 |
| 6 – MCP und Kommandozeile | L-05 |

Es gibt keinen fixen Termin. Excel läuft parallel, bis das System ein Quartal fehlerfrei mitgeführt hat.

## 2. Voraussetzungen

| Was | Stand | Zu tun |
|---|---|---|
| .NET SDK 11 | installiert (11.0.100) | – |
| SQL Server LocalDB | vorhanden | für lokale Entwicklung nutzen; auf ARM64 über die Named Pipe |
| Node.js | installiert (v26, ARM64) | – |
| GitHub CLI, Azure CLI | fehlen | empfohlen für Repository und erstes Deployment, nicht zwingend |
| Docker | fehlt | lokal nicht nötig; das Sicherungs-Image baut GitHub Actions |
| GitHub | – | privates Repository `humer-buchhaltung` anlegen; Anmeldung der Workflows an Azure über OIDC wie im stockmanager |
| Azure | Plan `ASP-P0V3-default` in `rg-shared` besteht | neue Ressourcengruppe; Zugriff der Deployment-Identität auf Plan und Key Vault |

Der Entwicklungsrechner ist Windows auf ARM64. Alle gewählten Werkzeuge laufen dort; das wird in Arbeitspaket S0-1 als Erstes bestätigt.

Fachliche Angaben, die Stufe 1 braucht: welche Kostenarten nicht ansetzbar sind (F-35), die Darstellung der Feststellungserklärung (F-44, erst für Stufe 5), Zählpunktnummern (F-13), ein Beispielexport der Bank (F-15, erst für Stufe 3).

## 3. Architektur

### 3.1 Aufbau

```
src/
  HumerBuchhaltung.Domain          Fachkern: Regeln, Berechnungen, Jahresregelwerke. Keine Abhängigkeiten.
  HumerBuchhaltung.Application     Anwendungsfälle, Berechtigungsprüfung, Schnittstellen nach außen
  HumerBuchhaltung.Infrastructure  EF Core, Blob-Ablage, E-Mail, Export (später KI, Postfach)
  HumerBuchhaltung.Api             ASP.NET-Core-Host: API, Anmeldung, liefert die Oberfläche aus
  HumerBuchhaltung.Web             React + TypeScript (Vite)
tests/
  HumerBuchhaltung.Domain.Tests        Rechenregeln gegen Prüfwerte
  HumerBuchhaltung.Api.Tests           API gegen echte Datenbank, Rechte, Mandantentrennung
  e2e/                                 Playwright-Abläufe im Browser
infra/                             Bicep, nach Modulen wie im stockmanager
src/HumerBuchhaltung.Backup         Format der Sicherung: Verschlüsselung und Datenbank-Abzug
tools/HumerBuchhaltung.BackupTool  Abholprogramm für die NAS (Container), prüft und stellt wieder her
.github/workflows/                 pr-build, deploy-infra, deploy-app, backup-image
```

### 3.2 Festlegungen

| Thema | Entscheidung | Grund |
|---|---|---|
| API | Controller je Fachbereich (ASP.NET Core MVC), OpenAPI-Beschreibung aus dem Code; die Oberfläche spricht über einen von Hand geschriebenen TypeScript-Client (`src/api`) | L-01: Website, später MCP und Kommandozeile nutzen dieselbe Schnittstelle; ein Test hält fest, dass jeder Endpunktname in der OpenAPI-Beschreibung steht |
| Anmeldung | ASP.NET Core Identity mit Cookie am selben Host; TOTP und Passkeys; Sperre nach Fehlversuchen; Reset-Mail über Azure Communication Services | keine Token im Browser, bewährte Bausteine |
| Mandantentrennung | Jede Fachtabelle trägt die Mandanten-ID; ein globaler EF-Filter und eine Berechtigungsprüfung je Anfrage; ein Test beweist, dass fremde Daten unerreichbar sind | A-03, A-04, T8 |
| Geldbeträge | `decimal` mit zwei Nachkommastellen, kaufmännische Rundung an festgelegten Stellen (je Position, nicht je Summe) | Summen müssen auf den Cent zu den Excel-Mappen passen |
| Jahresregeln | Regelwerk je Veranlagungsjahr als Code mit Tests (Kennzahlen, Sätze, Grenzen) | Leitprinzip 3; Änderungen sind nachvollziehbar und geprüft |
| Belege | Original unverändert im Blob-Speicher, benannt nach Prüfsumme; Metadaten in der Datenbank; Abruf nur über die API mit Rechteprüfung; Versionierung und Soft Delete am Speicher | C-03, C-06, J-04 |
| Änderungsprotokoll | Nur anfügbare Tabelle, automatisch bei jedem Speichern befüllt (wer, wann, was, vorher/nachher) | A-06 |
| Status | Buchung: Vorschlag → geprüft → gemeldet → festgeschrieben. Zeitraum: offen → gemeldet (gesperrt) | C-05, C-18, G-02 |
| Oberfläche | React 19, TypeScript, Vite, TanStack Router und Query, React Hook Form mit Zod, Tailwind mit Radix-Bausteinen als eigenes kleines Design-System, pdf.js für die Beleganzeige | Abschnitt 5.7 der Anforderungen: ruhig und klar, tastaturbedienbar |
| Export | Excel über ClosedXML, PDF über QuestPDF | Lizenz von QuestPDF für private Nutzung in S0-1 prüfen |
| Datenbank lokal und im Test | LocalDB am Entwicklungsrechner, SQL-Server-Container in GitHub Actions | gleiche Datenbank wie in Azure, keine Abweichungen durch Ersatzdatenbanken |
| Demo-Modus | Startprofil mit fiktiven Mandanten, automatischer Anmeldung und abgeschalteten Außendiensten | Grundlage für Prototyp, Browser-Tests und Vorführung, ohne echte Daten |
| Echte Stammdaten | Kommen aus einer privaten Seed-Datei, die der Admin einmalig hochlädt; sie liegt nie im Repository | B-08 |
| Hintergrundarbeit | In Stufe 0 und 1 nicht nötig; die Warteschlange kommt mit Stufe 3 | nichts auf Vorrat bauen |

### 3.3 Datenmodell für Stufe 0 und 1

| Bereich | Objekte |
|---|---|
| Zugang | Benutzer, Mandantenzuordnung, Änderungsprotokoll |
| Mandant | Mandant, Person, Beteiligung (Anteil, gültig ab), Steuerprofil (USt-Status, Meldezeitraum, Gewinnermittlung, gültig ab), Bankkonto, nicht ansetzbare Kostenart |
| Stammdaten | Geschäftspartner, Standort, technische Anlage, Zählpunkt, Kategorie (mit Zuordnung zu Auswertungszeilen und Kennzahlen je Jahr), Steuerschlüssel (mit UVA-Kennzahlen je Jahr) |
| Belege und Buchungen | Beleg (Datei, Prüfsumme), Buchung (Art, Partner, Beleg-, Leistungs- und Zahlungsdatum, Zahlungsweg, Status, Begründung, Standort/Anlage), Buchungsposition (Kategorie, Netto, Steuerschlüssel, Umsatzsteuer, Privatanteil), Vorlage für wiederkehrende Buchungen |
| Anlagen | Wirtschaftsgut (Anschaffung, Inbetriebnahme, Kosten, Nutzungsdauer, Anfangsbestand), Abschreibung je Jahr |
| Meldungen | Meldezeitraum (Status, gemeldet am, festgehaltene Werte), Erklärung (Art, Jahr, Status, festgehaltene Werte) |
| Nebenrechnungen | Fahrt (Strecke, Zweck, Fahrer, Mitfahrer), Eigenverbrauch je Jahr (Mengen mit Quelle, Preisermittlung, Ergebnis) |

## 4. Stufe 0 – Fundament

Größe: K = klein, M = mittel, G = groß (relativ zueinander).

| Nr. | Arbeitspaket | Inhalt | Anforderungen | Fertig, wenn | Größe |
|---|---|---|---|---|---|
| S0-1 | Grundgerüst | Solution, Web-Projekt, Formatierung und Lint, `global.json`, README, Arbeitsregeln für KI-Werkzeuge (`CLAUDE.md`/`AGENTS.md`), Demo-Modus-Profil; Prüfung, dass alle Bibliotheken .NET 11 und ARM64 unterstützen | 5.1, 5.3 | `dotnet build`, `dotnet test` und der Web-Build laufen lokal durch; leere Seite erscheint | K |
| S0-2 | PR-Build | Workflow: Backend bauen und testen (SQL-Server-Container), Oberfläche bauen, Typprüfung, Lint | 5.1 | Ein Pull Request mit absichtlichem Fehler wird rot | K |
| S0-3 | Infrastruktur | Bicep: App Service im bestehenden Plan, SQL-Server und Datenbank Basic, Storage mit Containern (Versionierung, Soft Delete), Application Insights, E-Mail-Dienst, Key-Vault-Verweise, Managed Identity mit Rollen; Datenbankzugriff über Entra-Identität statt Passwort; Workflows `deploy-infra` und `deploy-app` mit OIDC | 5.1, 5.3, F-31 | Infrastruktur entsteht per Workflow aus dem Nichts; App läuft unter der Azure-Adresse | M |
| S0-4 | Datenbank | EF Core, Migrationen, Ausführung beim Deployment, Geldtyp und Rundung | 5.3 | Migration läuft im Workflow; Rollback einer fehlerhaften Migration ist dokumentiert | K |
| S0-5 | Anmeldung | Login, TOTP einrichten, Passkey hinzufügen, Passwort-Reset per E-Mail, Sperre, Abmelden; Admin legt Benutzer an und lädt sie per E-Mail ein | A-01, A-02 | Anmeldung mit zweitem Faktor funktioniert auf PC und Handy; Reset-Mail kommt an | M |
| S0-6 | Rechte und Protokoll | Mandantenzuordnung, Prüfung je Anfrage, globaler Filter, Admin ohne fachliche Rechte, Änderungsprotokoll | A-03, A-04, A-06, A-09 | T8 besteht als automatischer Test | M |
| S0-7 | Mandanten und Stammdaten | Mandant, Personen, Beteiligungen, Steuerprofil mit Gültigkeit, Bankkonten, Geschäftspartner, Standorte, Anlagen, Zählpunkte, Kategorien; Hochladen der privaten Seed-Datei | B-01 bis B-06, B-08 | Die drei Mandanten stehen mit allen Stammdaten aus Abschnitt 2 der Anforderungen im System | M |
| S0-8 | Design-Grundlage | Farben, Schrift, Abstände, Tabellen-, Formular- und Dialogbausteine, hell und dunkel; Rahmen mit Mandanten- und Jahresumschalter; Handy-Layout | 5.7, A-05 | Bausteinseite zeigt alle Elemente; Rahmen funktioniert auf PC und Handy | M |
| S0-9 | Sicherung | Container für die NAS: holt Datenbankexport und Belege, legt datierte Stände mit Prüfsummenliste ab, verschlüsselt, Staffelung 30 Tage / 12 Monate / Jahresstände; Statusmeldung an die Anwendung; schriftliche Wiederherstellungsanleitung | 5.6 | T10: Stand von der NAS in leere Umgebung eingespielt, Beleg öffnet sich, Prüfsumme stimmt | G |
| S0-10 | Betrieb | Protokollierung ohne Beleginhalte und Steuerkennungen, Zustandsprüfung, Fehlerseiten, Sicherheitskopfzeilen, Begrenzung von Anmeldeversuchen, Prüfung hochgeladener Dateien | 5.3 | Checkliste abgehakt; Application Insights zeigt Anfragen ohne personenbezogene Inhalte | K |

**Abnahme Stufe 0:** Anmeldung mit zweitem Faktor an der Azure-Adresse, T8 und T10 bestanden, Infrastruktur und App vollständig per Workflow ausrollbar.

## 5. Prototyp

Der Prototyp entsteht in der echten Oberfläche auf Basis von S0-8 und läuft im Demo-Modus mit fiktiven Daten. Was gefällt, bleibt als Code erhalten.

| Bildschirm | Was gezeigt wird |
|---|---|
| Start | „Was ist zu tun?“: offene Vorgänge, nächste Frist, Stand des laufenden Quartals |
| Eingang | Liste vorbereiteter Vorgänge, Bestätigen mit einer Taste, mehrere auf einmal |
| Buchung erfassen | Formular mit Partner, Daten, Positionen, optional Begründung und Privatanteil; Hinweis bei nicht ansetzbarer Kostenart |
| Buchungsliste | Listenform wie gewohnt, Filter, Summen, Klick auf Summe zeigt Einzelposten |
| Belegprüfung | Original links, Felder rechts, weiter zum nächsten |
| Anlagen | Verzeichnis und Abschreibungsplan über die Jahre |
| UVA | Kennzahlen in FinanzOnline-Reihenfolge, Ergebnis als Guthaben oder Zahllast, Belegliste |
| Handy | Beleg fotografieren und abschicken, Status sehen |

**Abnahme:** Durchgang mit der Hauptbenutzerin von M1 an drei Aufgaben (Gutschrift bestätigen, Ausgabe mit Beleg erfassen, UVA-Werte ablesen). Beobachtete Stolperstellen werden behoben, bevor Stufe 1 die Fachlogik dahinter baut.

## 6. Stufe 1 – PV-Firma

| Nr. | Arbeitspaket | Inhalt | Anforderungen | Fertig, wenn | Größe |
|---|---|---|---|---|---|
| S1-1 | Regelwerk | Jahresregelwerk 2026 und 2025: Steuerschlüssel (20 %, 10 %, 0 %, Übergang der Steuerschuld bei Strom), Zuordnung zu UVA-Kennzahlen, Kategorien mit Auswertungszeilen, Kilometergeld | Leitprinzip 3, B-06 | Tests belegen jede Zuordnung; Regelwerk 2025 liefert die Werte der Umsatzsteuererklärung 2025 | M |
| S1-2 | Buchungen | Einnahme und Ausgabe erfassen, mehrere Positionen, Leistungs-/Beleg-/Zahlungsdatum, Zahlungsweg (Bank, bar, privat ausgelegt), optionale Begründung, optionaler Privatanteil, Storno mit Bezug, Hinweis bei nicht ansetzbarer Kostenart; Liste mit Filtern und Summen; durchgehend per Tastatur | C-01, C-02, C-05, C-08, C-14 bis C-18 | T15 besteht; eine Ausgabe mit zwei Steuersätzen ist in unter einer Minute erfasst | G |
| S1-3 | Belege | Hochladen (PDF, Foto, mehrere Dateien), Ablage, Anzeige neben der Buchung, Verknüpfen, Dubletten über Prüfsumme und über Partner + Belegnummer, Foto-Upload am Handy | C-03, C-04, C-06, M-01 | Derselbe Beleg zweimal hochgeladen wird erkannt; Buchung ohne Beleg erscheint als offen | M |
| S1-13 | Scannen am Handy | Ein Tipp auf „Scannen“ öffnet die Kamera, erkennt die Kanten des Belegs von selbst, entzerrt und schneidet zu; Ecken lassen sich nachziehen; mehrere Seiten, drehen, ordnen; abgelegt wird ein PDF. Kostenlose Bibliothek, läuft im Browser. Vorab ein Versuch am echten iPhone, sobald S1-1 läuft: Gelingt er nicht gut genug, wird stattdessen eine iPhone-App geplant (M-04) | M-03 | Am iPhone ist ein schräg fotografierter Kassenbon nach einem Tipp gerade, zugeschnitten und lesbar abgelegt; drei Seiten ergeben ein PDF | G |
| S1-4 | Vorlagen | Wiederkehrende Vorgänge als Vorlage mit Erwartung je Monat oder Quartal; „fehlt noch“-Liste | C-07 | Fehlende Monatsabrechnung wird angezeigt; Buchung aus Vorlage braucht nur Betrag und Datum | K |
| S1-5 | Anlagen und Abschreibung | Verzeichnis, Anfangsbestand zum 01.01.2026, lineare Abschreibung mit Halbjahresregel, Plan über alle Jahre, Zugang aus einer Eingangsrechnung, Abgang mit Restbuchwert | F-01 bis F-05 | T2: alle Buchwerte stimmen mit dem bisherigen Verzeichnis überein | M |
| S1-6 | Einnahmen-Ausgaben-Rechnung | Zufluss-Abfluss-Logik nach Zahlungsdatum, Gliederung nach Anlage und Kategorie, Abschreibung, Ergebnis je Beteiligtem | G-04 | Rechenprobe mit den Zahlen 2025 ergibt das bekannte Ergebnis auf den Cent | M |
| S1-7 | UVA | Meldezeitraum, Kennzahlen mit Herleitung, Ergebnis als Guthaben oder Zahllast, Ausfüllhilfe in FinanzOnline-Reihenfolge, „gemeldet“ sperrt den Zeitraum, Nachtrag als Berichtigung mit Differenzanzeige, Fälligkeit | G-01, G-02, G-11, G-12 | T1, T5 und T18 bestehen | G |
| S1-8 | Fahrtenliste | Gespeicherte Strecken, Zweck, Fahrer, Mitfahrer, Jahressatz; Jahressumme wird als Ausgabe übernommen | C-09 | Die Liste 2025 lässt sich nachbilden und ergibt denselben Betrag | K |
| S1-9 | Eigenverbrauch (Grundform) | Mengen mit Quelle, Durchschnittspreis aus von Hand eingegebenen Rechnungssummen, Plausibilitätsprüfung, Buchung in der E/A, Anhang als PDF | N-01, N-02, N-05 (a), N-06, N-09, N-13, N-14 | T13 besteht | M |
| S1-10 | Export | Excel im vertrauten Aufbau (E/A, UVA je Quartal, Anlagenverzeichnis), PDF, Jahresmappe als ZIP mit Belegen | J-01, J-02 | Export neben die bisherige Mappe gelegt: gleiche Gliederung, gleiche Summen | M |
| S1-11 | Übernahme 2026 | Einmaliges, lokal ausgeführtes Werkzeug liest die Quartalsmappen 2026 ein; Vergleich Quartal für Quartal | J-05 | T1: die übernommenen Quartale stimmen mit den Mappen überein; Abweichungen sind einzeln erklärt | M |
| S1-12 | Startseite | Offene Belege, fehlende erwartete Buchungen, nächste Frist, Stand des Quartals | K-01 | Jede Zahl auf der Startseite führt per Klick zur Liste dahinter | K |

**Abnahme Stufe 1:** T1, T2, T5, T13, T15, T18 bestanden. Danach Parallelbetrieb: Ein Quartal wird in Excel und im System geführt; stimmen UVA-Werte und Listen überein, wird das System führend.

## 7. Reihenfolge

```
S0-1 → S0-2 → S0-4 ─┬→ S0-5 → S0-6 → S0-7 ─┐
        S0-3 ───────┘                       ├→ Prototyp → S1-1 → S1-2 → S1-3 → S1-13 → S1-4
        S0-8 ───────────────────────────────┘                     │
        S0-9, S0-10 (parallel, vor echten Daten fertig)           ├→ S1-5 → S1-6 → S1-9
                                                                  ├→ S1-7 → S1-10
                                                                  ├→ S1-8
                                                                  └→ S1-11 → S1-12
```

Zwei feste Regeln: Die Sicherung (S0-9) ist erprobt, bevor echte Daten ins System kommen. Die Fachlogik eines Bildschirms wird erst gebaut, wenn sein Prototyp abgenommen ist.

## 8. Qualität

- **Rechenregeln** werden gegen bekannte Werte getestet: Abschreibungsplan, UVA 2025 und Q3/2026, E/A 2025, Eigenverbrauch 2025, Fahrtenliste 2025. Die Prüfwerte liegen als private Testdaten außerhalb des Repositorys; im Repository stehen gleich aufgebaute fiktive Fälle.
- **Rechte** haben eigene Tests: fremder Mandant, Admin ohne Zuordnung, abgemeldeter Zugriff, direkter Belegabruf.
- **Browser-Tests** decken die drei Abnahme-Aufgaben des Prototyps und den UVA-Ablauf ab und laufen im Demo-Modus.
- **Erledigt** heißt je Arbeitspaket: Tests grün, im Demo-Modus vorführbar, auf Azure ausgerollt, im Handy-Format geprüft, keine echten Daten im Repository.

## 9. Risiken und offene Punkte

| Punkt | Auswirkung | Umgang |
|---|---|---|
| Node.js fehlt lokal | Oberfläche lässt sich nicht bauen | vor S0-1 installieren |
| .NET 11 ist neu | Einzelne Bibliotheken unterstützen es eventuell noch nicht; App-Service-Laufzeit muss verfügbar sein | in S0-1 und S0-3 prüfen; notfalls eigenständige Veröffentlichung |
| Gemeinsamer App-Service-Plan | Last des stockmanager kann die Antwortzeit beeinflussen | Plan bleibt Parameter; bei Bedarf eigener Plan |
| SQL Basic | wenig Leistung bei großen Auswertungen | Datenmenge ist klein; Auswertungen in der Anwendung rechnen und messen |
| Prozessortyp der NAS | geklärt: Synology DS916+ mit Intel-Prozessor, DSM 7.2 mit Container Manager; das Abbild passt | Abbild wird weiterhin für x86 und ARM gebaut |
| Verschlüsselung der Sicherung | Ohne Schlüssel ist sie wertlos | Schlüssel zusätzlich außerhalb der NAS hinterlegen; Wiederherstellung mit Schlüssel proben |
| Fachliche Antworten fehlen (F-35, F-13) | Liste nicht ansetzbarer Kostenarten und Zählpunkte bleiben vorläufig | als pflegbare Stammdaten gebaut, später befüllbar |
| Excel-Mappen sind uneinheitlich | Übernahme 2026 braucht Handarbeit | Werkzeug zeigt jede nicht zuordenbare Zeile zur Entscheidung |
| Scannen im Browser gelingt am iPhone nicht gut genug | Eine eigene iPhone-App wird nötig | Früher Versuch am echten Gerät, bevor S1-3 und S1-13 gebaut werden; die Ablage nimmt ein PDF aus jeder Quelle an |
| Erkennungsqualität bei Fotos ist ungemessen | Erwartung „erkennt praktisch alles“ könnte bei Kassenbons nicht halten | Vor Stufe 3 mit zehn bis zwanzig echten Belegen messen; die Belegprüfung bleibt in jedem Fall |

## 10. Nächste Schritte

1. Plan abstimmen und Node.js installieren.
2. GitHub-Repository anlegen, OIDC-Zugang und Ressourcengruppe einrichten.
3. S0-1 bis S0-4 umsetzen, bis eine leere Anwendung per Workflow auf Azure läuft.
4. S0-5 bis S0-8, parallel S0-9.
5. Prototyp bauen und mit der Hauptbenutzerin durchgehen.
