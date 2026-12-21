# Ausgangsrechnungen und Vermittlungsfälle (Stufe 2)

Stand 1.12.2026, nach der Durchsicht ergänzt. Diese Beschreibung ist für alle, die die Oberfläche dazu bauen: Sie sagt, wie es abläuft, welche Regeln der Server prüft, welche Endpunkte es gibt und was die Bildschirme zeigen müssen. Den Code muss dafür niemand lesen.

## Änderungen nach der Durchsicht

Neue oder geänderte Formen (alle neuen Felder sind optional; was bisher ging, geht weiter):

| Wo | Was ist neu | Was die Seite tut |
|---|---|---|
| `RechnungView` | `nachtragIn` (Text, z. B. „3. Quartal 2026“): die Buchung der Rechnung zählt in einem gemeldeten Zeitraum, ist aber in keiner seiner Meldungen enthalten – ein Unterschied zur Meldung, bis eine Berichtigung sie enthält | ruhiger Hinweis „Nachtrag für … – auf der Seite UVA berichtigen“ |
| `RechnungView` | `zahlungUebertragbar` (Entwurf einer Korrektur): die stornierte Rechnung war bezahlt, das Geld wurde nicht zurückgezahlt | beim Ausstellen die Wahl „Zahlung auf diese Rechnung übertragen“ anbieten |
| `RechnungView.zahlungZuruecknehmbar` | gilt für jede bestätigte Zahlung, solange das Jahr ihrer Buchung nicht abgeschlossen ist – auch in einem gemeldeten Zeitraum (`docs/AENDERN-STATT-STORNO.md`) | Knopf „Zahlung zurücknehmen“ danach zeigen |
| `AusstellenEingabe` | `grenzeBestaetigt` (Kleinunternehmergrenze samt Toleranz überschritten, trotzdem ohne Umsatzsteuer) und `zahlungUebertragen` | Bestätigungsdialog mit dem Text der Meldung; Häkchen bei der Korrektur |
| `pflichtangaben` | neue Codes `KleinunternehmerNaehertSich`, `KleinunternehmerGrenzeUeberschritten` (Hinweise), `KleinunternehmerToleranzUeberschritten`, `KleinunternehmerVorjahr` (blockierend, bestätigbar; Feld `grenzeBestaetigt`) | wie alle Meldungen mit ihrem `text` zeigen |
| `RechnungUebernahmeEingabe` | `nummerBestaetigt`; `buchungId` (eine schon gebuchte Einnahme übernehmen statt neu zu buchen) | erste Anfrage ohne Bestätigung; kommt 400 mit `erwarteteNummer`, einmal fragen und mit `nummerBestaetigt: true` wiederholen |
| neu | `DELETE …/rechnungen/{id}/uebernahme?version=` | übernommene Rechnung zurücknehmen (Vertipper) |
| `StornoErgebnis` | `rueckzahlungOffen`: die stornierte Rechnung war bezahlt | Text siehe „Was die Bildschirme zeigen müssen“ |
| `GutschriftVerweis` (am Vermittlungsfall) | `storniert`: die Gutschrift wurde storniert und rechnet nichts mehr ab; der Fall ist wieder offen | Hinweis „Gutschrift storniert – Fall wieder offen“ |
| `SteuerschluesselInfo` (`GET /api/regelwerke`) | `nurFuerUmsatzsteuer`: „KU“ nur für einen Mandanten, der am Tag der Leistung Kleinunternehmer ist | in den Auswahlen nur dann anbieten |
| Zahlung | „bezahlt am“ darf vor dem Rechnungsdatum liegen (Zahlung auf den Auftrag) | ruhiger Hinweis, wenn `bezahltAm` < `rechnungsdatum` |
| Zahlungserinnerung | ohne `rechnungIds` nur die **überfälligen** Rechnungen des Kunden | einzelne noch nicht fällige nur ausdrücklich gewählt |
| Steuerstatus | zählt jetzt der Tag der Leistung (`leistungBis`, sonst Rechnungsdatum), nicht das Rechnungsdatum | – |

**Namen zum Verdrahten** – was eine Seite für die Durchsicht senden oder lesen muss (Pfade unter `/api/mandanten/{mandantId}`):

| Feld | Wo | Bedeutung | Beispiel |
|---|---|---|---|
| `nachtragIn` | liest: `RechnungView` (jede Antwort mit einer Rechnung) | gemeldeter Zeitraum, in dem die Buchung der Rechnung zählt, ohne in seiner Meldung enthalten zu sein; sonst `null` | `"nachtragIn": "3. Quartal 2026"` |
| `zahlungUebertragbar` | liest: `RechnungView` eines Korrekturentwurfs | die stornierte Rechnung war bezahlt, ihr Geld kann auf diese übergehen | `"zahlungUebertragbar": true` |
| `zahlungUebertragen` | sendet: `POST …/rechnungen/{id}/ausstellen` | Zahlung der stornierten Rechnung übernehmen (nur gleicher Bruttobetrag; sonst 400 im Feld `zahlungUebertragen`) | `{ "zahlungUebertragen": true, "version": 3 }` |
| `rueckzahlungOffen` | liest: Antwort von `POST …/rechnungen/{id}/storno` (`StornoErgebnis`) | die stornierte Rechnung war bezahlt: zurückzahlen oder übertragen | `{ "stornorechnung": {…}, "original": {…}, "korrektur": {…}, "rueckzahlungOffen": true }` |
| `rueckzahlungMoeglich` | liest: `RechnungView` einer Stornorechnung | „bezahlt am“ bestätigt hier die Rückzahlung; `false`, wenn nichts zurückzuzahlen ist oder es schon bestätigt/übertragen ist | `"rueckzahlungMoeglich": true` |
| `grenzeBestaetigt` | sendet: `POST …/rechnungen/{id}/ausstellen` | trotz überschrittener Kleinunternehmergrenze ohne Umsatzsteuer ausstellen; ohne kommt 400 mit `pflichtangaben` (Feld `grenzeBestaetigt`, `blockiert: true`) | `{ "grenzeBestaetigt": true, "version": 3 }` |
| `pflichtangaben[].code` der Grenze | liest: Entwurf, `POST …/rechnungen/vorschau`, 400 beim Ausstellen | `KleinunternehmerNaehertSich`, `KleinunternehmerGrenzeUeberschritten` (Hinweise), `KleinunternehmerToleranzUeberschritten`, `KleinunternehmerVorjahr` (blockierend, mit `grenzeBestaetigt` bestätigbar); Feld jeweils `grenzeBestaetigt` | `{ "code": "KleinunternehmerToleranzUeberschritten", "field": "grenzeBestaetigt", "blockiert": true, "text": "…" }` |
| `nummerBestaetigt` | sendet: `POST …/rechnungen/uebernahme` | Nummer stimmt, obwohl sie nicht die nächste des Jahres ist | `{ "nummer": "2026-071", …, "nummerBestaetigt": true }` |
| `erwarteteNummer` | liest: 400 von `POST …/rechnungen/uebernahme` (Erweiterung neben `errors.nummer`) | die Nummer, die als nächste zu erwarten wäre; einmal fragen, dann mit `nummerBestaetigt` wiederholen | `{ "errors": { "nummer": ["…"] }, "erwarteteNummer": "2026-001" }` |
| `buchungId` | sendet: `POST …/rechnungen/uebernahme` | schon gebuchte Einnahme übernehmen statt neu buchen. Auswahl: aus `GET …/buchungen?jahr=` (Jahr des Rechnungsdatums) die Einnahmen dieses Kunden, bestätigt (`Geprueft`/`Gemeldet`), kein Storno, nicht storniert, ohne `rechnung` und `jahresuebernahme`, gleicher Bruttobetrag (einen eigenen Endpunkt dafür gibt es nicht); der Server prüft beim Übernehmen dasselbe (400 im Feld `buchungId`) | `{ …, "buchungId": "0193…" }` |
| Rücknahme der Übernahme | sendet: `DELETE …/rechnungen/{id}/uebernahme?version=` | irrtümlich übernommene Rechnung zurücknehmen; 409 „Nicht mehr zurückzunehmen“, wenn danach schon ausgestellt wurde oder die Buchung gemeldet/festgeschrieben ist | `DELETE …/rechnungen/0193…/uebernahme?version=2` |
| `SteuerschluesselNurFuerStatus` | liest: 400 von `POST`/`PUT …/buchungen` (Feld `positionen.{i}.steuerschluessel`); auf Rechnungen als `PositionSteuerschluessel` in `pflichtangaben` | „KU“ bei einem Mandanten, der am Tag der Leistung kein Kleinunternehmer ist; die Auswahl filtert vorher über `nurFuerUmsatzsteuer` in `GET /api/regelwerke` | `{ "errors": { "positionen.0.steuerschluessel": ["…"] } }` |

