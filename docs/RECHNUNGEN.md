# Ausgangsrechnungen und Vermittlungsfälle (Stufe 2)

Stand 1.12.2026. Diese Beschreibung ist für alle, die die Oberfläche dazu bauen: Sie sagt, wie es abläuft, welche Regeln der Server prüft, welche Endpunkte es gibt und was die Bildschirme zeigen müssen. Den Code muss dafür niemand lesen.

Gebaut für zwei Mandanten:

- **Vermittlung (Mandant 2):** Einzelunternehmen, das PV-Anlagen vermittelt. Der Anlagenbauer zahlt eine Provision auf die Auftragssumme. **Kleinunternehmer:** Rechnungen ohne Umsatzsteuer, mit Hinweis auf die Befreiung, keine UVA. Die Provision kommt aufs private Konto; bezahlt wird deshalb von Hand bestätigt. Die Rechnung wird als PDF heruntergeladen und selbst verschickt. Die erste Rechnung wurde außerhalb der Anwendung geschrieben und wird übernommen.
- **PV-Firma (Mandant 1):** Regelbesteuerung, Rechnungen mit 20 % oder 10 %, Nummern „Jahr direkt gefolgt von der Nummer“ (202701).

Im Demo-Modus stehen dafür „Bernd Beispiel Vermittlung“ (Kleinunternehmer ab 1.9.2026) und „Sonnenstrom Muster GesbR“.

Alles unter `/api/mandanten/{mandantId}/…`; jede Anfrage braucht wie überall eine Sitzung mit zweitem Faktor und die Zuordnung zum Mandanten (sonst 404), ändernde Anfragen den Kopf `X-HB-Client`.

## Ablauf

1. **Vermittlungsfall anlegen** (`beraten`): Projekt, Endkunde (Name, Ort), Notiz.
2. **Auftrag erteilt:** Auftraggeber (der Anlagenbauer als Geschäftspartner), Auftragsnummer, Auftragsdatum, Auftragssumme netto, Provisionssatz in %. Die Provision rechnet der Server (Auftragssumme × Satz, einmal auf den Cent gerundet). Ein anderer Betrag kann festgesetzt werden; er ist dann als „von Hand“ markiert.
3. **Rechnungsentwurf:** Kunde, Leistungszeitraum, Betreff, Positionen. Eine Position mit Vermittlungsfall übernimmt Provision, Auftragsnummer, Auftragssumme und Satz aus dem Fall; mehrere Fälle desselben Auftraggebers kommen auf eine Rechnung, je Fall eine Position. Freie Positionen haben Menge, Einheit und Einzelpreis. Der Entwurf hat keine Nummer und lässt sich ändern und löschen. Zum Entwurf liefert der Server, was vor dem Ausstellen noch fehlt (`pflichtangaben`), die Nummer, die er heute bekäme (`naechsteNummer`), und die Beträge, wie sie heute wären.
4. **Ausstellen:** Eine Person bestätigt. In einem Schritt: nächste Nummer des Jahres, Rechnungsdatum (Vorgabe heute), Fälligkeit (Vorgabe Rechnungsdatum + Zahlungsziel), Einnahme-Buchung (unbezahlt), PDF als Beleg dieser Buchung, die Fälle werden „abgerechnet“. Danach ändert sich an der Rechnung nichts mehr.
5. **Bezahlt:** „Bezahlt am“ und Zahlungsweg (Bank oder bar) werden bestätigt; der Tag kommt in die Buchung, damit die Einnahmen-Ausgaben-Rechnung ihn nach dem Zufluss zählt und die UVA (Mandant 1) nach der Versteuerungsart. Die Fälle werden „bezahlt“. Zurücknehmen geht, solange der Zeitraum nicht gemeldet und nichts festgeschrieben ist.
6. **Korrigieren:** Stornorechnung mit eigener Nummer aus demselben Nummernkreis, mit den negierten Beträgen und Verweis auf die Rechnung; die Rechnung bleibt und heißt „storniert“, ihre Fälle sind wieder frei. Mit „Korrektur“ entsteht zugleich ein neuer Entwurf mit den Angaben der Rechnung.
7. **Zahlungserinnerung:** Für die offenen Rechnungen eines Kunden ein ruhiges PDF; der Tag wird bei jeder Rechnung vermerkt. Keine Mahngebühren, kein Versand.

Außerdem:

- **Übernahme** einer Rechnung, die außerhalb geschrieben wurde: Nummer wie gedruckt, Datum, Leistungszeitraum, Kunde, Positionen (oder eine Betragszeile), optional bezahlt am, optional ihr PDF. Sie wird eine ausgestellte (oder bezahlte) Rechnung mit Kennzeichen „übernommen“ und bucht wie eine ausgestellte.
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
| `KeinRegelwerk` | ja | Jahr des Rechnungsdatums hat kein Regelwerk (siehe offene Punkte: 2027) |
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

- Steuerschlüssel je Position nach dem Steuerprofil am Rechnungsdatum: Kleinunternehmer nur `KU` (keine Umsatzsteuer, geht in keine UVA-Kennzahl), Regelbesteuerung `USt20` (Vorgabe) oder `USt10`.
- Netto je Position = Menge × Einzelpreis, auf den Cent; Umsatzsteuer je Position auf den Cent; Summen aus den gerundeten Positionen, je Steuersatz.
- Kleinunternehmer-Hinweis auf jeder Rechnung: „Umsatzsteuerfrei aufgrund der Kleinunternehmerregelung gemäß § 6 Abs. 1 Z 27 UStG.“ (aus dem Regelwerk des Jahres).
- Kategorie je Position: Vorgabe aus den Einstellungen; muss eine Einnahmen-Kategorie mit Zeile im Jahr sein (prüft die Buchhaltung).

### Buchung

- Ausstellen bucht eine Einnahme: Belegnummer = Rechnungsnummer, Belegdatum = Rechnungsdatum, Leistungsdatum = Ende des Leistungszeitraums, unbezahlt, eine Buchungsposition je Rechnungsposition. Es gelten alle Regeln der Buchhaltung (gemeldete Zeiträume, Regelwerk des Jahres, Dubletten); ihre Ablehnung kommt mit den Feldern der Rechnung zurück.
- Diese Buchung ist in der Buchungsliste gesperrt (Ändern, Löschen, Storno → 409 „Aus einer Rechnung“) und nennt ihre Rechnung (`rechnung` in der Buchung). Das PDF lässt sich nicht von ihr lösen oder verwerfen.
- Bezahlt setzt Zahlungstag und -weg der Buchung. Mandant 1 (Istbesteuerung): Liegt der Zahlungstag in einem gemeldeten Zeitraum, lehnt die Buchhaltung ab – dann wie bei jeder Einnahme als Nachtrag über die UVA-Seite klären.
- Stornorechnung bucht das Storno der Buchhaltung (Spiegel der Einnahme, Belegnummer = Nummer der Stornorechnung, im Zeitraum ihres Datums), unbezahlt. War die Rechnung bezahlt, ist die **Rückzahlung ein eigener Schritt**: an der Stornorechnung „bezahlt am“ (= zurückgezahlt am) bestätigen. War sie nicht bezahlt, heben sich beide auf und gelten in der Einnahmen-Ausgaben-Rechnung nicht als offen.
- Teilzahlungen, Skonto und Fremdwährung gibt es nicht: ein Zahlungstag, voller Betrag.

### Kleinunternehmergrenze (Zähler)

- Ab 2025: 55.000 € **brutto** im Kalenderjahr (und im Vorjahr nicht überschritten), Toleranz 10 % (bis 60.500 € gilt die Befreiung bis Jahresende, darüber endet sie sofort ab dem Umsatz, der sie überschreitet). Gezählt wird nach dem Tag der Leistung (Leistungsdatum, sonst Belegdatum), nicht nach der Zahlung.
- Der Zähler zählt alle bestätigten Einnahmen des Mandanten brutto, Stornos negativ am Leistungstag des Originals. Hilfsgeschäfte (etwa der Verkauf eines Anlageguts) zählen gesetzlich nicht mit; die Anwendung kann sie nicht erkennen – die Seite soll das dazuschreiben.
- Stufen: `ImRahmen` (unter 80 %), `NaehertSich` (ab 80 % = 44.000 €), `Ueberschritten` (über 55.000 €); `folge`: `Keine`, `EndetMitJahresende`, `EndetSofort`; dazu Vorjahr, Tag des Überschreitens, Summe der Entwürfe (zählt noch nicht).

### Einnahmen-Ausgaben-Rechnung eines Kleinunternehmers

Ausgaben zählen brutto, wenn das Steuerprofil am Zahlungstag „Kleinunternehmer“ (oder „kein Unternehmer“) sagt: Die Umsatzsteuer ist dann Teil der Ausgabe. Solche Positionen gehen nie in die Vorsteuer (Kennzahl 060/065), auch wenn sie mit `VSt20` gebucht sind. In der Einnahmen-Ausgaben-Rechnung tragen sie den Hinweis „brutto angesetzt: keine Vorsteuer als Kleinunternehmer“.

