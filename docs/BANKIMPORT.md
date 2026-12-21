# Bankimport und Abgleich

Stand 02.12.2026 · Arbeitspaket der Stufe 3 (Anforderungen D-01, D-03, D-06, D-10, C-15; D-02 vorbereitet).

Kontoauszüge eines Bankkontos des Mandanten werden eingelesen, ohne Dubletten gespeichert und Zeile für Zeile geklärt: einer Buchung zugeordnet, als Vorschlag in den Eingang gelegt, als neue Buchung erfasst oder als „kein Geschäftsfall“ markiert. **Zugeordnet oder gebucht wird nichts ohne einen Menschen** – auch ein eindeutiger Vorschlag wird bestätigt.

## 1. Dateien

Gelesen wird nach dem **Inhalt** der Datei, nie nach ihrem Namen (`BankauszugDatei`): ein PDF an seiner Signatur, sonst Text als CSV. Bilder, Archive und andere Dateien werden abgelehnt. Höchstens 5 MB. Eine Datei, die nicht passt, wird als Ganzes abgelehnt – mit Zeile oder Seite und dem, was erwartet war, nie mit dem Inhalt der Zeile – und nie halb gelesen.

### CSV aus „Mein ELBA“ (Hauptweg)

Ohne Kopfzeile, UTF-8 mit Byte-Order-Mark (Windows-1252 wird ebenfalls gelesen), Strichpunkt als Trenner, je Zeile sechs Spalten. Erfundenes Beispiel:

```
17.10.2026;"Zahlungsempfänger: Netzbetreiber Beispiel GmbH Zahlungsreferenz: NB-2026-109 IBAN Zahlungsempfänger: DE89370400440532013000 BIC Zahlungsempfänger: BSPLDEF1XXX Empfänger-Kennung: DE98ZZZ09999999999 Auftraggeberreferenz: NB-2026-109 Mandat: NB-0042, 02.01.2024";17.10.2026;-12,19;EUR;17.10.2026 06:05:59:003
```

| Spalte | Inhalt |
|---|---|
| 1 | Buchungsdatum `TT.MM.JJJJ` |
| 2 | Buchungstext in Anführungszeichen (siehe unten) |
| 3 | Valutadatum `TT.MM.JJJJ` |
| 4 | Betrag mit Dezimalkomma, zwei Nachkommastellen, negativ für Abgänge (Tausenderpunkte werden toleriert) |
| 5 | Währung; gelesen wird nur `EUR` |
| 6 | Zeitstempel der Bank `TT.MM.JJJJ hh:mm:ss:mmm` |

Anführungszeichen im Text sind verdoppelt (`""`), Strichpunkte und Zeilenumbrüche innerhalb der Anführungszeichen gehören zum Text. Leere Zeilen werden übersprungen, eine Zeile mit Spaltentiteln ebenso.

Der **Buchungstext** besteht aus beschrifteten Teilen; welche vorkommen, hängt von der Art der Zahlung ab:

- Gutschrift: `Auftraggeber:`, `Verwendungszweck:` oder `Zahlungsreferenz:`, `IBAN Auftraggeber:`, `BIC Auftraggeber:`, `Auftraggeberreferenz:`
- Lastschrift (SEPA): `Zahlungsempfänger:`, `Verwendungszweck:`/`Zahlungsreferenz:`, `IBAN Zahlungsempfänger:`, `BIC Zahlungsempfänger:`, `Empfänger-Kennung:` (Creditor-ID), `Auftraggeberreferenz:`, `Mandat:`
- Überweisung aus dem Online-Banking: ein Vorspann „Online Banking vom 20.10 um 08:41“, dann `Empfänger:`, `Zahlungsreferenz:`, `IBAN Empfänger:`, `BIC Empfänger:`
- Spesen, Zinsen, Kapitalertragsteuer: nur `Zahlungsreferenz:`