**Für die Bildschirme ergänzt** (nach der Zusammenführung mit den Seiten):

| Feld oder Pfad | Wo | Bedeutung | Beispiel |
|---|---|---|---|
| `rechnungsdatum`, `faelligAm` | sendet: `POST`/`PUT …/rechnungen` und `POST …/rechnungen/vorschau` (`RechnungEingabe`); liest: Entwurf | am Entwurf gespeichert; Entwurf und Vorschau gelten für diesen Tag (`?datum=` geht vor), Ausstellen nimmt sie, wenn es keine anderen bekommt; `faelligAm` vor `rechnungsdatum` → 400 | `{ …, "rechnungsdatum": "2026-12-10", "faelligAm": "2026-12-31" }` |
| `hatPdf` | liest: `RechnungView` | es gibt ein PDF zu zeigen (eigenes, oder bei einer übernommenen Rechnung eines, das später zu ihrer Buchung gelegt wurde) | `"hatPdf": true` |
| `rechnung`, `jahresuebernahme` | liest: `GET …/belege/{id}` und `GET …/belege?buchungId=` | der Beleg ist das PDF dieser Rechnung (oder der Anhang dieser Jahresübernahme) und bleibt bei der Buchung: kein „Lösen“, kein „Verwerfen“ | `"rechnung": { "id": "0193…", "nummer": "2026-001", "stornorechnung": false }` |
| `ohneEntwurf` | sendet: `GET …/vermittlungsfaelle?ohneEntwurf=true` | nur Fälle, die kein Entwurf nennt (welcher, sagt sonst `entwuerfe` am Fall) | `…/vermittlungsfaelle?status=AuftragErteilt&ohneEntwurf=true` |
| `GET …/vermittlungsfaelle/summen` | liest | Anzahl und Provision je Stand für die Zahlen über der Liste | `{ "beraten": { "anzahl": 1, "provision": 0 }, "auftragErteilt": { "anzahl": 2, "provision": 700 }, "abgerechnet": {…}, "bezahlt": {…} }` |

Im PDF stehen Satz und „%“ mit geschütztem Leerzeichen („Provision 2,5 %“ bricht nicht vor „%“).

**Zweite Runde für die Bildschirme** (nach der Durchsicht der Seiten):

| Feld oder Pfad | Wo | Bedeutung | Beispiel |
|---|---|---|---|
| `zahlungUebertragenAuf` | liest: `RechnungView` einer Stornorechnung | sie wurde beglichen, indem die Zahlung des Originals auf diese Korrektur überging; kein Geld zurückgezahlt – statt „zurückgezahlt am“ „Zahlung auf … übertragen“ zeigen | `"zahlungUebertragenAuf": { "id": "0193…", "art": "Rechnung", "nummer": "2027-002", "rechnungsdatum": "2027-01-10" }` |
| `zahlungUebertragenVon` | liest: `RechnungView` einer Korrektur | die stornierte Rechnung, deren Zahlung sie übernahm | `"zahlungUebertragenVon": { "nummer": "2026-001", … }` |
| `zahlungRuecknahme` | liest: `RechnungView` einer bezahlten Rechnung (sonst `null`) | ob und warum die Zahlung zurückgenommen werden kann: `Moeglich` (Jahr offen, auch wenn der Zeitraum gemeldet ist), `Festgeschrieben` (Jahr abgeschlossen). `BisZurBerichtigung` und `Gemeldet` werden nicht mehr geschickt; die Werte bleiben, damit ältere Seiten weiter laufen | `"zahlungRuecknahme": "Moeglich"` |
| `positionen[].provisionUeberschrieben` | liest: `RechnungView` (Entwurf, Vorschau, ausgestellt) | Provisionszeile, deren Betrag nicht Auftragssumme × Satz ist (von Hand festgesetzt oder Angabe fehlt): keine Gleichung zeigen. Das PDF schreibt dann „Auftrag … · Auftragssumme … · Provision laut Vereinbarung“ ohne Satz | `"provisionUeberschrieben": true` |
| `faelligAmVorschlag` | liest: Entwurf und `POST …/rechnungen/vorschau` | Fälligkeit, die das Ausstellen nähme: gespeichertes `faelligAm`, sonst Tag des Entwurfs (`?datum=`, gespeichertes `rechnungsdatum`, heute) + Zahlungsziel. Das Formular rechnet nichts | `"faelligAmVorschlag": "2026-12-29"` |
| `anzahlUeberfaellig` | liest: `GET …/rechnungen/offen` | wie viele der offenen Rechnungen überfällig sind (neben `summeUeberfaellig`) | `"anzahlUeberfaellig": 1` |
| `abrechenbar` | liest: `VermittlungsfallView` | der Fall kann jetzt auf eine Rechnung (Auftrag mit Provision und Auftraggeber, nichts rechnet ihn ab; eine stornierte Gutschrift zählt nicht). Er wartet auf „Abrechnen“, wenn außerdem `entwuerfe` leer ist – so zählt die Startseite | `"abrechenbar": true` |
| `GET …/vermittlungsfaelle/gutschriften?auftraggeberId=` | liest | jetzt `{ kandidaten, weitere }`: höchstens 100, neueste zuerst in fester Reihenfolge; `weitere: true`, wenn es ältere gibt („weitere über die Buchungsliste“). `gutschriftenQuery` in `api/vermittlungsfaelle.ts` liefert weiter die Liste, `gutschriftenAntwortQuery` das Ganze | `{ "kandidaten": [ … ], "weitere": false }` |
| `GET …/vermittlungsfaelle/vorhanden` | liest | ob der Mandant überhaupt Fälle hat, für das Menü statt aller Fälle; nichts von einem Fall reist mit | `{ "vorhanden": true }` |
| `ohneVorsteuerabzug` | liest: `POST …/buchungen/einordnung` | an diesen Daten zieht der Mandant keine Vorsteuer ab (Kleinunternehmer oder kein Unternehmer am Zahlungstag, sonst Leistungs-, sonst Belegdatum): eine Ausgabe zählt mit Umsatzsteuer. Dieselbe Regel wie Einnahmen-Ausgaben-Rechnung und UVA; ersetzt `ohneVorsteuerabzugAm` im Browser | `"ohneVorsteuerabzug": true` |
| `gsvg`, `naechsterSchritt: "Sozialversicherung"` | liest: `GET …/offene-punkte?jahr=` | Zähler der Ausnahme von der Pflichtversicherung (siehe unten), nur mit einem Ausnahmezeitraum im Jahr; der nächste Schritt, wenn eine Grenze überschritten ist (vor überfälligen Rechnungen) oder nahe kommt (nach den Entwürfen) | `"gsvg": { "stufe": "NaehertSich", … }` |
| `…/gsvg-ausnahmen` | Stammdaten wie die Steuerprofile: `GET`, `POST`, `PUT /{id}`, `DELETE /{id}` | Zeiträume der Ausnahme: `von` (Pflicht), `bis` (leer = läuft), `note`; `bis` vor `von` → 400 | `{ "von": "2026-09-01", "bis": null, "note": null }` |
| `GET …/gsvg-ausnahmen/stand?jahr=` | liest | Zähler: `ausgenommen`, `ausgenommenAb`/`ausgenommenBis`, `einkuenfte` und `umsatz` je `{ betrag, grenze, warngrenze, bisZurGrenze, stufe }`, `stufe` (die schlechtere), `hinweis` (Satz, was zu tun ist), `umfang` (nur dieser Mandant), `vorlaeufig`; ohne Ausnahme im Jahr nur `ausgenommen: false`; 422 ohne Regelwerk | `{ "ausgenommen": true, "stufe": "Ueberschritten", "hinweis": "Die Einkünfte von … liegen über der Grenze: …" }` |

