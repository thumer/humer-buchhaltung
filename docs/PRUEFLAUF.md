# Prüflauf

Stand 02.12.2026 · Stufe 3, Arbeitspaket „Prüflauf“ (I-04, I-05, Vorbereitung für J-03).

Der Prüflauf sucht in den Büchern eines Mandanten nach Auffälligem – vor dem Melden einer UVA und vor dem Jahresabschluss. Er ändert nichts: Er findet Hinweise, eine Person entscheidet. Die Hinweise kommen aus festen Regeln des Fachkerns (`Domain/Pruefung`); eine Durchsicht durch den Assistenten kommt in einer zweiten Welle dazu und liefert Hinweise derselben Form (`IPruefhinweisgeber`).

## Was er tut

- **Umfang:** ein ganzes Jahr oder ein Voranmeldungszeitraum des Jahres (`2026-Q3`, `2026-07`). Im Zeitraum prüft er die Buchungen, die dort zählen, und die unbezahlten mit Datum darin (wie die Buchungsliste); im Jahr die Buchungen mit Stichtag im Jahr und – nur für die Regel des Tippfehlers im Jahr – die Buchungen, die im Jahr erfasst, bestätigt oder als Vorschlag eingereicht wurden oder als Zeile der Übernahme zum Jahr gehören, nach ihren Daten aber in einem anderen Jahr zählen. Zum Vergleich (Dubletten, übliche Beträge und Steuerschlüssel eines Partners) liest er zusätzlich das Vorjahr. Vorschläge des Eingangs werden mitgeprüft und als solche benannt; sie zählen nie als Vergleich.
- **Frisch gerechnet:** Jeder Aufruf rechnet alle Hinweise neu, deterministisch aus denselben Daten. Gespeichert werden nur Entscheidungen und der letzte Lauf je Umfang.
- **Hinweis:** Regelcode, Schwere (*Fehler*, *bitte ansehen*, *Hinweis*), ein deutscher Satz, der sagt, was auffällt und was zu tun ist, und die betroffenen Vorgänge als Verweise (Buchung, Beleg, Partner, Kategorie, Vorlage, UVA-Zeitraum, Wirtschaftsgut, Anlage, Eigenverbrauch, Einnahmen-Ausgaben-Rechnung).
- **Schlüssel:** Regelcode und die betroffenen Kennungen (Art und ID), bei Bedarf ein fester Zusatz (Position `P2`, Zeitraum `2026-10-01`, Jahr). Nie Texte oder Beträge. Länger als 300 Zeichen: Regelcode und SHA-256 des Rests.
- **Stand:** ein kurzer Fingerabdruck dessen, wovon der Hinweis abhängt: bei einer Buchung Art, Partner, Belegnummer, Belegdatum und jede Position (Kategorie, Schlüssel, Beträge, Privatanteil) – nicht der Status, damit Melden oder Festschreiben eine Entscheidung nicht aufhebt, und nicht Leistungs-, Zahlungsdatum und zugeordnetes Jahr, damit eine eingetragene Zahlung (etwa aus dem Kontoauszug) „Beleg liegt auf Papier vor“ nicht aufhebt. Die Regeln der Daten und Zeiträume (`DatumJahr`, `DatumAbstand`, `LeistungsdatumUnplausibel`, `ZeitraumFalsch`, `ZahlungNachgetragen`, `Jahreswechsel`, `KleinunternehmerMitUmsatzsteuer`) nehmen diese Daten in ihren Stand auf. Bei Partnern Name, UID, Land, IBAN und üblicher Schlüssel; bei Kategorien Name, Seite und Zeile des Jahres. Manche Regeln fügen etwas hinzu: abweichende Kennzahlen, „überschritten“/„sofort“, die Anlagen eines gleichen Betrags, „Vorschlag“ oder „gebucht“ bei der doppelten Belegnummer (wird ein entschiedener Vorschlag bestätigt, kommt der Hinweis als Fehler wieder).
- **Entscheidung „bewusst so“** (I-05): Begründung Pflicht (höchstens 1.000 Zeichen), gespeichert mit Schlüssel, Regel, Stand, Person und Zeitpunkt. Ein entschiedener Hinweis zählt nicht mehr als offen und steht unter „Entschieden“. Ändert sich der Stand, ist er wieder offen, mit der alten Entscheidung daneben („Seit der Entscheidung geändert“). Zurücknehmen löscht die Entscheidung. Eine Entscheidung gilt für den Schlüssel, also im Jahres- wie im Zeitraumlauf. Entschieden werden kann nur, was die Regeln gerade finden; Schlüssel und Stand nimmt der Server aus dem Lauf, nie aus der Anfrage. Mehrere Hinweise in einem Aufruf nur, wenn alle die Schwere *Hinweis* haben; Fehler und „bitte ansehen“ werden einzeln entschieden (der Dienst lehnt sonst ab).
- **„Sauber“** heißt: kein offener Fehler und nichts offen zum Ansehen; reine Hinweise dürfen bleiben.