Ein Label zählt nur am Wortanfang und mit Doppelpunkt und Leerzeichen danach; ein Doppelpunkt in einer Referenz bleibt Teil von ihr. Der Text wird mit zusammengezogenen Leerzeichen gespeichert, die Teile daneben (`Buchungstext.Zerlegen`).

Der Dateiname, den ELBA vergibt, enthält die IBAN des Kontos. Er wird **nur** gelesen, um sie mit dem gewählten Konto zu vergleichen (eine fremde IBAN lehnt ab), und weder gespeichert noch protokolliert. Nennt eine CSV kein Konto (umbenannte Datei), sagt die Vorschau: „Die Datei nennt kein Konto – bitte prüfen, dass sie zum gewählten Konto gehört.“

### PDF-Umsatzliste aus „Mein ELBA“ (Ersatz)

Gelesen wird die Textschicht (PdfPig, Apache 2.0) über die Lage der Wörter (`ElbaPdf`): Jede Seite hat die Spaltentitel „Datum · Buchungstext · Valuta · Betrag“; eine Buchung beginnt mit ihrem Tag in der ersten Spalte und hat Valuta und Betrag mit „EUR“ in derselben Zeile; Zeilen darunter in der Textspalte setzen ihren Text fort (ein am Zeilenende getrenntes Label wie „Empfänger-“/„Kennung:“ wird wieder zusammengefügt). Monatsüberschriften, Kopf und Fuß der Seiten und Mitteilungen der Bank ohne Betrag (Zinssätze) werden übersprungen. Das PDF druckt den Namen der Gegenseite ohne Label; er wird als Gegenpartei genommen, wenn eine IBAN oder ein Mandat folgt.

Die letzte Seite nennt Kontostand davor und danach, Gutschriften und Lastschriften. Stimmen die gelesenen Zeilen damit nicht auf den Cent überein, wird das PDF abgelehnt („bitte CSV exportieren“). Nennt das PDF keinen solchen Block, sagt die Vorschau ausdrücklich „nicht gegengeprüft“, und eine Seite mit Text, aber ohne Spaltenkopf wird dann nicht übersprungen, sondern abgelehnt. Ein PDF mit mehr als 500 Seiten, mehr als 250.000 Wörtern oder über 20 Sekunden Lesezeit wird aufgegeben. Ohne Textschicht (Scan) oder mit einer Zeile, die keiner Regel folgt, ebenso – geraten wird nicht. Die Vorschau sagt bei jedem PDF: „Aus PDF gelesen – bitte Summe und Anzahl mit dem Auszug vergleichen.“ Den Weg über die Belegerkennung gibt es bewusst nicht.

## 2. Dubletten

Jede Zeile bekommt einen **Fingerabdruck** (`Bankfingerabdruck`): SHA-256 über Buchungsdatum, Valuta, Betrag, Währung, Text (Leerzeichen zusammengezogen), Zeitstempel der Bank und die laufende Nummer desselben Inhalts in der Datei. Er ist je Konto eindeutig (Index in der Datenbank).

- Derselbe Auszug zweimal, überlappende Zeiträume, ein späterer Auszug mit früheren Zeilen: jede bekannte Zeile wird wiedererkannt und nicht noch einmal gespeichert; ohne neue Zeile antwortet der Import „Nichts Neues“, sind nur fragliche Zeilen ausgelassen, „Nur fragliche Zeilen“.
- Zwei wirklich gleiche Zeilen eines Tages bekommen #1 und #2 und bleiben beide; enthielt ein früherer Auszug nur die erste, ist die zweite neu.
- **Fraglich** ist eine Zeile ohne exakten Treffer, wenn das Konto schon eine Zeile mit demselben Tag und Betrag hat, die keine Zeile dieser Datei exakt ist – etwa dieselbe Bewegung aus PDF und CSV (das PDF hat keinen Zeitstempel) oder ein Zeitstempel, den die Bank geändert hätte. Sie wird neben der vorhandenen gezeigt und nur übernommen, wenn die Person sie ankreuzt.