**Nach der ersten echten Rechnung** (Dezember 2026):

| Feld oder Pfad | Wo | Bedeutung | Beispiel |
|---|---|---|---|
| `auftragsangabenDrucken` | sendet: `POST`/`PUT …/rechnungen` und `POST …/rechnungen/vorschau` (`RechnungEingabe`, fehlt es: `true`); liest: `RechnungView` | ob das PDF unter einer Provisionszeile die Zeile „Auftrag … · Auftragssumme … · Provision …“ druckt. Gespeichert am Entwurf und mit dem Ausstellen festgeschrieben; die Stornorechnung und der Korrekturentwurf übernehmen die Wahl. Ohne die Zeile bleiben die Angaben trotzdem an der Position und im Text der Buchung („Vermittlungsprovision <Projekt>, Auftrag <Nummer>“) | `{ …, "auftragsangabenDrucken": false }` |
| `GET …/rechnungen/{id}/vorschau-pdf?datum=` | liest | das PDF, das der Entwurf beim Ausstellen an diesem Tag bekäme (ohne `datum`: sein gespeichertes Rechnungsdatum, sonst heute), mit der Nummer `naechsteNummer` und quer über jeder Seite hellgrau „Vorschau“. Speichert nichts, bucht nichts, vergibt keine Nummer, schreibt nichts ins Änderungsprotokoll; inline, Dateiname „Vorschau Rechnung 2026-001.pdf“, nicht zwischengespeichert. 404 für alles außer einem Entwurf (wie `/pdf`); 400 mit `errors` und `pflichtangaben`, solange etwas Blockierendes fehlt (wie beim Ausstellen), und 400 im Feld `rechnungsdatum` für einen Tag in der Zukunft oder vor der letzten Rechnung des Jahres. Die Kleinunternehmergrenze hält die Vorschau nicht auf – sie bestätigt man erst beim Ausstellen | `GET …/rechnungen/0193…/vorschau-pdf?datum=2026-12-15` |

Das PDF (nur neu erzeugte; gespeicherte bleiben, wie sie sind): Der Zahlungshinweis „Bitte überweisen Sie …“ steht ganz unten, nach Text und Schlusstext (bei der Stornorechnung nach ihrem Satz zur Verrechnung). Über der Anschrift des Empfängers steht keine Absenderzeile mehr – der Briefkopf nennt den Aussteller schon (auch in der Zahlungserinnerung). Im Briefkopf steht jede Angabe auf einer eigenen Zeile: Straße, „PLZ Ort“, „Österreich“, Telefon, E-Mail. Auch die Anschrift des Empfängers nennt das Land immer auf einer eigenen Zeile, auch „Österreich“. Der Zahlungshinweis nennt als Verwendungszweck nur die Nummer („2026-001“, ohne das Wort „Rechnung“). Die Fußzeile nennt Name mit Rechtsform, Anschrift und – wenn es eine gibt – die UID; Steuernummer und Finanzamt stehen nicht mehr dort, weil eine österreichische Rechnung sie nicht braucht (§ 11 UStG 1994 verlangt die UID des Ausstellers, soweit er eine hat, nicht die Steuernummer).

Vermittlungsfälle: Das Formular bietet den Stand „Beraten“ nicht mehr an – ein Fall ohne Auftrag hat keinen Betrag und lässt sich nicht abrechnen. Ein neuer Fall ist immer ein erteilter Auftrag (`stand: "AuftragErteilt"`) mit Auftraggeber und Provision. Die API nimmt `Beraten` weiter an, und ein älterer Fall in diesem Stand bleibt sichtbar (Kachel und Filter „Beraten“ erscheinen nur, wenn es einen gibt); mit Auftraggeber und Provision gespeichert, ist er ein Auftrag.

**Einmalige Datenkorrektur** (Migration `RemoveMistakenlyIssuedRechnung`, Entscheidung des Inhabers am 21.12.2026): Die allererste in der Anwendung ausgestellte Rechnung war ein Irrtum und wurde nie verschickt. Sie wird als Ganzes aus der Datenbank entfernt – Rechnung mit Positionen, ihre Einnahme-Buchung, der Eintrag ihres PDFs unter den Belegen; ihr Vermittlungsfall ist wieder abrechenbar –, damit die erste verschickte Rechnung ihre Nummer bekommt. Das ist keine Funktion der Anwendung und kein Weg für später: Eine ausgestellte Rechnung bleibt und wird mit einer Stornorechnung aufgehoben. Die Anweisung (`MistakenlyIssuedRechnung.RemoveSql`) wirkt nur, wenn alles ist wie am Tag der Entscheidung (ausgestellt unter der erwarteten Nummer, unbezahlt, nie erinnert, letzte Nummer des Jahres, nichts storniert oder korrigiert sie, Buchung weder bezahlt noch gemeldet, Jahr offen, nichts sonst verweist auf Buchung oder PDF), sonst ändert sie nichts; sie läuft ganz oder gar nicht und lässt ein Ausrollen nie scheitern. In jeder anderen Datenbank gibt es die Rechnung nicht. Die Datei des PDFs bleibt ungenutzt im Dokumentenspeicher, das Änderungsprotokoll behält alle Einträge.

Startseite: Die Kleinunternehmerzahlen werden nur noch für einen Kleinunternehmer gerechnet (das Steuerprofil wird zuerst gelesen), die Entwürfe gezählt statt geladen.

Außerdem: Die Buchung einer Provisionszeile heißt in den Büchern „Vermittlungsprovision <Projekt>, Auftrag <Nummer>“ – Name und Ort des Endkunden stehen nur auf der Rechnung und ihrem PDF. Stornorechnung-PDF und Zahlungserinnerung drucken die Angaben des Ausstellers so, wie sie **heute** in den Stammdaten stehen (das Rechnungs-PDF selbst bleibt, wie es ausgestellt wurde).

Gebaut für zwei Mandanten:

- **Vermittlung (Mandant 2):** Einzelunternehmen, das PV-Anlagen vermittelt. Der Anlagenbauer zahlt eine Provision auf die Auftragssumme. **Kleinunternehmer:** Rechnungen ohne Umsatzsteuer, mit Hinweis auf die Befreiung, keine UVA. Die Provision kommt aufs private Konto; bezahlt wird deshalb von Hand bestätigt. Die Rechnung wird als PDF heruntergeladen und selbst verschickt. Die erste Rechnung wurde außerhalb der Anwendung geschrieben und wird übernommen.
- **PV-Firma (Mandant 1):** Regelbesteuerung, Rechnungen mit 20 % oder 10 %, Nummern „Jahr direkt gefolgt von der Nummer“ (202701).

Im Demo-Modus stehen dafür „Bernd Beispiel Vermittlung“ (Kleinunternehmer ab 1.9.2026) und „Sonnenstrom Muster GesbR“.

Alles unter `/api/mandanten/{mandantId}/…`; jede Anfrage braucht wie überall eine Sitzung mit zweitem Faktor und die Zuordnung zum Mandanten (sonst 404), ändernde Anfragen den Kopf `X-HB-Client`.

## Ablauf

1. **Vermittlungsfall anlegen:** Projekt, Endkunde (Name, Ort), Notiz – in der Oberfläche gleich mit dem Auftrag (Schritt 2). Den Stand `beraten` (ein Fall noch ohne Auftrag) kennt nur noch die API.
2. **Auftrag erteilt:** Auftraggeber (der Anlagenbauer als Geschäftspartner), Auftragsnummer, Auftragsdatum, Auftragssumme netto, Provisionssatz in %. Die Provision rechnet der Server (Auftragssumme × Satz, einmal auf den Cent gerundet). Ein anderer Betrag kann festgesetzt werden; er ist dann als „von Hand“ markiert.
3. **Rechnungsentwurf:** Kunde, Leistungszeitraum, Betreff, Positionen. Eine Position mit Vermittlungsfall übernimmt Provision, Auftragsnummer, Auftragssumme und Satz aus dem Fall; mehrere Fälle desselben Auftraggebers kommen auf eine Rechnung, je Fall eine Position. Freie Positionen haben Menge, Einheit und Einzelpreis. Der Entwurf hat keine Nummer und lässt sich ändern und löschen; Rechnungsdatum und Fälligkeit können schon mit ihm gespeichert werden. Zum Entwurf liefert der Server, was vor dem Ausstellen noch fehlt (`pflichtangaben`), die Nummer, die er an seinem Rechnungsdatum (ohne: heute) bekäme (`naechsteNummer`), und die Beträge, wie sie an diesem Tag wären.
4. **Ausstellen:** Eine Person bestätigt. In einem Schritt: nächste Nummer des Jahres, Rechnungsdatum (Vorgabe heute), Fälligkeit (Vorgabe Rechnungsdatum + Zahlungsziel), Einnahme-Buchung (unbezahlt), PDF als Beleg dieser Buchung, die Fälle werden „abgerechnet“. Danach ändert sich an der Rechnung nichts mehr.
5. **Bezahlt:** „Bezahlt am“ und Zahlungsweg (Bank oder bar) werden bestätigt; der Tag kommt in die Buchung, damit die Einnahmen-Ausgaben-Rechnung ihn nach dem Zufluss zählt und die UVA (Mandant 1) nach der Versteuerungsart. Die Fälle werden „bezahlt“. „Bezahlt am“ darf vor dem Rechnungsdatum liegen (Zahlung auf den Auftrag). Liegt der Tag in einem schon gemeldeten Zeitraum (Istbesteuerung), zählt die Zahlung dort wie jede Buchung: Die UVA-Seite zeigt den Unterschied zur Meldung, eine Berichtigung meldet ihn. Zurücknehmen geht, solange das Jahr der Buchung nicht abgeschlossen ist – auch an einer gemeldeten Buchung (`docs/AENDERN-STATT-STORNO.md`).
6. **Korrigieren:** Stornorechnung mit eigener Nummer aus demselben Nummernkreis, mit den negierten Beträgen und Verweis auf die Rechnung; die Rechnung bleibt und heißt „storniert“, ihre Fälle sind wieder frei. Mit „Korrektur“ entsteht zugleich ein neuer Entwurf mit den Angaben der Rechnung. Das ist die eine Stelle, an der im laufenden Betrieb storniert wird: Eine ausgestellte Rechnung ist beim Kunden, deshalb bleibt sie und wird mit einer Stornorechnung aufgehoben. Gewöhnliche Buchungen werden stattdessen geändert oder gelöscht, solange ihr Jahr offen ist (`docs/AENDERN-STATT-STORNO.md`).
7. **Zahlungserinnerung:** Für die überfälligen Rechnungen eines Kunden (oder die ausdrücklich gewählten offenen) ein ruhiges PDF; der Tag wird bei jeder Rechnung vermerkt. Keine Mahngebühren, kein Versand.

Außerdem:

- **Übernahme** einer Rechnung, die außerhalb geschrieben wurde: Nummer wie gedruckt, Datum, Leistungszeitraum, Kunde, Positionen (oder eine Betragszeile), optional bezahlt am, optional ihr PDF. Sie wird eine ausgestellte (oder bezahlte) Rechnung mit Kennzeichen „übernommen“ und bucht wie eine ausgestellte. Ist die Einnahme schon gebucht (Mandant 1: aus der Übernahme der Quartalsmappen), wird diese Buchung mit `buchungId` übernommen statt eine zweite anzulegen: bestätigte Einnahme dieses Kunden, kein Storno, nicht storniert, zu keiner anderen Rechnung oder Jahresübernahme gehörig, gleicher Bruttobetrag; ihr Zahlungstag gilt. Ist die Nummer nicht die nächste des Jahres, fragt der Server einmal nach (`erwarteteNummer`). Eine irrtümlich übernommene Rechnung lässt sich zurücknehmen, solange im Jahr keine Rechnung nach ihr ausgestellt wurde und ihre Buchung weder gemeldet noch festgeschrieben ist: die eigene Buchung geht mit, eine übernommene Buchung bleibt, das PDF wartet wieder in der Belegprüfung, das Änderungsprotokoll behält alles.
- **Gutschrift des Anlagenbauers** statt eigener Rechnung: Eine bestätigte Einnahme-Buchung aus dem Eingang (Gutschrift vom Auftraggeber) wird einem oder mehreren Fällen zugeordnet; die Fälle sind dann „abgerechnet“ und „bezahlt“, sobald diese Buchung bezahlt ist. Lösen geht jederzeit.

## Zustände

**Rechnung** (`status`): `Entwurf` → `Ausgestellt` → `Bezahlt`; `Storniert` nur über eine Stornorechnung (von `Ausgestellt` oder `Bezahlt`). Art (`art`): `Rechnung` oder `Stornorechnung`. Eine Stornorechnung ist `Ausgestellt`; `Bezahlt` heißt bei ihr: das Geld einer bezahlten Rechnung wurde zurückgezahlt (nur möglich, wenn die Rechnung bezahlt war).

**Vermittlungsfall** (`status`): `Beraten` → `AuftragErteilt` (beides setzt eine Person über `stand`) → `Abgerechnet` → `Bezahlt` (folgen der Rechnung oder der Gutschrift, nie von Hand). Ein abgerechneter Fall ändert nur noch seine Notiz und wird nicht gelöscht; eine Stornorechnung macht ihn wieder `AuftragErteilt`.