## Oberfläche

- `/m/<Mandant>/pruefung?jahr=` (Menü „Auswertungen“ → „Prüfung“, für Mandanten mit Betrieb), Wahl „Ganzes Jahr“ oder Zeitraum (`&zeitraum=2026-Q4`). Oben ruhig der Stand („Nichts Auffälliges“ bzw. „1 Fehler, 3 bitte ansehen, 31 Hinweise“), darunter die offenen Hinweise nach Schwere und Regel; je Hinweis „Zum Vorgang“ und „Bewusst so …“, je Regel mit mehreren bloßen Hinweisen „Alle n bewusst so …“. „Entschieden“ ist eingeklappt, mit „Zurücknehmen“. Das Öffnen der Seite ist ein Lauf.
- UVA, Abschnitt „Vor dem Melden erledigen“: eine Zeile „Prüfung: n Hinweise“ mit Link (nur für offene Zeiträume).
- Startseite: kein eigener Punkt, außer der laufende Zeitraum hat Fehler; dann eine ruhige Zeile „Prüfung“.

## API

Unter `/api/mandanten/{mandantId}/pruefung`:

| Methode | Pfad | Was |
|---|---|---|
| POST | `laeufe` | Lauf für `{ jahr, zeitraum }`: offene und entschiedene Hinweise, Zahlen, wählbare Zeiträume, vorheriger Lauf. Zeichnet den Lauf auf. |
| GET | `stand?jahr=&zeitraum=` | Zahlen jetzt, „sauber“, letzter aufgezeichneter Lauf; zeichnet nichts auf. |
| POST | `entscheidungen` | `{ jahr, zeitraum, schluessel: [...], begruendung }`; 409 „Nicht mehr aktuell“, wenn ein Schlüssel nicht mehr gefunden wird. |
| DELETE | `entscheidungen/{id}?version=` | Entscheidung zurücknehmen. |

`IPruefungService.StandAsync(jahr, zeitraum)` ist die Auskunft für den Jahresabschluss (J-03): offene Hinweise je Schwere, `Sauber`, wann und von wem zuletzt gelaufen.

## Daten

- `core.Pruefentscheidungen` (`Pruefentscheidung`, je Mandant und Schlüssel eine) – im Änderungsprotokoll mit allen Feldern.
- `core.Prueflaeufe` (`Prueflauf`, je Mandant und Umfang einer: wann, wer, Zahlen) – überschrieben bei jedem Lauf und **nicht** im Änderungsprotokoll, weil er selbst ein Protokolleintrag ist (wie `BackupRun`); sonst entstünde bei jedem Öffnen der Seite ein Eintrag.
- Beide gehören zur Sicherung (T10).
- **Laufzeit** (gemessen im Test `Lauf_OfSeveralHundredBuchungen_TakesAFixedNumberOfQueries`, LocalDB am Entwicklungsrechner): Jahreslauf mit 400 Buchungen und 300 des Vorjahres rund 0,9 s, Stand eines Quartals rund 0,3 s. Die Oberfläche hält den Stand (UVA-Zeile, Startseite) eine Minute.
- Geladen wird in einer festen Zahl von Abfragen, unabhängig von der Zahl der Buchungen: Buchungen zweier Jahre in der Form der Buchungsliste, Stammdaten, Belege und Erkennungen, Zeilen der Übernahme, und was die zuständigen Services sagen (Vorlagen, UVA, für ein Jahr Einnahmen-Ausgaben-Rechnung, Kleinunternehmer- und GSVG-Zähler, Eigenverbrauch je Standort mit Eigenverbrauch im Jahr).

## Regeln

Schwellen sind Plausibilität, keine Steuerregeln; wo eine Grenze steuerlich ist (Steuersätze, GWG, Kleinunternehmer, GSVG), kommt sie aus dem Regelwerk des Jahres oder vom Zähler, der sie schon verwendet.