Die Vorschau speichert nichts und nennt die Prüfsumme der Datei. Der Import nimmt die Datei erneut entgegen und nur, wenn sie dieselbe Prüfsumme hat; er prüft unter einer Sperre je Konto (`sp_getapplock`) noch einmal und speichert in einer Transaktion. Gleichzeitige Importe warten aufeinander; der zweite findet die Zeilen des ersten.

`Bankimport` hält fest: wer, wann, Konto, Art (CSV/PDF), Prüfsumme, Zeitraum, Zahl der Zeilen, neu, schon vorhanden, fraglich und davon übernommen. Der Dateiname wird nicht gespeichert.

## 3. Abgleich

Vorschläge kommen von `IBankVorschlaggeber`; einzige Umsetzung sind derzeit die festen Regeln (`RegelVorschlaggeber` mit `Bankabgleich`). Ein Sprachmodell kann später als weiterer Vorschlaggeber daneben treten (D-02); es bekommt dieselben Grundlagen und darf ebenfalls nur vorschlagen.

**Wer ist die Gegenseite?** Zuerst eine IBAN des Geschäftspartners aus den Stammdaten, dann eine gelernte Regel, dann der Name (in Vergleichsform: Kleinbuchstaben, Umlaute ausgeschrieben; der kürzere Name mit mindestens zwei Wörtern im längeren, oder alle bedeutsamen Wörter des Partnernamens ohne Rechtsform).

**Welche Buchung?** Kandidaten sind bestätigte Buchungen, die über die Bank bezahlt sind, oder unbezahlte mit einem Zahlungsweg, der Bank werden kann (nicht storniert, kein Storno, nicht festgeschrieben, eine Rechnung noch offen; gemeldet zu sein ist kein Hindernis). **Bar, privat ausgelegt und Entnahme bezahlte Buchungen sind nie Kandidaten** (C-15), ebenso wenig eine stornierte Buchung, deren Storno keine Bankzeile hat (siehe „Storno“ in Abschnitt 4). Richtung: eine Einnahme kommt herein, eine Ausgabe geht hinaus, eine Gutschrift umgekehrt.

Wörter: Eine Bankzeile ist **ungeklärt** oder **geklärt**, eine Buchung **unbezahlt** oder **bezahlt**. Die Sätze des Servers halten sich daran; der Stand heißt in der API weiterhin `Offen`.

| Merkmal | Punkte |
|---|---|
| Betrag gleich dem noch unbezahlten Betrag | 50 (Summe einer Sammelzahlung 50, Teilbetrag 25) |
| Partner über IBAN oder Regel / über den Namen | 30 / 15 |
| Belegnummer steht im Text | 35 (je Buchung einer Sammelzahlung 10) |
| schon am selben Tag bezahlt / bis 7 Tage daneben | 20 / 10 |
| bis 30 Tage nach Beleg oder Fälligkeit / sonst im Fenster | 10 / 5 |

**Belegnummer im Text** wird überall gleich gesucht (`Belegnummern.ImText`, auch bei Sammelzahlungen, Rechnungsnummern und der Suche „Andere Buchung …“): führende Nullen, Leer- und Trennzeichen zählen nicht; eine Nummer nur aus Ziffern muss eine ganze Ziffernfolge des Textes sein oder – ab 6 Ziffern – deren Anfang (die Bank hängt oft das Datum ohne Leerzeichen an); gesucht wird nur eine Nummer mit mindestens 4 Zeichen und einer Ziffer. So findet „VT-77: 482915 30.10.2026/“ den Beleg `0000482915`; „Rechnung 1“ oder „Juni“ finden nichts.