## Endpunkte

Rechnungen (`…/rechnungen`):

| Methode und Pfad | Zweck |
|---|---|
| `GET ?jahr=2026` | Rechnungen des Jahres (nach Nummer oder Datum), neueste zuerst, und alle Entwürfe |
| `GET /{id}?datum=` | eine Rechnung; Entwurf mit Beträgen, `naechsteNummer`, `pflichtangaben` und `befreiungshinweis`, wie sie am Rechnungsdatum `datum` wären (ohne: heute) |
| `POST` | Entwurf anlegen (`RechnungEingabe`) |
| `POST /vorschau?datum=` | Entwurf, wie er mit dieser Eingabe am Rechnungsdatum `datum` (ohne: heute) wäre (`RechnungEingabe`): Positionen, Beträge, `pflichtangaben`, `naechsteNummer`; speichert nichts. Für das Formular beim Tippen |
| `PUT /{id}` | Entwurf ändern (mit `version`) |
| `DELETE /{id}?version=` | Entwurf löschen |
| `POST /{id}/ausstellen` | ausstellen: `{ rechnungsdatum?, faelligAm?, version }` |
| `PUT /{id}/zahlung` | bezahlt: `{ bezahltAm, zahlungsweg?, version }` |
| `DELETE /{id}/zahlung?version=` | Zahlung zurücknehmen |
| `POST /{id}/storno` | Stornorechnung: `{ datum?, text?, korrektur, version }` → `{ stornorechnung, original, korrektur? }` |
| `GET /{id}/pdf?download=true` | PDF der Rechnung (inline oder zum Speichern) |
| `POST /uebernahme` | Rechnung von außerhalb übernehmen (`RechnungUebernahmeEingabe`; PDF vorher über `POST …/belege` hochladen und dessen `id` als `belegId` mitgeben) |
| `GET /offen` | offene Rechnungen, früheste Fälligkeit zuerst, mit `ueberfaelligTage`, `summe`, `summeUeberfaellig` |
| `GET /naechste-nummer?jahr=&muster=&mindeststellen=` | Vorschau der nächsten Nummer und das Muster; mit `muster`/`mindeststellen` so, wie sie mit dem gerade getippten Muster aussähe (speichert nichts, ungültiges Muster → 400 je Feld) |
| `POST /zahlungserinnerung` | `{ geschaeftspartnerId, rechnungIds? }` → PDF (Datei), vermerkt den Tag |
| `GET /kleinunternehmer?jahr=` | Zähler der Kleinunternehmergrenze; 422 ohne Regelwerk |

Vermittlungsfälle (`…/vermittlungsfaelle`):

| Methode und Pfad | Zweck |
|---|---|
| `GET ?status=&auftraggeberId=` | Fälle, neueste zuerst |
| `GET /{id}` | ein Fall mit Provision, Rechnung oder Gutschrift und den Entwürfen, die ihn nennen |
| `POST` | Fall anlegen (`VermittlungsfallEingabe`) |
| `PUT /{id}` | ändern (mit `version`; abgerechnet nur die Notiz) |
| `DELETE /{id}?version=` | löschen, solange nichts ihn abrechnet und kein Entwurf ihn nennt |
| `POST /provision` | Provisionsrechner: `{ auftragssumme, provisionssatzProzent, provisionBetrag? }` → `{ berechnet, betrag, ueberschrieben }`, speichert nichts |
| `GET /gutschriften?auftraggeberId=` | Einnahmen des Auftraggebers, die als seine Gutschrift taugen (dieselbe Regel wie beim Zuordnen), neueste zuerst, mit Bruttobetrag und Zahl der Fälle, die sie schon abrechnen |
| `PUT /gutschrift` | Gutschrift zuordnen: `{ buchungId, fallIds }` |
| `DELETE /{id}/gutschrift?version=` | Gutschrift lösen |

Einstellungen (`…/stammdaten/rechnungen`): `GET` liefert `{ nummernmuster, mindeststellen, zahlungszielTage, kategorieId, bankkontoId, schlusstext }` (Vorgaben, solange nichts gespeichert ist); `PUT` ändert die genannten Felder, die anderen bleiben.

Geschäftspartner haben ein neues Feld `addressAddition` (Adresszusatz, etwa „z. Hd. Buchhaltung“), das auf der Rechnung zwischen Name und Straße steht; es läuft wie alle Felder über `…/geschaeftspartner` und den Stammdaten-Import.

