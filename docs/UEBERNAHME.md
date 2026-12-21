# Übernahme aus den Quartalsmappen

Bis zum Start der Anwendung wurde die Umsatzsteuervoranmeldung in Excel geführt: eine Mappe je Quartal mit den Einnahmen (Gutschriften des Stromabnehmers je Anlage und Monat, ohne Umsatzsteuer), den Ausgaben mit Vorsteuer und ein paar Summen. Arbeitspaket S1-11 übernimmt die schon gemeldeten Quartale 2026 aus diesen Mappen und zeigt, dass das Ergebnis mit ihnen übereinstimmt.

Das geschieht in zwei Teilen:

1. **Das Werkzeug `hb-uebernahme`** (`tools/HumerBuchhaltung.Uebernahme`) läuft einmal lokal, liest die Mappen eines Jahres und schreibt **eine Übergabedatei** (JSON). Es prüft dabei jede Zeile und vergleicht die Summen der Mappe mit seinen eigenen.
2. **Die Anwendung** nimmt die Übergabedatei auf der Seite „Übernahme“ entgegen, legt ihre Zeilen als Vorschläge in den Eingang und vergleicht jedes Quartal mit den Mappen (siehe unten).

Die Mappen und die Übergabedatei enthalten echte Namen und Beträge. Sie liegen **außerhalb des Repositorys**, zum Beispiel in `D:\Src\eingabe_ausgaben_software\privat\`, und kommen nie hinein.

## Aufruf

```powershell
dotnet run --project tools/HumerBuchhaltung.Uebernahme -- read --year 2026 --folder "<Ordner mit den Mappen>"
dotnet run --project tools/HumerBuchhaltung.Uebernahme -- read --year 2026 --folder "<Ordner mit den Mappen>" --target D:\Src\eingabe_ausgaben_software\privat\uebernahme-2026.privat.json
```

| Option | Bedeutung |
|---|---|
| `--year` | Das Jahr. Gelesen werden alle Mappen im Format `.xlsx` im Ordner, deren Name ein Quartal dieses Jahres nennt, etwa „… 2.Quartal 26.xlsx“. Andere Dateien werden mit Grund als übersprungen gemeldet. |
| `--folder` | Der Ordner mit den Mappen. Sie werden nur gelesen, nie verändert. |
| `--target` | Wohin die Übergabedatei geschrieben wird. Ohne diese Option schreibt das Werkzeug nichts und zeigt nur den Bericht – so lässt es sich gefahrlos ausprobieren. |
| `--overwrite` | Eine bestehende Übergabedatei ersetzen. Ohne diese Option wird nichts überschrieben. |
| `--details` | Zeigt zusätzlich jede Buchung und den Inhalt jeder nicht zugeordneten Zeile. |

Regeln:

- Das Werkzeug schreibt ausschließlich die Zieldatei, legt keine Ordner an und lässt die Mappen unverändert.
- Es **weigert sich, in ein Repository zu schreiben**: Liegt das Ziel in einem Ordner, der selbst oder dessen übergeordneter Ordner einen `.git`-Ordner, eine `.git`-Datei (Arbeitskopie) oder `HumerBuchhaltung.slnx` enthält, bricht es ab.
- Der Name der Übergabedatei sollte `.privat.` enthalten; solche Dateien lehnt der PR-Build ab, falls eine je in die Nähe des Repositorys gerät.
- Der Bericht auf der Konsole zeigt ohne `--details` **nur Anzahlen, Summen und Zeilenverweise** (`Tabelle1!14`), keine Namen und Texte. Die Konsole kann bei einer Bildschirmfreigabe sichtbar sein.

Rückgabewerte:

| Wert | Bedeutung |
|---|---|
| 0 | Gelesen (und geschrieben); alle Zeilen zugeordnet, alle vergleichbaren Summen stimmen. |
| 1 | Fehlgeschlagen, nichts geschrieben – etwa wenn Dateiname und Daten einer Mappe verschiedene Quartale nennen oder zwei Mappen dasselbe Quartal. |
| 2 | Falsch aufgerufen oder abgelehnt (Ziel im Repository, Ziel existiert schon). |
| 3 | Gelesen (und geschrieben), aber es gibt nicht zugeordnete Zeilen oder Summen der Mappe, die von denen des Werkzeugs abweichen. Das ist ein Befund zum Ansehen, kein Grund, die Datei zurückzuhalten. |

## Was das Werkzeug liest

Die Mappen sind nicht einheitlich: Überschriften und Blöcke stehen in jedem Quartal in anderen Zeilen, Summenformeln erfassen mal mehr und mal weniger Zeilen, eine Mappe trägt die Überschrift eines anderen Quartals. Das Werkzeug erkennt den Aufbau deshalb am Inhalt, nicht an festen Zeilen. Jede Zeile jedes Blatts endet genau an einer von drei Stellen: als **Buchung**, als **erkannte Zeile** (Überschrift, Abschnitt, Kopfzeile, Summe, Hilfsformel) oder in der Liste **„nicht zugeordnet“** mit Grund. Leere Zeilen werden gezählt. Nichts fällt stillschweigend weg.

- **Quartal:** Es entscheiden der Dateiname und die Daten in der Mappe. Nennen sie verschiedene Quartale, bricht das Werkzeug ab. Die Überschrift wird nur geprüft; passt sie nicht, steht das als Hinweis `UeberschriftFalsch` beim Quartal.
- **Abschnitte:** Eine Zeile, die nur „PV-Anlage …“ (oder „Anlage …“, „Einnahmen“) enthält, beginnt einen Block Einnahmen; ihr Text wird als `anlage` mitgegeben. „Ausgaben“ beginnt die Ausgaben, „Eigenleistung“ die Eigenleistungen der Beteiligten.
- **Spalten:** Steht eine Kopfzeile da (Datum, Name, Art, netto, MWSt-Satz, MWSt, auch Brutto), gilt sie für den Block, in beliebiger Reihenfolge und Lage. Ohne Kopfzeile gilt die Reihenfolge der Mappen, gezählt ab der Datumsspalte: Datum, Partner, Text, Netto, bei Ausgaben Satz und Umsatzsteuer.
- **Buchungen:** Eine Zeile mit Datum und Betrag in einem Abschnitt. Datum und Betrag dürfen auch als Text in der Zelle stehen („17.03.2026“, „1.234,56 €“); das wird vermerkt.
- **Datum:** Die Mappen haben je Zeile ein Datum. Es ist das **Zahlungsdatum** – gebucht wird nach dem Zufluss und Abfluss, und die Daten sind die der Bank (Gutschriften am Monatsende, Netzkosten am Abbuchungstag). Es steht in `zahlungsdatum` und vertritt zugleich das Belegdatum; `belegdatumAusZahlungsdatum: true` sagt das jeder Buchung dazu.
- **Leistungszeitraum:** Bei Einnahmen aus dem Text: „Dez 23“, „MAI 24“, „LieferungApril 24“, „Okto-Dez23“, „Jän - März 2024“, „Qu324“ (drittes Quartal 2024). Ein Monat ohne Jahr bekommt das Jahr des folgenden Monats im Text, sonst das letzte passende vor der Zahlung. Nennt der Text daneben weitere Jahreszahlen, steht `unklar: true` und der Hinweis `LeistungszeitraumUnklar`.
- **Steuerschlüssel:** Einnahmen ohne Umsatzsteuer bekommen `RC` (Übergang der Steuerschuld, Kennzahlen 000 und 021). Bei Ausgaben entscheidet, welcher Satz des Regelwerks des Jahres zu den Beträgen passt: Netto mal Satz ergibt die Umsatzsteuer der Mappe auf einen Cent genau. Ohne Umsatzsteuer gilt `VSt0`. Der Satz in der Mappe entscheidet nur bei Gleichstand und wird sonst geprüft. Maßgeblich bleibt die Umsatzsteuer der Mappe; die gerechnete steht als `umsatzsteuerGerechnet` daneben.
- **Brutto:** Die Mappen haben keine Bruttospalte; Brutto ist Netto plus Umsatzsteuer. Gibt es doch eine, wird sie geprüft.
- **Rundung:** Jeder Betrag wird auf Cent gerundet (kaufmännisch). Hatte er echte weitere Nachkommastellen, steht `BetragGerundet` dabei; die Ungenauigkeit von Gleitkommazahlen (0,1 + 0,2) zählt nicht.
- **Formeln:** Übernommen wird der in der Mappe gespeicherte Wert – das, was die Familie gesehen und gemeldet hat. Das Werkzeug rechnet jede Formel zusätzlich neu; weicht das Ergebnis ab, steht `FormelNeuberechnungWeichtAb` dabei, lässt sie sich nicht rechnen, `FormelNichtPruefbar`.
- **Datumsformate:** Auch Daten in Formaten wie „Monat-Jahr“ werden als Datum gelesen, ebenso Mappen, die (wie manche ältere) ab 1904 zählen.
- **Summen der Mappe:** Was eine Summe bedeutet, ergibt sich aus dem, was sie zusammenzählt: eine Summenformel über die Nettospalte der Einnahmen ist „Einnahmen netto“, über die Steuerspalte der Ausgaben die Vorsteuer – auch wenn daneben „FA Zahllast“ steht. Eine Summe, nach der noch Zeilen derselben Art folgen, ist eine Zwischensumme und wird mit ihren Zeilen verglichen, jede andere mit dem ganzen Quartal. Erfasst eine Formel nicht alle Zeilen ihrer Art oder auch eine andere Summe, steht das dabei. Eine Formel ohne eigenen Wert (etwa die Summe zweier leerer Zellen) gilt als Hilfsformel.
- **Storno:** Eine negative Zeile ist das Storno genau einer früheren Zeile, wenn Art, Block, Partner und Leistungszeitraum gleich sind und der Betrag genau umgekehrt ist – auch über Quartalsgrenzen. Dann zeigen `stornoVon` und `storniertDurch` aufeinander; die danach neu ausgestellte Gutschrift für denselben Zeitraum bekommt `ersetzt`. Gibt es kein oder mehr als ein mögliches Original, wird nichts verknüpft; die Zeile bleibt eine eigene Buchung mit Hinweis.
- **Doppelte Zeilen:** Zeilen mit gleichem Datum, Partner, Text und Betrag – auch in verschiedenen Quartalen – bekommen `MoeglichesDuplikat`. Ausgaben mit gleichem Tag und Partner bekommen `GleicherTagUndPartner`: vielleicht ein Beleg mit mehreren Positionen.

## Aufbau der Übergabedatei

JSON in UTF-8. Ein gekürztes Beispiel mit erfundenen Daten:

```json
{
  "format": "humer-buchhaltung/uebernahme",
  "formatVersion": 1,
  "jahr": 2026,
  "erstelltAm": "2026-11-30T08:00:00+00:00",
  "werkzeug": "hb-uebernahme 0.1.0",
  "datumsrolle": "Zahlungsdatum",
  "quartale": [
    {
      "quartal": 3,
      "zeitraum": "2026-Q3",
      "von": "2026-07-01",
      "bis": "2026-09-30",
      "quelle": { "datei": "USTVoranmeldung 3.Quartal 26.xlsx", "sha256": "9f2c…", "blaetter": ["Tabelle1"] },
      "ueberschrift": { "quelle": { "blatt": "Tabelle1", "zeile": 1 }, "text": "Umsatzsteuervoranmeldung 2.Quartal 2026", "quartal": 2, "jahr": 2026, "passtZurDatei": false },
      "buchungen": [
        {
          "key": "2026-Q3/Tabelle1/10",
          "quelle": { "blatt": "Tabelle1", "zeile": 10 },
          "abschnitt": "Einnahmen",
          "anlage": "PV-Anlage Musterwiese",
          "art": "Einnahme",
          "partner": { "name": "Strom Muster AG", "normalisiert": "strom muster ag" },
          "belegnummerVorschlag": "Übernahme 3/2026 Z10",
          "belegdatum": "2026-08-05",
          "belegdatumAusZahlungsdatum": true,
          "leistungsdatum": "2026-05-31",
          "leistungszeitraum": { "von": "2026-05-01", "bis": "2026-05-31", "unklar": false, "mehrereMonate": false },
          "zahlungsdatum": "2026-08-05",
          "positionen": [
            { "bezeichnung": "Stromerzeugung Mai 26 Storno", "steuerschluessel": "RC", "netto": -310.05, "umsatzsteuer": 0, "brutto": -310.05, "umsatzsteuerGerechnet": 0 }
          ],
          "storno": { "stornoVon": "2026-Q2/Tabelle1/9" },
          "hinweise": [
            { "code": "StornoErkannt", "stufe": "Info", "text": "Storno einer früheren Zeile: …", "bezug": ["2026-Q2/Tabelle1/9"] }
          ]
        },
        {
          "key": "2026-Q3/Tabelle1/24",
          "quelle": { "blatt": "Tabelle1", "zeile": 24 },
          "abschnitt": "Ausgaben",
          "art": "Ausgabe",
          "partner": { "name": "Baumarkt Beispiel KG", "normalisiert": "baumarkt beispiel kg" },
          "belegnummerVorschlag": "Übernahme 3/2026 Z24",
          "belegdatum": "2026-08-09",
          "belegdatumAusZahlungsdatum": true,
          "zahlungsdatum": "2026-08-09",
          "positionen": [
            { "bezeichnung": "Befestigungsmaterial", "steuerschluessel": "VSt20", "netto": 45.50, "umsatzsteuer": 9.10, "brutto": 54.60, "satzLautMappe": 20, "umsatzsteuerGerechnet": 9.10 }
          ],
          "hinweise": []
        }
      ],
      "kontrollsummen": [
        {
          "quelle": { "blatt": "Tabelle1", "zeile": 31 },
          "zelle": "B31",
          "bezeichnung": "FA Zahllast:",
          "formel": "SUM(F23:F29)",
          "bedeutung": "Vorsteuer",
          "art": "Quartalssumme",
          "wert": 14.50,
          "berechnet": 14.50,
          "differenz": 0,
          "stimmt": true,
          "hinweise": []
        }
      ],
      "berechnet": { "buchungen": 11, "einnahmen": 7, "ausgaben": 4, "eigenleistungen": 0, "einnahmenNetto": 690.55, "ausgabenNetto": 167.50, "vorsteuer": 14.50, "eigenleistungNetto": 0 },
      "erkannteZeilen": [
        { "quelle": { "blatt": "Tabelle1", "zeile": 1 }, "art": "Ueberschrift", "text": "Umsatzsteuervoranmeldung 2.Quartal 2026" }
      ],
      "nichtZugeordnet": [
        { "quelle": { "blatt": "Tabelle1", "zeile": 14 }, "grund": "OhneDatumUndBetrag", "text": "In der Zeile steht Text, aber weder Datum noch Betrag.", "zellen": { "B14": "Strom Muster AG", "C14": "Stromerzeugung Februar 26" } }
      ],
      "leereZeilen": 20,
      "hinweise": [
        { "code": "UeberschriftFalsch", "stufe": "Pruefen", "text": "Die Überschrift der Mappe nennt ein anderes Quartal oder Jahr; …", "bezug": ["Tabelle1!1"] }
      ]
    }
  ]
}
```

### Felder einer Buchung

Eine Buchung entspricht `BuchungData` ohne Kennungen; Partner, Kategorie und Anlage stehen mit Namen da, weil die Mappen keine anderen kennen.

| Feld | Bedeutung |
|---|---|
| `key` | Eindeutig in der Datei (`Zeitraum/Blatt/Zeile`); Storno und Duplikate verweisen darüber. |
| `quelle` | Blatt und Zeile der Mappe, wie Excel sie zeigt. |
| `abschnitt` | `Einnahmen`, `Ausgaben` oder `Eigenleistung`. |
| `anlage` | Die Abschnittsüberschrift des Einnahmenblocks, sonst leer. |
| `art` | `Einnahme` oder `Ausgabe` (Eigenleistung: `Ausgabe`). |
| `partner` | Name wie in der Mappe und eine Form zum Abgleich (Kleinbuchstaben, Umlaute ausgeschrieben, ohne Satzzeichen). Fehlt bei Eigenleistung. |
| `belegnummer` | Nur wenn die Mappe eine hat (die heutigen haben keine). |
| `belegnummerVorschlag` | Ersatz, wenn es keine gibt: „Übernahme 3/2026 Z10“ (bei mehreren Blättern mit Blattname). |
| `belegdatum`, `belegdatumAusZahlungsdatum` | Siehe „Datum“ oben. |
| `leistungsdatum`, `leistungszeitraum` | Letzter Tag und ganzer Zeitraum, den der Text nennt; nur bei Einnahmen. |
| `zahlungsdatum` | Das Datum der Zeile. |
| `notiz` | Weiterer Text der Zeile, bei Eigenleistung die Berechnung. |
| `positionen` | Je Zeile eine Position: `bezeichnung`, `steuerschluessel` (leer, wenn keiner passt), `netto`, `umsatzsteuer`, `brutto`, `satzLautMappe`, `umsatzsteuerGerechnet`, `bruttoLautMappe`. |
| `storno` | `stornoVon`, `storniertDurch`, `ersetzt`, `ersetztDurch` – jeweils ein `key`. |
| `hinweise` | Was beim Lesen aufgefallen ist (Tabelle unten). |

`zahlungsweg` und Kategorie stehen nicht in den Mappen und fehlen deshalb.

### Hinweise

`stufe` ist `Pruefen` (vor dem Bestätigen ansehen) oder `Info`. `text` ist der Satz, den die Anwendung zeigt.

| Code | Stufe | Wann |
|---|---|---|
| `DatumAusserhalbQuartal` | Prüfen | Das Datum liegt nicht im Quartal der Mappe. |
| `MoeglichesDuplikat` | Prüfen | Gleiche Zeile an anderer Stelle, auch in einem anderen Quartal. |
| `StornoOhneOriginal`, `NegativerBetrag` | Prüfen | Negativer Betrag ohne eindeutiges Original. |
| `UStPasstZuKeinemSatz`, `SatzspalteWeichtAb`, `SatzOhneUmsatzsteuer`, `UmsatzsteuerFehlt`, `UStBeiEinnahme`, `BruttoWeichtAb` | Prüfen | Beträge und Steuersatz passen nicht zusammen. |
| `LeistungszeitraumUnklar` | Prüfen | Der Text nennt neben dem Zeitraum weitere Jahreszahlen. |
| `Eigenleistung` | Prüfen | Arbeit der Beteiligten; gehört zu einer nicht ansetzbaren Kategorie. |
| `PartnerFehlt`, `VerbundeneZelle`, `ZeileAusgeblendet`, `BetragGerundet`, `FormelNeuberechnungWeichtAb` | Prüfen | Wie benannt. |
| `StornoErkannt`, `Neuausstellung` | Info | Verknüpfung siehe `storno`. |
| `UStCentDifferenz` | Info | Umsatzsteuer um einen Cent anders als gerechnet; maßgeblich ist der Beleg. |
| `GleicherTagUndPartner` | Info | Vielleicht ein Beleg mit mehreren Positionen. |
| `DatumAusText`, `BetragAusText`, `BetragAusFormel`, `FormelNichtPruefbar`, `TextFehlt`, `LeistungszeitraumFehlt` | Info | Wie benannt. |
| `UeberschriftFalsch` | Prüfen | Beim Quartal: Überschrift nennt ein anderes Quartal. |
| `UeberschriftFehlt` | Info | Beim Quartal: keine Überschrift gefunden. |
| `BereichUnvollstaendig`, `BereichEnthaeltSumme`, `SummeWeichtAb` | Prüfen | Bei einer Kontrollsumme. |

### Kontrollsummen und nicht zugeordnete Zeilen

`kontrollsummen` sind die Summen, die die Mappe selbst ausweist, mit `bedeutung` (`EinnahmenNetto`, `AusgabenNetto`, `Vorsteuer`, `Eigenleistung`, `Unbekannt`), `art` (`Quartalssumme`, `Zwischensumme`), dem Wert der Mappe, dem Wert des Werkzeugs (`berechnet`), `differenz` und `stimmt`. Bei `Unbekannt` wird nicht verglichen. `berechnet` beim Quartal sind die Summen des Werkzeugs aus seinen Buchungen – nur Summen, keine Kennzahlen: die UVA rechnet der Fachkern der Anwendung.

`nichtZugeordnet` nennt je Zeile `grund` (`AusserhalbAbschnitt`, `OhneDatum`, `OhneBetrag`, `OhneDatumUndBetrag`, `BetragNichtLesbar`, `DatumNichtLesbar`, `UnbekannteZeile`), einen Satz dazu und den Inhalt der Zellen, damit in der Anwendung jemand entscheiden kann.

## Nur `.xlsx`

Das Werkzeug liest ausschließlich Mappen im Format `.xlsx`, mit ClosedXML – derselben Bibliothek, die auch die Exporte schreibt. Alte `.xls`-Mappen werden vorher in Excel geöffnet und als `.xlsx` gespeichert („Speichern unter“ → „Excel-Arbeitsmappe“). Liegt im Ordner noch eine `.xls`, wird sie mit dem Hinweis „bitte in Excel als .xlsx speichern“ übersprungen; liegen `.xls` und `.xlsx` desselben Quartals nebeneinander, wird die `.xlsx` gelesen und die `.xls` nur als übersprungen gemeldet. Gibt es ein Quartal nur als `.xls`, fehlt es in der Übergabedatei: Der Bericht sagt das in einer eigenen Zeile („MISSING“), und das Werkzeug endet mit Rückgabewert 3.

## In der Anwendung: Seite „Übernahme“

Die Seite liegt beim Mandanten unter „Übernahme“ (`/m/<Mandant>/uebernahme`). Gebucht wird dort nichts: Jede Zeile wird ein Vorschlag im Eingang und zählt erst, wenn eine Person ihn bestätigt.

1. **Datei wählen.** Die Übergabedatei (höchstens 5 MB). Sie wird sofort geprüft – Format, Version, ein Jahr mit Regelwerk, jede Zeile und jeder Betrag (Netto plus Umsatzsteuer ergibt Brutto auf den Cent, Steuerschlüssel aus dem Regelwerk des Jahres, höchstens 2.000 Zeilen). Fehler nennen Quartal und Zeile der Mappe und sagen, was zu tun ist.
2. **Probelauf.** Je Quartal jede Zeile mit Status: *neu*, *schon übernommen*, *geändert seit der Übernahme* oder *nicht übernommen* (Eigenleistung: eigene Arbeitszeit ist keine Ausgabe). Dazu die Hinweise der Mappe, die Zeilen, die das Werkzeug nicht zuordnen konnte, und die Summen der Mappe. Gespeichert wird nichts.
3. **Zuordnen.** Einmal je Partnername der Datei: ein bestehender Geschäftspartner (vorgeschlagen, wenn der Name gleich ist) oder „neu anlegen“ mit dem Namen aus der Mappe, und die Kategorie für seine Einnahmen und seine Ausgaben (vorbelegt aus der Standard-Kategorie des Partners oder seinen Vorlagen). Je Überschrift eines Einnahmenblocks eine technische Anlage oder keine (vorgeschlagen, wenn die Überschrift genau eine Anlage oder deren Standort nennt). Einzelne Zeilen lassen sich danach im Eingang ändern.
4. **Übernehmen.** Alle neuen Zeilen werden Vorschläge, alle oder keine: Herkunft „Übernahme“, je Quartal benannt („Übernahme 2026, 1. Quartal“), Belegnummer aus der Mappe oder der Ersatz („Übernahme 1/2026 Z7“), Belegdatum und Zahlungsdatum aus der Mappe, Leistungsdatum laut Text, Zahlungsweg Bank, Steuerschlüssel und Umsatzsteuer wie in der Mappe – der Beleg ist maßgeblich. Was eine Person vor dem Bestätigen ansehen soll (Hinweise der Stufe „Prüfen“, die Verknüpfung von Storno und Neuausstellung), steht beim Vorschlag im Eingang unter „Hinweise der Übernahme“ – getrennt von der Begründung, die der eigene Text der Person ist.
5. **Vergleich je Quartal.** Unter der Seite: je Quartal die Summen der Mappe (Einnahmen netto, Vorsteuer, und die Summe der Ausgabenzeilen) neben den bestätigten Buchungen des Quartals und den Kennzahlen der UVA (000 und 060), mit „stimmt“ oder der Differenz. Was eine Differenz erklärt, steht einzeln darunter: noch nicht bestätigte oder abgelehnte Zeilen, Zeilen, die laut Datum in ein anderes Quartal fallen als ihre Mappe, und Buchungen des Quartals, die nicht aus der Übernahme kommen. Gemeldet wird ein Quartal weiterhin auf der Seite „UVA“ (Verweis je Quartal).

Regeln:

- **Nie doppelt.** Eine Zeile wird nur einmal übernommen – auch nach dem Hochladen einer korrigierten Datei. Eine bestätigte Buchung ändert die Übernahme nie; sie wird wie jede andere Buchung korrigiert.
- **Erst bestätigen, dann melden.** Ein Quartal wird auf der Seite „UVA“ erst gemeldet, wenn alle seine Vorschläge der Übernahme bestätigt (oder abgelehnt) sind. Eine Zeile, die erst nach der Meldung ihres Quartals bestätigt wird, zählt dort wie jede Buchung; die Seite „UVA“ zeigt sie als Unterschied zur Meldung, bis eine Berichtigung sie enthält (`docs/AENDERN-STATT-STORNO.md`). Der Vergleich nennt solche Zeilen, und die Seite warnt vor dem Verweis auf die UVA, solange ein Quartal offene Vorschläge hat.
- **Negative Zeilen** (Gutschrift einer Jahresabrechnung, Storno und Neuausstellung einer Gutschrift) sind eigene Belege mit negativen Beträgen, jeder im Zeitraum seiner Zahlung – kein Storno der Anwendung. UVA und Einnahmen-Ausgaben-Rechnung rechnen sie gegen.
- **Gespeichert** wird je Übernahme, wer welche Datei (Prüfsumme über ihren Inhalt) wann eingereicht hat, die Summen der Mappen je Quartal und je Zeile Kennung, Fingerabdruck, Betrag und Hinweise mit dem Vorschlag, den sie ergab. Alles steht im Änderungsprotokoll und in der Sicherung.

### Korrigierte Mappen noch einmal übernehmen

Werden die Mappen nach der ersten Übernahme korrigiert, schreibt das Werkzeug die Übergabedatei neu, und sie wird wieder hochgeladen. Der Probelauf vergleicht jede Zeile mit dem, was schon übernommen ist:

- **Wiedererkannt** wird eine Zeile an ihrer Kennung (Quartal, Blatt, Zeile) und an ihrem Inhalt: Datum, Partner, eigene Belegnummer, Text, Beträge und Steuerschlüssel. Was nur vom Platz in der Mappe abhängt – die Zeilennummer und die Ersatz-Belegnummer „… Z7“ –, zählt für den Inhalt nicht.
- **Schon übernommen:** gleiche Kennung, gleicher Inhalt. Nichts zu tun.
- **Verschoben:** gleicher Inhalt in einer anderen Zeile desselben Quartals, weil darüber eine Zeile gelöscht oder eingefügt wurde. Es ist derselbe Beleg; nichts wird gebucht, die Zeile wird nur unter ihrer neuen Kennung geführt.
- **Geändert:** gleiche Kennung, anderer Inhalt. Das wird nur gemeldet. Ist der Vorschlag noch unbestätigt, ersetzt die Zeile ihn auf Wunsch; dabei bleiben Partner, Kategorie, Anlage und Privatanteil, wie sie im Eingang zugeordnet sind, und Datum, Beträge und Text kommen aus der Mappe. Eine bestätigte Buchung wird nie ersetzt.
- **Nicht mehr in der Mappe:** eine übernommene Zeile eines Quartals der Datei, die die Datei nicht mehr hat (geleert oder gelöscht). Sie bleibt, wie sie ist; der Probelauf sagt, was zu tun ist, wenn sie nicht zählen soll: im Eingang ablehnen oder die Buchung löschen – auch eine gemeldete, solange ihr Jahr offen ist (die UVA zeigt dann den Unterschied zur Meldung); in einem abgeschlossenen Jahr bleibt sie und wird im offenen Jahr korrigiert.
- **Abgelehnt oder gelöscht:** Eine übernommene Zeile, deren Vorschlag abgelehnt oder deren Buchung gelöscht wurde, kommt nur auf ausdrücklichen Wunsch („noch einmal übernehmen“) wieder in den Eingang.
- **Summen.** Eine Datei, die sich von der zuletzt übernommenen unterscheidet, wird auch ohne neue Zeile gespeichert, damit ihre Summen im Vergleich gelten. Je Quartal zählen die Summen der neuesten Übernahme, die dieses Quartal enthielt – Quartale dürfen also auch in getrennten Dateien kommen.

**Zeilen leeren statt löschen.** Soll eine Zeile in einer Mappe nicht mehr zählen, ist es sicherer, sie zu leeren, als sie zu löschen: Beim Löschen rücken die Zeilen darunter nach. Das Werkzeug erkennt das an ihrem Inhalt, aber eine geleerte Zeile lässt keinen Zweifel.

**Eine Zeile im falschen Quartal.** Stand ein Beleg in der Mappe eines Quartals, in das er nicht gehört, und ist die Mappe inzwischen korrigiert, die UVA aber damals so gemeldet worden: Die Buchung auf ihr richtiges Datum ändern: Die Meldung behält ihre Werte, die Seite „UVA“ zeigt in beiden Quartalen gemeldet, laut Büchern und den Unterschied; eine Berichtigung meldet ihn, sonst gleicht ihn die Jahreserklärung aus. (Früher wurde dafür von Hand gebucht und storniert; solche Paare bleiben gültig, und der Vergleich führt sie weiter als „Von Hand gebucht … nicht aus der Mappe“.)

**Der Vergleich** zählt jede Buchung in dem Zeitraum, in dem auch die UVA sie zählt: Eine Ausgabe, deren Vorsteuer nach der früheren Regel in einem späteren Quartal nachgeholt wurde, steht weiter dort, und beide Quartale nennen die Zeile; neu bestätigte Zeilen zählen im Quartal ihres Datums. Ebenso einzeln genannt werden Zeilen, die beim Bestätigen geändert wurden, und ein Privatanteil, der die abziehbare Vorsteuer (Kennzahl 060) kürzt.
Im Demo-Modus bietet die Seite eine erfundene Beispieldatei für 2025 an (die Quartale 2026 sind in der Demo schon gemeldet).