Fenster: 20 Tage vor dem Belegdatum bis 120 Tage nach Beleg oder Fälligkeit; eine schon bezahlte Buchung bis 10 Tage neben ihrem Zahlungstag. **Weiter weg bezahlt** wird eine Buchung nur vorgeschlagen, wenn der Betrag genau ihr noch unbezahlter Betrag ist und entweder ihre Belegnummer im Text steht oder der Partner über IBAN oder Regel erkannt ist und die Zeile im Fenster des Belegs liegt (sonst kämen die gleichen Monatsbeträge früherer Monate). Dieser Vorschlag ist **nie eindeutig** und nennt beide Tage („laut Buchung bezahlt am …, laut Bank am … – n Tage auseinander, bitte prüfen“). **Eindeutig** heißt: genauer Betrag, mindestens 80 Punkte und 20 mehr als der nächste. Eindeutige Vorschläge lassen sich gesammelt bestätigen („Alle eindeutigen zuordnen“, alle oder keiner). Dabei schickt die Seite genau die gezeigten Buchungen mit; der Dienst ordnet nie etwas zu, das niemand gesehen hat (ohne Buchungen wird abgelehnt), und prüft nach jeder Zeile neu – zeigen zwei Zeilen dieselbe Buchung, wird der ganze Schritt abgelehnt.

- **Sammelzahlung:** 2 bis 6 unbezahlte Buchungen eines erkannten Partners, deren unbezahlte Beträge genau die Zeile ergeben; bei mehreren Kombinationen die mit den meisten Belegnummern im Text, dann die zeitlich engste – bleiben mehrere, sagt der Vorschlag es und ist nie eindeutig.
- **Saldo (Gutschrift und Gegenbuchung):** Passt keine Kombination in der Richtung der Zeile, dürfen Buchungen desselben Partners beide Richtungen haben, wenn ihre Beträge mit Vorzeichen genau die Zeile ergeben – etwa +80,00 und −17,14 für eine Zeile von +62,86. Dieselben Grenzen wie oben (höchstens 6 Buchungen aus den 14 nächsten im Fenster); ein Paar, das sich genau aufhebt, kommt nie hinein. Der Vorschlag ist nie eindeutig und nennt jede Buchung mit ihrem Betrag („GS-2026-0901: +80,00 €“). Beim Zuordnen bekommt jede Buchung ihren Teil in ihrer eigenen Richtung; nur eine einzelne Buchung muss das Vorzeichen der Zeile haben.
- **Teilzahlung:** weniger als der unbezahlte Betrag, nur wenn Partner über IBAN oder Regel oder die Belegnummer passen.
- **Rückbuchung:** eine frühere Zeile (bis 60 Tage) mit umgekehrtem Betrag und derselben Gegenseite (IBAN, sonst Mandat, sonst Name).
- **Kein Geschäftsfall:** eine gelernte Regel sagt es.
- **Neue Buchung:** passt keine Buchung, wird eine vorbereitet: Partner (erkannt), Kategorie (gelernte Regel, sonst aktive Vorlage des Partners und der Art, sonst Standardkategorie des Partners), Steuerschlüssel (Vorlage, sonst Partner), Beträge vom Regelwerk des Jahres aus dem Bruttobetrag geteilt, Belegnummer aus der Zahlungsreferenz – fehlt sie, „Bank“ und der Tag; die Auftraggeberreferenz wird nicht übernommen, weil sie je nach Zahler die Belegnummer oder nur eine Laufnummer der Überweisung ist –, Zahlungstag der Bank.
- **Zeilen der Bank ohne Beleg** (`Kontoabschluss`): Kontoführung und Spesen, Habenzinsen, Sollzinsen und KESt erkennt die Regel am Text einer Zeile ohne Gegenseite (keine IBAN, kein Auftraggeber oder Empfänger). Der Vorschlag „Neue Buchung“ sagt, was es ist. Partner ist – wenn keiner erkannt ist – der eine Geschäftspartner, dessen Name zum Banknamen des Kontos in den Stammdaten passt („bitte prüfen“). Kategorie: für Spesen und Sollzinsen nach Regel, Vorlage und Partner die **einzige** aktive Ausgabenkategorie, die im Jahr der Zeile der Zeile „Versicherungen, Gebühren und Zinsen“ (`VersicherungenGebuehrenZinsen`) der Einnahmen-Ausgaben-Rechnung zugeordnet ist; gibt es keine oder mehrere, wählt die Person. Für Habenzinsen und KESt schlägt die Anwendung weder Kategorie noch Steuerschlüssel vor (auch nicht aus Vorlage oder Partner der Bank, denn die gelten den Spesen): Ob und wie sie in die Bücher gehören (endbesteuerte Kapitalerträge), entscheidet die Person; „kein Geschäftsfall“ bleibt dafür offen.