| Code | Schwere | Findet | Schwelle, Begründung | Bekannte Grenzen |
|---|---|---|---|---|
| `SummePosition` | Fehler | Netto + Umsatzsteuer ≠ Brutto in einer Position | auf den Cent | Die Buchung lehnt das selbst ab; fängt nur, was an ihr vorbei kam. |
| `UmsatzsteuerRechnerisch` | bitte ansehen | Umsatzsteuer laut Beleg weicht von der rechnerischen (Satz des Schlüssels im Regelwerk) ab | über 0,05 € **und** über 1 % der rechnerischen: eine Rechnung rundet je Satz einmal, einzeln erfasste Positionen dürfen ein paar Cent abweichen | Schlüssel ohne Satz werden nicht geprüft (die Buchung lehnt Umsatzsteuer dort ab). |
| `UvaAbweichung` | Fehler | gemeldeter Zeitraum, dessen Kennzahlen heute anders sind (`UvaVergleich` der UVA) | jede Abweichung | – |
| `DatumJahr` (T4a) | bitte ansehen | zwei Daten mehr als 300 Tage auseinander, Tag und Monat ins selbe Jahr gesetzt höchstens 62 Tage auseinander (Tippfehler im Jahr); bei drei Daten wird das abweichende genannt; ein Leistungsdatum bis 400 Tage (etwa 13 Monate) **nach** dem anderen Datum ist eine Vorausrechnung und kein Tippfehler. Gegen den Tag der Erfassung (Vorschlag eingereicht oder Buchung erfasst): ein Datum mehr als 400 Tage davor, mehr als 330 Tage davor mit Tag und Monat höchstens 31 Tage neben dem Erfassungstag (genau ein Jahr zurück getippt), oder ein Belegdatum mehr als 62 Tage danach. Zeilen der Übernahme gegen das Quartal ihrer Mappe: mehr als 300 Tage außerhalb | 400 Tage lassen eine verspätete Rechnung des Vorjahres zu; Zahlungs- und Leistungsdatum dürfen nach der Erfassung liegen | Im Jahreslauf auch für Buchungen, die im Jahr erfasst wurden oder als Zeile der Übernahme zum Jahr gehören, aber nach ihren Daten woanders zählen; so wird auch eine Buchung gefunden, deren sämtliche Daten im falschen Jahr stehen. Von Hand lässt sich ein Jahr ohne Regelwerk ohnehin nicht buchen; dort bleibt der Tippfehler ins Vorjahr. Eine Rechnung, die fast genau ein Jahr nach ihrem Datum erfasst wird, erscheint ebenfalls. |
| `DatumAbstand` | Hinweis | Beleg- und Zahlungsdatum mehr als 180 Tage auseinander | Rechnungen werden in Wochen bezahlt, Gutschriften in Monaten | Tippfehler meldet `DatumJahr` statt dieser Regel. |
| `LeistungsdatumUnplausibel` | bitte ansehen / Hinweis | Leistungsdatum mehr als 366 Tage vom Belegdatum (bitte ansehen); mehr als 183 Tage nach dem Belegdatum (Hinweis, Vorausrechnung) | – | Eine Jahresprämie mit Leistungsdatum Jahresende erzeugt einen Hinweis. |
| `ZeitraumFalsch` (T4b) | bitte ansehen | Zeile der Übernahme, deren Datum in ein anderes Quartal fällt als die Mappe, in der sie stand; auch unbezahlt (dann mit dem Belegdatum) | – | Kennt nur den Zeitraum der Übernahme; andere Herkünfte haben keinen „erwarteten“ Zeitraum. Ein Tippfehler im Jahr wird nur von `DatumJahr` gemeldet. |
| `ZahlungNachgetragen` | Hinweis | Buchung gehört nach dem Datum in einen gemeldeten Zeitraum: Nachtrag (fehlt bis zur Berichtigung) oder Vorsteuer nachgeholt | – | Nur Information; die Bücher behandeln beides richtig. |
| `Jahreswechsel` | Hinweis | 15-Tage-Fall der Einnahmen-Ausgaben-Rechnung ohne Zuordnung | – | Ob „im Zahlungsjahr lassen“ entschieden ist, kennt nur die Entscheidung „bewusst so“. Nur im Jahreslauf. |
| `DubletteBelegnummer` | Fehler / bitte ansehen | gleicher Partner und Belegnummer (ohne Groß/Klein), weder Storno noch storniert; mit einem Vorschlag „bitte ansehen“ | – | Neubuchen nach Storno ist richtig und wird nicht gemeldet. |
| `DubletteBetrag` | bitte ansehen | gleicher Partner, Art und Bruttobetrag, Belegdaten höchstens 7 Tage auseinander, andere Nummer, nicht zwei verschiedene technische Anlagen | monatliche gleiche Rechnungen liegen weiter auseinander; je Zählpunkt eine gleiche Gebühr am selben Tag ist keine Dublette | – |
| `BelegDoppelt` | bitte ansehen | Beleg in der Belegprüfung, dessen erkannte Nummer und Partner schon gebucht sind | – | Dieselbe **Datei** zweimal verhindert schon die Datenbank (eine Prüfsumme je Mandant, ein Beleg je Buchung); diese Regel findet dasselbe Dokument als zweite Datei, aber nur nach einer Erkennung. |
| `BelegFehlt` | Hinweis | bestätigte Buchung ohne Beleg (dieselbe Regel wie die Buchungsliste, `BelegPflichtRegel`), kein Storno | – | Zeilen der Übernahme bleiben außen vor: ihre Belege liegen bei den Mappen. Bankspesen (Herkunft Bank) sollen außen vor bleiben, sobald es den Bankimport gibt – noch offen. Bei vielen Buchungen ohne Beleg viele Hinweise; je Regel lassen sie sich gemeinsam als bewusst so vermerken. |
| `BelegWartet` | bitte ansehen | Beleg wartet länger als 14 Tage in der Belegprüfung | eingegangen bis einen Monat nach Ende des Umfangs | – |
| `VorlageFehlt` | bitte ansehen | regelmäßige Buchung laut Vorlage fehlt für einen abgelaufenen Monat/Quartal (`VorlagenAbgleich`, mit 20 Tagen Nachfrist) | – | Wie die Startseite. |
| `SteuerschluesselPartner` | bitte ansehen / Hinweis | anderer Schlüssel als bei mindestens 3 früheren Buchungen des Partners in derselben Kategorie, die alle einen Schlüssel haben; mit weniger: anderer als der übliche Schlüssel des Partners (Hinweis) | 3 Buchungen, weniger sagt nichts über „üblich“ | – |
| `SteuerschluesselAusland` | bitte ansehen | österreichische Vorsteuer bei Partner im Ausland ohne ATU-Nummer; innergemeinschaftlicher Erwerb bei Partner in Österreich oder außerhalb der EU | – | Hängt am Land in den Stammdaten. |
| `KleinunternehmerMitUmsatzsteuer` | Fehler | Einnahme mit Umsatzsteuer, wenn das Steuerprofil am Leistungs-/Belegdatum Kleinunternehmer sagt (§ 11 Abs. 12 UStG) | – | – |
| `BetragFaktor` (T4c) | bitte ansehen / Hinweis | Position rund 100-mal größer oder kleiner als die Positionen derselben Kategorie bei mindestens 3 anderen Buchungen des Partners (Median); rund 10-mal nur als Hinweis | Faktor 100: mindestens 50-fach **und** 10-fach über dem größten Vergleichsbetrag (Jahreszeiten der Einspeisung bleiben außen vor); „bitte ansehen“ nur bei halbwegs festen Beträgen (größter höchstens 3-mal der kleinste), sonst Hinweis (gemischte Einkäufe: Kleinteile, dann ein Gerät). Faktor 10: 8,5- bis 11,5-fach, 3-fach über dem größten, und nur bei festen Beträgen (größter höchstens 1,5-mal der kleinste); eine Jahresrechnung ist zwölf Monate und bleibt außen vor | Ein Partner mit stark schwankenden Beträgen wird nur bei Faktor 100 geprüft. |
| `PreisJeKwh` (T4c) | bitte ansehen | Wert je kWh des Eigenverbrauchs außerhalb 2–50 Cent netto (die Spanne der Seite Eigenverbrauch); Einspeisegutschriften eines Standorts (netto, Schlüssel „Übergang der Steuerschuld“, Anlagen des Standorts) je verkaufter kWh außerhalb 1–50 Cent | Marktpreise für eingespeisten Strom fielen in einzelnen Monaten auf rund einen Cent, ein Jahresmittel nie darunter; mehr als 50 Cent kostet Strom auch im Einkauf nicht | Nur für Standorte mit Eigenverbrauch im Jahr (dort steht die verkaufte Menge). Gutschriften mit anderem Schlüssel (Kleinunternehmer) zählen nicht mit. Nur im Jahreslauf. |
| `PartnerAehnlich` (T4d) | bitte ansehen | zwei Partner mit fast gleichem Namen (ohne Groß/Klein, Satzzeichen, Umlaute, Rechtsform; bis 10 Buchstaben 1, darüber 2 Tippfehler; unter 5 Buchstaben nur gleich) oder gleicher UID oder IBAN | – | Nur im Jahreslauf (Stammdaten). Verwandte Firmen mit sehr ähnlichem Namen erscheinen; dann „bewusst so“. |
| `PartnerBeleg` (T4d) | bitte ansehen / Hinweis | Erkennung fand auf einem Beleg der Buchung einen anderen Partner (bitte ansehen), oder las einen Namen, der zu keinem passt und vom gebuchten deutlich (bitte ansehen) oder nur in der Schreibweise abweicht bzw. einer im anderen enthalten ist, Kurzname gegen vollen Firmennamen (Hinweis) | – | Nur für erkannte Belege. |
| `KategorieOhneZeile` | Fehler | Positionen der Einnahmen-Ausgaben-Rechnung, die in keiner Zeile zählen („nicht zugeordnet“), je Kategorie | – | Nur im Jahreslauf. |
| `GwgAlsAusgabe` | bitte ansehen | Ausgabe über der GWG-Grenze des Jahres in einer Zeile mit Anschaffungen (wie die Einnahmen-Ausgaben-Rechnung sie markiert) | Grenze aus dem Regelwerk (2026: 1.000 €) | Nur im Jahreslauf. |
| `AnschaffungAlsAusgabe` | Fehler | Anschaffung eines Wirtschaftsguts, deren Position zugleich als Ausgabe zählt | – | Nur im Jahreslauf. |
| `AnlageOhneAbschreibung` | Hinweis | technische Anlage mit Einnahmen, aber ohne Abschreibung im Jahr | – | Richtig für eine abgeschriebene Anlage; dann „bewusst so“. Nur im Jahreslauf. |
| `Grenze` | Fehler / Hinweis | Kleinunternehmergrenze bzw. Grenze der GSVG-Ausnahme (Einkünfte, Umsatz je eigener Hinweis) überschritten (Fehler) oder nahe (Hinweis), wie ihre Zähler sagen; die Regel sagt, was folgt (Befreiung endet mit Jahresende oder sofort; Ausnahme fällt weg, SVS melden) | Zähler der Rechnungen und der GSVG-Ausnahme | Wird „nahe“ zu „überschritten“ oder zu „sofort“, verfällt eine Entscheidung. Nur im Jahreslauf. |