## Regeln

### Nummern

- Je Mandant und Jahr fortlaufend ohne Lücke; vergeben erst beim Ausstellen, in derselben Transaktion, die die Rechnung festschreibt. Zwei gleichzeitige Ausstellungen bekommen aufeinanderfolgende Nummern (die Datenbank hält Nummer und laufende Nummer eindeutig; der Server wiederholt den zweiten Versuch).
- Muster in den Einstellungen: `{Jahr}` und `{Nummer}` je genau einmal, dazwischen Buchstaben und `- / . _` und Leerzeichen, keine Ziffern; Mindeststellen 1–6. Vorgabe `{Jahr}-{Nummer}` mit 3 Stellen → `2027-001`; `{Jahr}{Nummer}` mit 2 Stellen → `202701`. Ein geändertes Muster gilt für die nächsten Nummern; die laufende Nummer läuft im Jahr weiter.
- Das Rechnungsdatum liegt nicht in der Zukunft und nicht vor dem der zuletzt in der Anwendung ausgestellten Rechnung des Jahres (Nummern folgen den Tagen). Das Jahr des Rechnungsdatums ist das Jahr der Nummer.
- Übernommene Rechnung: Passt ihre Nummer zum Muster, belegt sie ihre laufende Nummer, und es geht mit der höchsten des Jahres + 1 weiter (eine Lücke davor ist dann die der alten Rechnungen). Passt sie nicht (`R-17/2026`), wird sie als Text gespeichert und bewegt den Zähler nicht. Eine Nummer gibt es je Mandant nur einmal.

### Was vor dem Ausstellen da sein muss (§ 11 UStG)

Geprüft gegen das Rechnungsdatum; jede Meldung hat `code`, `field`, `blockiert` und einen Satz (`text`), der sagt, wo man es einträgt:

| Code | blockiert | Woher |
|---|---|---|
| `KeinRegelwerk` | ja | Jahr des Rechnungsdatums hat kein Regelwerk |
| `KleinunternehmerOhneRegel` | ja | Kleinunternehmer-Rechnung mit Datum 2024: Die Kleinunternehmerregelung bis 2024 bildet die Anwendung nicht ab |
| `KeinSteuerprofil`, `KeinUnternehmer` | ja | Stammdaten → Steuerprofil |
| `AusstellerName`, `AusstellerAnschrift` | ja | Stammdaten → Mandant (Name laut Finanzamt, Straße, PLZ, Ort) |
| `AusstellerUid` | ja, nur bei Regelbesteuerung | Stammdaten → Mandant |
| `Bankkonto` | ja | Stammdaten → Rechnungen (Bankkonto für den Zahlungshinweis) |
| `Empfaenger` | ja | Kunde wählen |
| `EmpfaengerAnschrift` | ja; Hinweis bei Kleinunternehmer und bis 400 € brutto | Geschäftspartner |
| `EmpfaengerUid` | nein (Hinweis) | über 10.000 € brutto bei Regelbesteuerung; Geschäftspartner |
| `Leistungszeitraum` | ja | Feld `leistungBis` |
| `KeinePosition`, `PositionBezeichnung`, `PositionKategorie`, `PositionSteuerschluessel` | ja | Positionen; Kategorie-Vorgabe in Stammdaten → Rechnungen |
| `BetragNichtPositiv` | ja | Gesamtbetrag muss über 0 € liegen |
| `FallNichtAbrechenbar`, `FallAndererAuftraggeber` | ja | Position mit Vermittlungsfall |

Kleinunternehmer dürfen seit 2025 immer die vereinfachte Rechnung nach § 11 Abs. 6 UStG schreiben (keine UID, Empfänger nicht vorgeschrieben); gedruckt wird trotzdem alles, was bekannt ist, mit fortlaufender Nummer.

### Steuer und Beträge

- Steuerschlüssel je Position nach dem Steuerprofil am Tag der Leistung (`leistungBis`, sonst Rechnungsdatum): Kleinunternehmer nur `KU` (keine Umsatzsteuer, geht in keine UVA-Kennzahl), Regelbesteuerung `USt20` (Vorgabe) oder `USt10`.
- Netto je Position = Menge × Einzelpreis, auf den Cent; Umsatzsteuer je Position auf den Cent; Summen aus den gerundeten Positionen, je Steuersatz.
- Kleinunternehmer-Hinweis auf jeder Rechnung: „Umsatzsteuerbefreit – Kleinunternehmer gemäß § 6 Abs. 1 Z 27 UStG 1994“ (aus dem Regelwerk des Jahres, unter den Summen; bereits ausgestellte Rechnungen behalten ihr gespeichertes PDF mit dem früheren Wortlaut).
- Kategorie je Position: Vorgabe aus den Einstellungen; muss eine Einnahmen-Kategorie mit Zeile im Jahr sein (prüft die Buchhaltung).

### Buchung

- Ausstellen bucht eine Einnahme: Belegnummer = Rechnungsnummer, Belegdatum = Rechnungsdatum, Leistungsdatum = Ende des Leistungszeitraums, unbezahlt, eine Buchungsposition je Rechnungsposition. Es gelten alle Regeln der Buchhaltung (abgeschlossenes Jahr, Regelwerk des Jahres, Dubletten); ihre Ablehnung kommt mit den Feldern der Rechnung zurück.
- Diese Buchung ist in der Buchungsliste gesperrt (Ändern, Löschen, Storno → 409 „Aus einer Rechnung“) und nennt ihre Rechnung (`rechnung` in der Buchung). Das PDF lässt sich nicht von ihr lösen oder verwerfen.
- Bezahlt setzt Zahlungstag und -weg der Buchung, auch in einem gemeldeten Zeitraum (siehe Ablauf). Ausstellen in einen gemeldeten Zeitraum (Sollbesteuerung, Rechnung im Monat der Leistung, Quartal schon gemeldet) bucht ebenso gewöhnlich; die UVA zeigt den Unterschied zur Meldung. Eine Rechnung, die erst nach dem Monat der Leistung geschrieben wird, verschiebt die Steuer um einen Monat (§ 19 Abs. 2 Z 1 lit. a UStG) und landet so meist im offenen Zeitraum.
- „KU“ ist nur erlaubt, wenn das Steuerprofil am Tag der Leistung Kleinunternehmer sagt – überall in den Büchern, nicht nur bei Rechnungen.
- Stornorechnung bucht das Storno der Buchhaltung (Spiegel der Einnahme, Belegnummer = Nummer der Stornorechnung, im Zeitraum ihres Datums), unbezahlt. War die Rechnung bezahlt, gibt es zwei Wege: Das Geld geht zurück – dann an der Stornorechnung „bezahlt am“ (= zurückgezahlt am) bestätigen –, oder es bleibt für die Korrektur: beim Ausstellen der Korrektur „Zahlung übertragen“ (`zahlungUebertragen`, nur bei gleichem Bruttobetrag). Dann gilt die Stornorechnung am Tag des Stornos als beglichen und die neue Rechnung als an diesem Tag bezahlt; die Einnahme bleibt einmal, am Tag der echten Zahlung, und im Zeitraum der Korrektur heben sich −X und +X auf (eine Berichtigung wirkt ab dem Zeitraum der Änderung, § 16 Abs. 1 UStG, UStR 2000 Rz 1533 und 2386). Das gilt auch über den Jahreswechsel (getestet): Original am 20.12.2026 bezahlt, Korrektur am 10.01.2027 mit übertragener Zahlung – die Einnahmen-Ausgaben-Rechnung 2026 zählt die Einnahme einmal, 2027 ergibt null. Die Stornorechnung sagt dann `zahlungUebertragenAuf` (die Korrektur; kein Geld zurückgezahlt), die Korrektur `zahlungUebertragenVon` (die stornierte Rechnung); gespeichert ist das als Merkmal `ZahlungUebertragen` an der Korrektur. War sie nicht bezahlt, heben sich beide auf und gelten in der Einnahmen-Ausgaben-Rechnung nicht als offen.
- Teilzahlungen, Skonto und Fremdwährung gibt es nicht: ein Zahlungstag, voller Betrag.