## 4. Klären

Jeder Schritt läuft unter der Sperre des Kontos in einer Transaktion, nur auf einer offenen Zeile in der gelesenen Version.

- **Zuordnen:** legt `Bankzuordnung`en an (Zeile ↔ Buchung mit Betrag, n:m). Ist die Buchung damit voll bezahlt, wird die Zahlung über die **bestehenden Wege** gesetzt: `IBuchungService.UpdateAsync` mit neuem Zahlungsdatum und Zahlungsweg Bank, bei einer Rechnung `IRechnungService.ZahlungAsync` („bezahlt am“). Damit gelten alle Regeln der Bücher – abgeschlossenes Jahr, Jahr der Einnahmen-Ausgaben-Rechnung; ein gemeldeter Zeitraum sperrt nichts, die UVA zeigt dann den Unterschied zur Meldung (`docs/AENDERN-STATT-STORNO.md`). Lehnen die Bücher ab, ändert sich nichts.
- **Anderer Zahlungstag:** Eine schon über die Bank bezahlte Buchung behält ihren Tag, außer „Zahlungsdatum der Bank übernehmen“ ist gewählt (`zahlungsdatumUebernehmen`, Vorgabe `false` – ein anderer Tag verschiebt Zeiträume, das entscheidet die Person). Übernommen wird er nur, solange sich der Tag ändern lässt: keine als bezahlt bestätigte Rechnung (die wird bei der Rechnung geändert), nicht festgeschrieben, kein Storno und nicht storniert, und weder das Jahr der Buchung noch das des neuen Tages abgeschlossen (`IJahresabschlussService`-Auskunft über `Jahresabschluesse`). Ob das geht, sagt jeder Posten eines Vorschlags vorab (`zahlungsdatumUebernehmbar`), sein Hinweis nennt beide Tage und sonst den Grund. Geht es nicht, wird trotzdem zugeordnet, der Tag bleibt, und der Hinweis an der Zeile sagt das mit Grund („… der Tag der Buchung bleibt. Das Jahr 2026 ist abgeschlossen.“). Die Zuordnung merkt sich den vorigen Tag (`VorherZahlungsdatum`); Zurücknehmen stellt ihn wieder her.
- **Welches Datum?** Das **Buchungsdatum** der Bank: Zufluss ist die Gutschrift am Konto, als Abfluss gilt die Belastung (§ 19 EStG). Die Valuta ist ein Zinsdatum und wird nur angezeigt. Der Auftragstag einer eigenen Überweisung steht nicht im Auszug.
- **Teilzahlung:** Eine Buchung hat einen Zahlungstag; das Buchungsmodell bleibt. Teile werden einzeln zugeordnet, bezahlt ist die Buchung erst, wenn sie den vollen Betrag ergeben – am Tag der letzten Zeile. Liegen die Teile in verschiedenen Voranmeldungszeiträumen oder Jahren, wird abgelehnt: Bei Istbesteuerung und in der Einnahmen-Ausgaben-Rechnung zählt jeder Teil mit seinem Zufluss, also muss die Buchung in eine je Zahlung geteilt werden. Rechnungen kennen keine Teilzahlung; eine Rechnung wird erst mit dem vollen Betrag „bezahlt am“.
- **Vorschlag in den Eingang:** `IVorschlagService.ProposeAsync` mit Herkunft `Bank` und Bezeichnung „Bank <Konto>“. Fehlt Partner, Kategorie oder Steuerschlüssel, wird nichts gespeichert; die Seite öffnet stattdessen das Buchungsformular vorbefüllt. Wird der Vorschlag im Eingang bestätigt, gilt die Zeile als zugeordnet – mit „bitte ansehen“, wenn er dort mit anderem Betrag, Tag oder Zahlungsweg bestätigt wurde; wird er abgelehnt, ist sie wieder ungeklärt.
- **Buchung erfassen:** über `IBuchungService.CreateAsync` (bestätigt durch die Person), bezahlt am Tag der Zeile über die Bank, Bruttobetrag gleich dem Betrag der Zeile; Buchung und Zuordnung in einer Transaktion.
- **Kein Geschäftsfall:** Privat (Entnahme oder Einlage), Umbuchung, Sonstiges, mit Notiz.
- **Rückbuchung:** beide Zeilen werden als Paar „kein Geschäftsfall, Rückbuchung“ markiert. Hatte die frühere Zeile eine Zahlung gesetzt, wird sie über die Bücher zurückgenommen – auch eine gemeldete; nur im abgeschlossenen Jahr wird abgelehnt.
- **Merken:** beim Zuordnen, beim Vorschlag, beim Erfassen und bei „kein Geschäftsfall“ entsteht eine `Bankregel` für das Merkmal der Zeile (IBAN der Gegenseite, sonst ihr Name, sonst die Referenz) → Partner mit Kategorie und Art, oder kein Geschäftsfall mit Grund. Je Merkmal eine Regel; erneutes Lernen ersetzt sie. Regeln sind in einer Liste einsehbar und löschbar (das Protokoll behält sie). Einen Geschäftspartner oder eine Kategorie, die eine Regel vorschlägt, kann man erst nach der Regel löschen; die Ablehnung nennt die Regel als Grund. Eine Regel füllt nur Vorschläge.
- **Zurücknehmen:** solange nichts eines abgeschlossenen Jahres (festgeschrieben) daran hängt; eine gemeldete Zahlung geht zurück wie jede andere, die UVA zeigt den Unterschied zur Meldung. Eine gesetzte Zahlung wird über die Bücher auf den vorigen Stand gebracht (bei einer Rechnung „Zahlung zurücknehmen“), ein wartender Vorschlag im Eingang abgelehnt. Hat eine spätere Zeile die Zahlung einer Teilzahlung vervollständigt, geht zuerst jene zurück. Eine aus der Zeile erfasste Buchung bleibt bestehen; der Hinweis an der Zeile sagt das und dass sie in der Buchungsliste geändert oder gelöscht wird. **Im Eingang bestätigt:** Auch eine Zeile, deren Vorschlag im Eingang bestätigt wurde, lässt sich zurücknehmen, solange die Buchung noch geändert werden darf (nicht festgeschrieben, ihr Jahr nicht abgeschlossen – gemeldet zu sein hindert nicht). Zurückgenommen wird nur die Zuordnung: Die Buchung bleibt wie bestätigt, bezahlt am Tag der Zeile – also „bezahlt, von Hand erfasst“ –, und die Zeile ist wieder ungeklärt; der Hinweis sagt das vorher. Sonst lehnt der Schritt mit einem Satz ab (festgeschrieben oder abgeschlossenes Jahr: korrigiert wird im offenen Jahr). `BuchungBankzeile.zuruecknehmbar` folgt derselben Regel. Hat eine andere Zeile die Zahlung einer Teilzahlung vervollständigt, geht zuerst jene zurück – auch wenn beide im selben Schritt zugeordnet wurden. Teile auf anderen Konten zählen mit ihrem eigenen Tag.
- **An der Buchung:** Jede Buchung nennt ihre Bankzeilen (`BuchungView.Bankzeilen`, in der Jahresliste wie beim Lesen einer einzelnen): je Zuordnung die Zeile mit Konto (Bezeichnung wie auf der Bankseite), Tag, Text und dem Teil, der zu dieser Buchung gehört, im Vorzeichen des Kontos – bei einer Sammelzahlung jede Buchung ihren Teil, bei einer Teilzahlung alle Zeilen. Dazu die Zeile, aus der ein Vorschlag gemacht wurde, wartend wie bestätigt, mit ihrem ganzen Betrag. Ob „Zurücknehmen“ jetzt angeboten wird, folgt derselben Regel wie auf der Bankseite. Gelesen wird für die ganze Liste auf einmal, innerhalb des geöffneten Mandanten. Eine Zeile, die wieder als ungeklärt gilt, steht bei keiner Buchung.
- **Storno:** (nur noch für Buchungen eines abgeschlossenen Jahres und bestehende Paare; im offenen Jahr wird geändert oder gelöscht, und eine gelöschte Buchung macht ihre Zeile von selbst wieder ungeklärt.) Wird eine Buchung storniert und hat ihr Storno keine eigene Bankzeile, ist das Paar aus den Büchern verschwunden („aufgehoben“). Eine Zeile, deren zugeordnete Buchungen **alle** aufgehoben sind, gilt dann als **ungeklärt** – entschieden bei jedem Lesen in `BankStaende.Stand` (auch für Zeilen, die vor dieser Regel zugeordnet wurden; keine Datenmigration) – mit dem Hinweis „Die zugeordnete Buchung … wurde storniert; die Zeile ist wieder ungeklärt und kann neu zugeordnet werden.“ Die aufgehobene Buchung ist kein Kandidat mehr; beim neuen Zuordnen verschwindet die alte Zuordnung. Kam das Geld zurück, wird die Rückzahlungszeile entweder dem Storno zugeordnet (dann ist das Storno eine echte Rückzahlung, die Buchung nicht mehr aufgehoben, und beide Zeilen bleiben zugeordnet) oder beide Zeilen werden als Rückbuchung gepaart. **Teilweise storniert** (eine Sammelzahlung, von der nur eine Buchung storniert ist): Die Zeile bezahlt die übrigen weiter und bleibt als Ganzes zugeordnet; der Hinweis nennt die stornierte Buchung und rät, zum neuen Verteilen zurückzunehmen und neu zuzuordnen. Zurücknehmen lässt die Zahlung einer stornierten Buchung unangetastet (ihr Storno spiegelt sie) und prüft dafür auch nicht, ob sie gemeldet ist.