Fehler kommen wie überall: 400 mit Sätzen je Feld (`errors`, Feldnamen wie `positionen.0.einzelpreis`, `rechnungsdatum`, `geschaeftspartnerId`), beim Ausstellen ohne vollständige Angaben 400 mit `errors` je Feld und der ganzen Liste in `pflichtangaben`; 404 unbekannt; 409 bei Stand-Konflikten mit `title` und `detail` als Satz.

## Was die Bildschirme zeigen müssen

- **Rechnungen:** Liste des gewählten Jahres mit Nummer, Datum, Kunde, Betrag, Stand (Entwurf, offen, überfällig seit … Tagen, bezahlt am …, storniert); Entwürfe oben. Eine Hauptaktion je Ansicht: „Neue Rechnung“ in der Liste, „Ausstellen“ im Entwurf, „Bezahlt“ bei einer offenen Rechnung.
- **Entwurf:** Kunde, Leistungszeitraum, Betreff, Positionen (Fall wählen oder frei), Text; daneben die Summen (je Steuersatz oder der Kleinunternehmer-Hinweis) und die `pflichtangaben` als Liste mit Satz und Weg dorthin; „Ausstellen“ nur ohne blockierende Meldung. Vor dem Ausstellen deutlich sagen: Danach bekommt die Rechnung die Nummer `naechsteNummer` und ist nicht mehr änderbar.
- **Ausgestellte Rechnung:** PDF-Vorschau (`/pdf`), Herunterladen, „Bezahlt am“ mit Zahlungsweg (bei Kleinunternehmer meist privates Konto: Zahlungsweg Bank), Zahlung zurücknehmen (nur wenn `zahlungZuruecknehmbar`), „Stornieren“ mit Auswahl „gleich neuen Entwurf anlegen“. Bei einer bezahlten Rechnung im Storno-Dialog sagen: **„Die Rückzahlung an den Kunden ist ein eigener Schritt: Wenn das Geld zurückgegangen ist, bei der Stornorechnung ‚bezahlt am‘ bestätigen.“**
- **Offene Rechnungen:** fällig am / überfällig seit, Summen; je Kunde „Zahlungserinnerung“ (lädt das PDF), letzter Erinnerungstag sichtbar.
- **Vermittlungsfälle:** Liste nach Status, Provisionsrechner im Formular (Betrag beim Tippen über `POST /provision`, „von Hand festgesetzt“ sichtbar markiert), „Abrechnen“ legt einen Entwurf mit den gewählten Fällen eines Auftraggebers an, „Gutschrift zuordnen“ mit Auswahl einer Einnahme-Buchung des Auftraggebers. Endkunden nie in Adressen (keine Namen in URL oder Abfrage).
- **Kleinunternehmer:** Balken Umsatz gegen 55.000 € mit Warnstufe ab 44.000 €, Toleranz bis 60.500 €, Vorjahr, Hinweis auf Hilfsgeschäfte; sichtbar auf der Rechnungsseite des Kleinunternehmers.
- **Stammdaten → Rechnungen:** Muster mit Vorschau (`GET /naechste-nummer`), Mindeststellen, Zahlungsziel, Kategorie, Bankkonto, Schlusstext.
- **Übernahme:** Formular wie ein Entwurf mit Nummer, Datum, bezahlt am und PDF-Upload (zuerst Beleg hochladen, dann übernehmen).

## Offene Punkte

- **Regelwerk 2027 fehlt.** Rechnungen mit einem Datum in 2027 lassen sich erst ausstellen (und Zahlungen mit einem Tag in 2027 erst bestätigen), wenn es das Regelwerk 2027 gibt. Die ersten echten Rechnungen sind 2027 fällig – das Regelwerk 2027 muss vorher kommen. Für die Kleinunternehmerregelung und § 11 UStG ist nach dem Stand vom 1.12.2026 für 2027 keine Änderung beschlossen.
- Von den Steuerberatern zu bestätigen: Zählung der Kleinunternehmergrenze mit allen Einnahmen (Hilfsgeschäfte nicht erkennbar), Wortlaut des Befreiungshinweises, Vorsteuer einer Ausgabe, die als Kleinunternehmer bezogen und nach dem Wechsel zur Regelbesteuerung bezahlt wird (die Anwendung entscheidet nach dem Zahlungstag).
- Strukturierte E-Rechnung und E-Mail-Versand sind bewusst nicht gebaut.