### Kleinunternehmergrenze (Zähler)

- Ab 2025: 55.000 € **brutto** im Kalenderjahr (und im Vorjahr nicht überschritten), Toleranz 10 % (bis 60.500 € gilt die Befreiung bis Jahresende, darüber endet sie sofort ab dem Umsatz, der sie überschreitet). Gezählt wird nach dem Tag der Leistung (Leistungsdatum, sonst Belegdatum), nicht nach der Zahlung.
- Der Zähler zählt alle bestätigten Einnahmen des Mandanten brutto, Stornos negativ am Leistungstag des Originals; nicht mit zählt der Eigenverbrauch ohne Umsatzsteuer („EVohneUSt“). Hilfsgeschäfte (etwa der Verkauf eines Anlageguts) und Entschädigungen ohne Leistung zählen gesetzlich nicht mit; die Anwendung kann sie nicht erkennen – die Seite soll das dazuschreiben.
- Beim Ausstellen einer Kleinunternehmer-Rechnung: ab 80 % ein Hinweis, über der Grenze (in der Toleranz) ein Hinweis „im nächsten Jahr keine Befreiung“; übersteigt diese Rechnung Grenze samt Toleranz (oder lag das Vorjahr darüber), braucht das Ausstellen ohne Umsatzsteuer eine ausdrückliche Bestätigung (`grenzeBestaetigt`). Rechtlich endet die Befreiung mit genau diesem Umsatz in voller Höhe, frühere Umsätze des Jahres bleiben befreit (UStR 2000 Rz 996, Beispiel 2). Richtig ist dann, zuerst das Steuerprofil ab dem Tag dieser Leistung auf Regelbesteuerung zu ändern; die Bestätigung ist für einen Zähler, der zu hoch ist.
- Stufen: `ImRahmen` (unter 80 %), `NaehertSich` (ab 80 % = 44.000 €), `Ueberschritten` (über 55.000 €); `folge`: `Keine`, `EndetMitJahresende`, `EndetSofort`; dazu Vorjahr, Tag des Überschreitens, Summe der Entwürfe (zählt noch nicht).
- 2024 galt eine andere Regel (35.000 € **netto**, einmal in fünf Jahren um bis zu 15 % überschreitbar, beim Überschreiten rückwirkend das ganze Jahr steuerpflichtig; § 6 Abs. 1 Z 27 UStG in den Fassungen BGBl. I Nr. 110/2023 und 113/2024). Sie passt nicht in `Kleinunternehmerregel` und ist nicht abgebildet: Das Regelwerk 2024 hat keine (`Rechnungsregeln.Kleinunternehmer` ist `null`), der Zähler antwortet für 2024 mit 422 „Kleinunternehmerregelung nicht abgebildet“, ebenso die GSVG-Grenzen 2024 („Grenzen nicht abgebildet“). Kleinbetragsrechnung (400 €) und UID des Empfängers (10.000 €) gelten 2024 wie 2025.

### Ausnahme von der Pflichtversicherung (GSVG)

Wer als kleiner Selbständiger von der Kranken- und Pensionsversicherung nach dem GSVG ausgenommen ist (§ 4 Abs. 1 Z 7 GSVG, bei der SVS „Kleinunternehmerregelung“; die Unfallversicherung bleibt), bleibt es nur, solange im **Kalenderjahr** beides gilt:

- **Einkünfte** aus der selbständigen Tätigkeit höchstens das Zwölffache des Betrags nach § 25 Abs. 4 GSVG, also der Geringfügigkeitsgrenze nach § 5 Abs. 2 ASVG: 2025 und 2026 12 × 551,10 € = **6.613,20 €**.
- **Umsätze** aus sämtlichen unternehmerischen Tätigkeiten höchstens die Umsatzgrenze des § 6 Abs. 1 Z 27 UStG: seit 2025 **55.000 €**.

Stellt sich nach dem Jahr heraus, dass das nicht zutraf, fällt die Ausnahme für dieses Jahr rückwirkend weg und die Beiträge werden nachträglich vorgeschrieben (§ 4 Abs. 1 Z 7 GSVG, zweiter Satz; SVS). Eine maßgebliche Änderung ist innerhalb eines Monats zu melden (§ 18 GSVG). Die SVS prüft nach dem Einkommen- und Umsatzsteuerbescheid.

So bildet es die Anwendung ab:

- Die Zeiträume stehen in den Stammdaten (`…/gsvg-ausnahmen`: ab, optional bis, Notiz), eigene Datensatzart neben dem Steuerprofil, weil es um Sozialversicherung geht, nicht um Steuer; mit Änderungsprotokoll und eigener Tabelle (Migration `AddGsvgAusnahmenUndZahlungUebertragen`, nur hinzufügend). Beobachtet wird jedes Jahr, das ein Zeitraum berührt – die Grenzen sind Jahresgrenzen.
- Die Grenzen stehen im Regelwerk jedes Jahres (`GsvgAusnahme`); 2027 ist die Einkunftsgrenze **vorläufig** (6.613,20 € fortgeschrieben): Die Geringfügigkeitsgrenze 2027 soll laut Budgetbegleitgesetz 2027–2028 bei 551,10 € bleiben, ist aber am 1.12.2026 noch nicht kundgemacht, und die SVS nennt noch keinen Wert.
- **Einkünfte** = Ergebnis der Einnahmen-Ausgaben-Rechnung **nach Grundfreibetrag** (die Zahl, die ihre Seite als „Ergebnis nach Grundfreibetrag“ zeigt). Angenommen, nicht belegt: Die SVS nimmt die Einkünfte laut Einkommensteuerbescheid, und dort ist der Gewinnfreibetrag schon abgezogen; ein investitionsbedingter Gewinnfreibetrag und Hinzurechnungen bleiben außer Acht.
- **Umsatz** = der Umsatz des Kleinunternehmer-Zählers (alle bestätigten Einnahmen brutto nach dem Tag der Leistung, Stornos abgezogen, ohne „EVohneUSt“). Angenommen: dieselbe Zählung wie die Umsatzsteuer, auf die das GSVG verweist; die 10-%-Toleranz der Umsatzsteuer gilt hier **nicht** – über 55.000 € ist überschritten.
- Stufen je Zahl: `ImRahmen` (unter 80 %), `NaehertSich` (ab 80 %, bis zur Grenze einschließlich), `Ueberschritten` (darüber); die schlechtere zählt. Der `hinweis` sagt bei „überschritten“: Ausnahme fällt für das Jahr rückwirkend weg, Beiträge kommen nachträglich, **innerhalb eines Monats der SVS melden**.
- Gezählt wird **nur dieser Mandant**. Die Grenzen gelten je Person über alle selbständigen Tätigkeiten; das sagt der Zähler immer dazu (`umfang`).
- Demo: „Bernd Beispiel Vermittlung“ ist ab 1.9.2026 ausgenommen.