## 5. Offene Posten und Startseite

Je Konto für die Tage, die importierte Auszüge tatsächlich abdecken – je Import der im PDF genannte Zeitraum, bei einer CSV die Tage der ersten bis letzten Zeile; Lücken zwischen Auszügen zählen nicht: Bankzeilen ohne Klärung und bestätigte Buchungen mit Zahlungsweg Bank und Zahlungstag in diesen Tagen, denen noch keine Zeile (voll) zugeordnet ist. Bar, privat ausgelegt und Entnahme zählen nie (C-15), ebenso wenig ein Storno und eine aufgehobene (stornierte) Buchung. „Was ist zu tun?“ nennt „Bankzeilen zu klären“ (`OffenePunkteView.Bankzeilen`), sobald ein Auszug importiert ist.

## 6. Daten

`Bankimport`, `Bankbewegung` (je Konto; Daten der Zeile, Teile, Fingerabdruck, Stand offen / zugeordnet / im Eingang / kein Geschäftsfall mit Grund und Notiz, Rückbuchungspartner, wer und wann), `Bankzuordnung` (Buchung ohne Fremdschlüssel, damit ein abgelehnter Vorschlag gelöscht werden kann; ob und welche Zahlung der Schritt gesetzt hat), `Bankregel`. Alles je Mandant (`IMandantOwned`), im Änderungsprotokoll mit allen Feldern außer dem Fingerabdruck, in der Sicherung (T10). Migration `AddBankimport` (nur hinzufügend; die Bankkonten bekommen einen eindeutigen Schlüssel aus Mandant und Kennung, der den bisherigen Index ersetzt).