## Demo

Die erfundene „Sonnenstrom Muster GesbR“ zeigt: den Vorschlag im Eingang mit einer schon gebuchten Belegnummer (`DubletteBelegnummer`), eine Netzrechnung November im Eingang (als Zeile der Übernahme der Beispieltabelle) mit 415,80 € statt 4,16 € (`BetragFaktor`, als Hinweis, weil die Beträge des Netzbetreibers schwanken), den Partner „Modul-Reinigung Beispiel e.U.“ neben „Modulreinigung Beispiel e.U.“ (`PartnerAehnlich`). Bestätigte Buchungen kommen nicht dazu; alle Zahlen der Demo bleiben.

## Offen

- **KI-Durchsicht** und „Im Chat klären“ (zweite Welle) über `IPruefhinweisgeber` und den Assistenten.
- **Jahresabschluss:** die Checkliste fragt „Prüflauf sauber“ erst nach dem Zusammenführen (`IPruefungService.StandAsync`).
- Stammdaten ohne Versionsfeld (Partner, Kategorie) gehen mit ihrem Inhalt in den Stand ein; eine Entscheidung zu einem Partner verfällt deshalb schon, wenn er umbenannt wird.
- Eine Entscheidung zu einer Buchung, die später gelöscht wird, bleibt in der Tabelle stehen, ohne angezeigt zu werden.
- **Bankspesen** bei „Beleg fehlt“ ausnehmen, sobald der Bankimport (Herkunft Bank) da ist (zweite Welle).