Von der Familie oder der Steuerberatung zu bestätigen: Einkünfte nach (nicht vor) dem Grundfreibetrag; ob SV-Beiträge eines Teiljahres mit Pflichtversicherung hinzuzurechnen sind; Umsatz brutto wie bei der Umsatzsteuer und ohne Toleranz; dass es keine weiteren selbständigen Einkünfte oder Umsätze der Person gibt; Beginn der Ausnahme (rückwirkend ab 1. Jänner des Antragsjahres, oder ab dem Monat nach dem Antrag, wenn im Jahr schon Leistungen der Kranken- oder Pensionsversicherung bezogen wurden – in der Demo 1.9.2026).

### Einnahmen-Ausgaben-Rechnung eines Kleinunternehmers

Ausgaben zählen brutto, wenn das Steuerprofil am Zahlungstag „Kleinunternehmer“ (oder „kein Unternehmer“) sagt: Die Umsatzsteuer ist dann Teil der Ausgabe. Solche Positionen gehen nie in die Vorsteuer (Kennzahl 060/065), auch wenn sie mit `VSt20` gebucht sind. In der Einnahmen-Ausgaben-Rechnung tragen sie den Hinweis „brutto angesetzt: keine Vorsteuer als Kleinunternehmer“.

## Endpunkte

Rechnungen (`…/rechnungen`):

| Methode und Pfad | Zweck |
|---|---|
| `GET ?jahr=2026` | Rechnungen des Jahres (nach Nummer oder Datum), neueste zuerst, und alle Entwürfe |
| `GET /{id}?datum=` | eine Rechnung; Entwurf mit Beträgen, `naechsteNummer`, `pflichtangaben` und `befreiungshinweis`, wie sie am Rechnungsdatum `datum` wären (ohne: am gespeicherten Rechnungsdatum des Entwurfs, sonst heute) |
| `POST` | Entwurf anlegen (`RechnungEingabe`) |
| `POST /vorschau?datum=` | Entwurf, wie er mit dieser Eingabe am Rechnungsdatum `datum` (ohne: heute) wäre (`RechnungEingabe`): Positionen, Beträge, `pflichtangaben`, `naechsteNummer`; speichert nichts. Für das Formular beim Tippen |
| `PUT /{id}` | Entwurf ändern (mit `version`) |
| `DELETE /{id}?version=` | Entwurf löschen |
| `POST /{id}/ausstellen` | ausstellen: `{ rechnungsdatum?, faelligAm?, grenzeBestaetigt?, zahlungUebertragen?, version }`; ohne Daten die am Entwurf gespeicherten, sonst heute und Zahlungsziel |
| `PUT /{id}/zahlung` | bezahlt: `{ bezahltAm, zahlungsweg?, version }` |
| `DELETE /{id}/zahlung?version=` | Zahlung zurücknehmen |
| `POST /{id}/storno` | Stornorechnung: `{ datum?, text?, korrektur, version }` → `{ stornorechnung, original, korrektur? }` |
| `GET /{id}/pdf?download=true` | PDF der Rechnung (inline oder zum Speichern) |
| `GET /{id}/vorschau-pdf?datum=` | PDF eines Entwurfs, wie das Ausstellen an diesem Tag es drucken würde, mit „Vorschau“ quer über jeder Seite; speichert nichts und vergibt keine Nummer |
| `POST /uebernahme` | Rechnung von außerhalb übernehmen (`RechnungUebernahmeEingabe`; PDF vorher über `POST …/belege` hochladen und dessen `id` als `belegId` mitgeben; `buchungId` für eine schon gebuchte Einnahme; `nummerBestaetigt` nach Rückfrage) |
| `DELETE /{id}/uebernahme?version=` | eine irrtümlich übernommene Rechnung zurücknehmen |
| `GET /offen` | offene Rechnungen, früheste Fälligkeit zuerst, mit `ueberfaelligTage`, `summe`, `summeUeberfaellig` |
| `GET /naechste-nummer?jahr=&muster=&mindeststellen=` | Vorschau der nächsten Nummer und das Muster; mit `muster`/`mindeststellen` so, wie sie mit dem gerade getippten Muster aussähe (speichert nichts, ungültiges Muster → 400 je Feld) |
| `POST /zahlungserinnerung` | `{ geschaeftspartnerId, rechnungIds? }` → PDF (Datei), vermerkt den Tag |
| `GET /kleinunternehmer?jahr=` | Zähler der Kleinunternehmergrenze; 422 ohne Regelwerk |

Vermittlungsfälle (`…/vermittlungsfaelle`):

| Methode und Pfad | Zweck |
|---|---|
| `GET ?status=&auftraggeberId=&ohneEntwurf=` | Fälle, neueste zuerst; mit `ohneEntwurf=true` nur die, die kein Entwurf nennt |
| `GET /summen` | Anzahl und Provision je Stand (`beraten`, `auftragErteilt`, `abgerechnet`, `bezahlt`) |
| `GET /vorhanden` | `{ vorhanden }`: ob es überhaupt Fälle gibt (für das Menü) |
| `GET /{id}` | ein Fall mit Provision, Rechnung oder Gutschrift und den Entwürfen, die ihn nennen |
| `POST` | Fall anlegen (`VermittlungsfallEingabe`) |
| `PUT /{id}` | ändern (mit `version`; abgerechnet nur die Notiz) |
| `DELETE /{id}?version=` | löschen, solange nichts ihn abrechnet und kein Entwurf ihn nennt |
| `POST /provision` | Provisionsrechner: `{ auftragssumme, provisionssatzProzent, provisionBetrag? }` → `{ berechnet, betrag, ueberschrieben }`, speichert nichts |
| `GET /gutschriften?auftraggeberId=` | `{ kandidaten, weitere }`: Einnahmen des Auftraggebers, die als seine Gutschrift taugen (dieselbe Regel wie beim Zuordnen), höchstens 100, neueste zuerst, mit Bruttobetrag und Zahl der Fälle, die sie schon abrechnen; `weitere`, wenn es ältere gibt |
| `PUT /gutschrift` | Gutschrift zuordnen: `{ buchungId, fallIds }` |
| `DELETE /{id}/gutschrift?version=` | Gutschrift lösen |

Ausnahme von der Pflichtversicherung (`…/gsvg-ausnahmen`): `GET`, `POST`, `PUT /{id}`, `DELETE /{id}` wie bei den Steuerprofilen (`{ von, bis?, note? }`); `GET /stand?jahr=` liefert den Zähler (siehe „Ausnahme von der Pflichtversicherung (GSVG)“), 422 ohne Regelwerk.

Einstellungen (`…/stammdaten/rechnungen`): `GET` liefert `{ nummernmuster, mindeststellen, zahlungszielTage, kategorieId, bankkontoId, schlusstext }` (Vorgaben, solange nichts gespeichert ist); `PUT` ändert die genannten Felder, die anderen bleiben.

Geschäftspartner haben ein neues Feld `addressAddition` (Adresszusatz, etwa „z. Hd. Buchhaltung“), das auf der Rechnung zwischen Name und Straße steht; es läuft wie alle Felder über `…/geschaeftspartner` und den Stammdaten-Import.

Fehler kommen wie überall: 400 mit Sätzen je Feld (`errors`, Feldnamen wie `positionen.0.einzelpreis`, `rechnungsdatum`, `geschaeftspartnerId`), beim Ausstellen ohne vollständige Angaben 400 mit `errors` je Feld und der ganzen Liste in `pflichtangaben`; 404 unbekannt; 409 bei Stand-Konflikten mit `title` und `detail` als Satz.