API unter `/api/mandanten/{mandantId}/bank/…` (Liste im Endpunktverzeichnis), Seite `/m/<Mandant>/bank`, Menüpunkt „Bank“ bei Gewinnermittlung. Felder, die der Abgleich dazu bekommen hat (nur hinzufügend, keine Migration): `BankVorschlagPosten.zahlungsdatumUebernehmbar` (boolean, siehe „Anderer Zahlungstag“). Unverändert: `zahlungsdatumUebernehmen` beim Zuordnen (Vorgabe `false`); bei mehreren `posten` darf jeder `betrag` die Richtung seiner Buchung haben. Was eine Zeile der Bank ist (Spesen, Zinsen, KESt), steht als Satz in `begruendung`.

## 7. Demo

„Sonnenstrom Muster GesbR“, Firmenkonto: ein erfundener Auszug Oktober/November 2026 (`Infrastructure/Bank/demo-auszug.csv`): zwei Zeilen geklärt, eine Sammelzahlung der beiden September-Gutschriften (eindeutig), die noch offene Telefonrechnung, ein Einkauf aus Deutschland, eine Lastschrift mit Rücklastschrift und zweitem Einzug, eine Privatentnahme mit gelernter Regel, die Netzrechnung Oktober ohne Buchung und die Zahlung der offenen Rechnung. Zum Hochladen gibt es `Web/src/bank/beispiel-auszug.csv` (November, überlappend: drei Zeilen schon vorhanden, zwei neu – eine Sammelgutschrift ohne Buchung und Bankspesen, für die Partner und Kategorie zu wählen sind).