## Was die Bildschirme zeigen müssen

- **Rechnungen:** Liste des gewählten Jahres mit Nummer, Datum, Kunde, Betrag, Stand (Entwurf, offen, überfällig seit … Tagen, bezahlt am …, storniert); Entwürfe oben. Eine Hauptaktion je Ansicht: „Neue Rechnung“ in der Liste, „Ausstellen“ im Entwurf, „Bezahlt“ bei einer offenen Rechnung.
- **Entwurf:** Kunde, Leistungszeitraum, Betreff, Positionen (Fall wählen oder frei), Text; daneben die Summen (je Steuersatz oder der Kleinunternehmer-Hinweis) und die `pflichtangaben` als Liste mit Satz und Weg dorthin; „Ausstellen“ nur ohne blockierende Meldung. Bei Positionen mit Vermittlungsfall ein Häkchen „Auftragssumme und Provisionssatz auf der Rechnung anführen“ (`auftragsangabenDrucken`). „Vorschau“ neben „Ausstellen“ speichert den Entwurf und zeigt das PDF, wie es gedruckt würde (`/vorschau-pdf`; am Handy als Link in einen neuen Tab); auch der Dialog zum Ausstellen führt zur Vorschau mit dem dort gewählten Rechnungsdatum. Deutlich sagen: Danach bekommt die Rechnung die Nummer `naechsteNummer` und ist nicht mehr änderbar.
- **Ausgestellte Rechnung:** PDF-Vorschau (`/pdf`), Herunterladen, „Bezahlt am“ mit Zahlungsweg (bei Kleinunternehmer meist privates Konto: Zahlungsweg Bank), Zahlung zurücknehmen (nur wenn `zahlungZuruecknehmbar`), „Stornieren“ mit Auswahl „gleich neuen Entwurf anlegen“. Bei einer bezahlten Rechnung (`rueckzahlungOffen`) im Storno-Dialog sagen: **„Die Rechnung ist schon bezahlt. Geht das Geld an den Kunden zurück, bei der Stornorechnung ‚bezahlt am‘ mit dem Tag der Rückzahlung bestätigen. Bleibt es für eine korrigierte Rechnung mit gleichem Betrag, ‚gleich neuen Entwurf anlegen‘ wählen und beim Ausstellen ‚Zahlung übertragen‘ ankreuzen.“** Zählt die Buchung in einem gemeldeten Zeitraum, ohne in seiner Meldung zu sein (`nachtragIn`), darauf hinweisen und zur UVA-Seite führen.
- **Offene Rechnungen:** fällig am / überfällig seit, Summen; je Kunde „Zahlungserinnerung“ (lädt das PDF), letzter Erinnerungstag sichtbar.
- **Vermittlungsfälle:** Liste nach Status, kein Stand zur Auswahl im Formular (immer ein Auftrag), Provisionsrechner im Formular (Betrag beim Tippen über `POST /provision`, „von Hand festgesetzt“ sichtbar markiert), „Abrechnen“ legt einen Entwurf mit den gewählten Fällen eines Auftraggebers an, „Gutschrift zuordnen“ mit Auswahl einer Einnahme-Buchung des Auftraggebers. Endkunden nie in Adressen (keine Namen in URL oder Abfrage).
- **Kleinunternehmer:** Balken Umsatz gegen 55.000 € mit Warnstufe ab 44.000 €, Toleranz bis 60.500 €, Vorjahr, Hinweis auf Hilfsgeschäfte; sichtbar auf der Rechnungsseite des Kleinunternehmers. Daneben, nur mit Ausnahmezeitraum im Jahr, der Zähler der Ausnahme von der Pflichtversicherung (`…/gsvg-ausnahmen/stand`): zwei Balken (Einkünfte gegen 6.613,20 €, Umsatz gegen 55.000 €), der `hinweis` als Satz, `umfang` klein darunter, `vorlaeufig` wenn gesetzt. Die Zeiträume pflegt man unter Stammdaten wie die Steuerprofile.
- **Stammdaten → Rechnungen:** Muster mit Vorschau (`GET /naechste-nummer`), Mindeststellen, Zahlungsziel, Kategorie, Bankkonto, Schlusstext.
- **Übernahme:** Formular wie ein Entwurf mit Nummer, Datum, bezahlt am und PDF-Upload (zuerst Beleg hochladen, dann übernehmen); Wahl „Einnahme ist schon gebucht“ (Einnahmen dieses Kunden aus der Buchungsliste); bei `erwarteteNummer` einmal nachfragen; „Übernahme zurücknehmen“ an der übernommenen Rechnung.

## Offene Punkte

- **Regelwerk 2027:** Es liegt jetzt vor (vorläufig nur beim Formular U 30). Rechnungen mit einem Datum in 2027 lassen sich ausstellen und bezahlt setzen; der Steuerschlüssel `KU` und die Rechnungsregeln (55.000 €, 10 % Toleranz, 10.000 € und 400 €) gelten 2027 unverändert, weil § 6 Abs. 1 Z 27 und § 11 UStG nach dem Stand vom 1.12.2026 keine Fassung ab 2027 haben. Ein Test mit fester Uhr im Jänner 2027 stellt eine Rechnung aus und setzt sie bezahlt. Jedes künftige Regelwerk braucht wieder `KU()` und Rechnungsregeln – ohne sie lässt es sich nicht anlegen.
- Innergemeinschaftlicher Erwerb eines Kleinunternehmers: Unter der Erwerbsschwelle von 11.000 € (Art. 1 Abs. 4 BMR; UStR 2000 Rz 3626–3629) und ohne Verwendung einer UID schuldet er keine Erwerbsteuer – dann wird die Rechnung des EU-Lieferanten (mit dessen Umsatzsteuer) als gewöhnliche Ausgabe mit „Ohne Vorsteuer“ gebucht, nicht mit `IGE20`. Darüber schuldet er die Erwerbsteuer und darf sie nicht abziehen (Art. 12 Abs. 5 BMR): `IGE20` bucht dann die Erwerbsteuer (Kennzahlen 070/072), die Anwendung zieht sie für einen Kleinunternehmer nicht als Vorsteuer ab (keine 065); eine UVA führt ein Kleinunternehmer aber nicht – den Erwerb meldet dann die Steuerberatung. Selten, nicht weiter gebaut.
- Anlagen eines Kleinunternehmers: Die nicht abziehbare Umsatzsteuer gehört zu den Anschaffungskosten (§ 6 Z 11 EStG), die Grenze für geringwertige Wirtschaftsgüter gilt brutto (EStR 2000 Rz 740). Die Einnahmen-Ausgaben-Rechnung vergleicht Anschaffungskosten und Buchung und den GWG-Hinweis jetzt brutto; die Anschaffungskosten im Anlagenverzeichnis trägt die Person selbst ein – brutto.
- Von den Steuerberatern zu bestätigen: Zählung der Kleinunternehmergrenze mit allen Einnahmen (Hilfsgeschäfte nicht erkennbar), Wortlaut des Befreiungshinweises, Vorsteuer einer Ausgabe, die als Kleinunternehmer bezogen und nach dem Wechsel zur Regelbesteuerung bezahlt wird (die Anwendung entscheidet nach dem Zahlungstag).
- Strukturierte E-Rechnung und E-Mail-Versand sind bewusst nicht gebaut.