Die Gegenkonten in Demo, Beispielauszug, Tests und dieser Beschreibung haben erfundene IBAN auf den offensichtlich erfundenen Bankleitzahlen `00000` (AT) bzw. `00000000` (DE) mit gültiger Prüfziffer und erfundene BIC (`BSPL…`). Das eigene Konto ist das Dokumentationsbeispiel `AT61 1904 3002 3457 3201`; der Netzbetreiber trägt wie im Demo-Seed das deutsche Dokumentationsbeispiel.

## 8. Grenzen und Offenes

- Nur „Mein ELBA“ und nur Euro-Konten. Ob ELBA den Zeitstempel bei späteren Exporten gleich lässt, ist an einem einzigen Muster nicht zu prüfen; ändert er sich, werden die Zeilen „fraglich“ statt verdoppelt.
- Bei mehreren Konten zählt eine Buchung mit Zahlungsweg Bank als offener Posten, solange keine Zeile irgendeines Kontos sie deckt; die Buchung nennt ihr Konto nicht.
- Den Stammdaten fehlt für die Zeilen der Bank: ein Merkmal „Privatkonto“ am Bankkonto (dann würde für solche Zeilen gar nichts vorgeschlagen; jetzt bleibt „kein Geschäftsfall“ mit gelernter Regel), eine feste Verbindung vom Bankkonto zum Geschäftspartner der Bank (jetzt über den Banknamen, nur wenn genau ein Partner passt) und eine eigene Auswertungszeile nur für Bankspesen (die Zeile „Versicherungen, Gebühren und Zinsen“ trägt auch Versicherungen; hat ein Mandant dort mehrere Kategorien, wählt die Person). Habenzinsen und KESt haben keine eigene Kategorie-Art.
- Eine schon bezahlte Rechnung behält ihren Tag; ihn zu ändern geht über die Rechnung.
- Teilzahlungen über Zeiträume verlangen das Teilen der Buchung von Hand.
- Ein Storno ist nur Kandidat, wenn es schon über die Bank bezahlt ist (die Bücher setzen die Zahlung eines Stornos nur über eine Rechnung).
- Offen: KI-Vorschläge (D-02, zweite Welle), Privatkonto mit Verwerfen nicht relevanter Zeilen (D-08), Postfach.
