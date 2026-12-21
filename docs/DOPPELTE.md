# Doppelt gebuchte Geschäftsfälle

Stand 21.12.2026

Derselbe Geschäftsfall wird leicht zweimal gebucht: einmal auf der Bankseite aus der Zeile, später noch einmal aus dem Beleg – oder zweimal aus demselben Beleg. Dann zählt er in UVA und Einnahmen-Ausgaben-Rechnung doppelt. Die Anwendung hält die zweite Buchung auf, findet Paare, die schon gebucht sind, und führt zwei Buchungen zu einer zusammen. Sie entscheidet nie selbst: Zusammenführen und „ist nicht doppelt“ sind Schritte einer Person.

## Die eine Regel

`Geschaeftsfall.Vergleichen` im Fachkern (`Domain/Buchhaltung/Geschaeftsfall.cs`) vergleicht zwei Seiten – Buchungen oder das, was die Belegerkennung gelesen hat – und sagt, wie sicher es derselbe Fall ist und warum. Alle Stellen unten fragen nur sie.

Voraussetzungen, sonst kein Treffer:

- gleiche Art (Einnahme, Ausgabe), wo beide bekannt sind;
- gleicher Bruttobetrag mit Vorzeichen (eine Gutschrift ist negativ und passt nicht zur Rechnung); ist die Art nicht bekannt, der Betrag ohne Vorzeichen;
- höchstens eine Seite hat schon eine Bankzeile;
- bei bekannten, verschiedenen Partnern nur mit gleicher Belegnummer.

Ausnahme: Gleiche Belegnummer beim selben Partner ist auch mit anderem oder fehlendem Betrag „wahrscheinlich“ (85 Punkte) – das ist fast immer derselbe Beleg, falsch abgetippt.

Punkte:

| Grund | Punkte |
|---|---|
| gleiche Belegnummer (führende Nullen und Schreibweise zählen nicht: `0000482915` = `482915`) | 60 |
| Belegnummer steht im Text der Bankzeile der anderen Seite (nur ohne gleiche Belegnummer) | 50 |
| gleicher Partner | 25 |
| gleiches Belegdatum / höchstens 3 Tage auseinander | 20 / 10 |
| Zahlung 7 Tage vor bis 14 Tage nach dem Belegdatum der anderen / 15 bis 31 Tage danach | 20 / 10 |
| ergänzen sich: eine hat nur den Beleg, die andere nur die Zahlung | 30 |

Eine Buchung aus einer Bankzeile trägt als Belegnummer die Zahlungsreferenz der Zeile; fehlt sie, „Bank“ und den Tag (`Belegnummern.BankPlaceholder`). Das heißt „keine Nummer“ und wird nie als Belegnummer verglichen oder gesucht, auch nicht von der Prüfregel „Belegnummer doppelt“. Die Auftraggeberreferenz wird nicht zur Belegnummer: Bei einem Zahler ist sie die Nummer des Belegs, bei einem anderen eine Laufnummer der Überweisung, und die Zeile sagt nicht, was sie ist. In der ersten echten Nutzung stand sie neben der echten Nummer des später hochgeladenen Belegs, und die beiden Buchungen desselben Falls sahen verschieden aus. Wer es weiß, trägt die Nummer beim Bestätigen ein; gefunden wird der Beleg auch so, denn die Regel liest den ganzen Text der Zeile.

Ab 90 Punkten „sicher“, ab 70 „wahrscheinlich“, ab 45 „möglich“. Die monatliche Gebühr mit gleichem Betrag und eigener Nummer bleibt höchstens „möglich“ und wird weder aufgehalten noch gelistet; eine Gutschrift gegen ihre Rechnung ist nie ein Treffer.

## Wo die Regel wirkt

- **Beim Erfassen und Bestätigen** (`BuchungService`, `VorschlagService`): Ist eine bestätigte Buchung „wahrscheinlich“ oder „sicher“ derselbe Fall, antwortet die Anwendung mit 409 und nennt die bestehenden Buchungen (`doppelte`). „Trotzdem speichern“ (`trotzdemSpeichern`) bucht dennoch. Rechnungen der Anwendung hält nur die gleiche Belegnummer auf. Vorschläge im Eingang halten nichts auf; mehrere Vorschläge eines Schritts werden auch untereinander verglichen.
- **Passende Buchungen zu einem Beleg** (`GET …/belege/{belegId}/passende-buchungen`) und **passende Belege zu einer Buchung** (`GET …/buchungen/{buchungId}/passende-belege`, nur wartende Belege): nach dem, was die Erkennung gelesen hat; Buchungen ohne Beleg zuerst. Statt eine zweite Buchung anzulegen, wird der Beleg an die bestehende gelegt.
- **Mögliche Doppelte eines Jahres** (`GET …/buchungen/moegliche-doppelte?jahr=`): Paare ab „wahrscheinlich“, jede Buchung in höchstens einem Paar, mit der empfohlenen bleibenden Buchung, den Gründen und den Folgen des Zusammenführens – oder dem Satz, warum es nicht geht. Die Startseite nennt die Zahl (`moeglicheDoppelte`), nur wenn es welche gibt.
- **Hinweise in der Belegprüfung** (`DuplicateHints`): dieselbe Regel ab „möglich“, Vorschläge eingeschlossen.

Stornierte Buchungen und ihre Stornos zählen nirgends mit.

Die Seite „Mögliche Doppelte“ zeigt je Buchung auch den Text ihrer Bankzeilen, denn dort steht die Nummer, die beide verbindet; unter der Belegnummer einer Buchung aus der Bank ohne Beleg steht, dass sie aus der Bankzeile stammt und nicht von einem Beleg. Zur Seite führt von den Buchungen ein Satz unter der Suche („4 mögliche Doppelte – ansehen“, ohne offene Paare der Verweis auf die als „nicht doppelt“ entschiedenen), kein eigener Knopf.

## Zusammenführen

`POST …/buchungen/{id}/zusammenfuehren` mit `andereBuchungId`, `version` und `andereVersion` (wie gelesen); `…/zusammenfuehren/vorschau` zeigt dasselbe, ohne etwas zu ändern. Die Buchung `{id}` bleibt mit ihrem Inhalt stehen, die andere wird gelöscht – ohne Storno, denn sie war nie richtig. Das gilt auch, wenn eine Seite gemeldet ist: Die Meldung behält ihre Werte, die Seite „UVA“ zeigt den Unterschied (`docs/AENDERN-STATT-STORNO.md`). Empfohlen bleibt die mit dem Beleg (bzw. die einer Rechnung), sonst die ohne Bankzeile.

In einem Speichern geht über:

- die Belege der anderen Buchung;
- ihre Bankzeilen: als neue Zuordnung der bleibenden Buchung; die Zeile bleibt geklärt und lässt sich auf der Bankseite wie jede andere zurücknehmen. Wartet eine Zeile noch mit dem Vorschlag der anderen Buchung im Eingang, wird sie der bleibenden zugeordnet;
- die Zahlung, wenn die bleibende unbezahlt ist oder nur die andere eine Bankzeile hat: Zahlungsdatum und Zahlungsweg der anderen. Eine Rücknahme der Zeile stellt die Zahlung davor wieder her. Die Zahlung einer Rechnung wird nur auf der Rechnung bestätigt;
- eine Entscheidung „ist nicht doppelt“, die die andere Buchung nennt, entfällt.

Abgelehnt (409 „Nicht zusammenführbar“ mit `ablehnung.grund` und einem Satz, was stattdessen geht): dieselbe Buchung, ein Vorschlag, ein Storno-Paar oder eine stornierte Buchung, verschiedene Art oder verschiedener Betrag, Festgeschriebenes oder ein abgeschlossenes Jahr (dann wird im offenen Jahr korrigiert), eine Buchung aus der Jahresübernahme, das Löschen der Buchung einer Rechnung oder eines Wirtschaftsguts, Bankzeilen auf beiden Seiten, eine unbezahlte Rechnung, deren Zahlung übernommen würde. Eine Version, die nicht mehr stimmt, ergibt 409 „Inzwischen geändert“; eine Buchung, die es (im geöffneten Mandanten) nicht gibt, 404 – auch beim zweiten Zusammenführen desselben Paars.

## Ist nicht doppelt

`POST …/buchungen/nicht-doppelt` (`buchungId`, `andereBuchungId`) merkt sich ein Paar als verschieden (Tabelle `core.NichtDoppelt`, Migration `AddNichtDoppelt`); es verschwindet aus der Liste und steht dort unter `nichtDoppelt`. `DELETE …/buchungen/nicht-doppelt/{id}` nimmt das zurück. Die Entscheidung gilt nur dem Paar: eine dritte Buchung desselben Falls wird weiter aufgehalten. Sie steht im Änderungsprotokoll und in der Sicherung.

## Bereinigen, Schritt für Schritt

Für Bücher, in denen schon doppelt gebucht wurde. Nichts davon geschieht von selbst; jede Änderung bestätigt eine Person, und jede steht im Änderungsprotokoll.

1. **„Buchungen“ → „Doppelte prüfen“** öffnen und das Jahr wählen. Je Paar die Vorschau lesen und „Zusammenführen“ wählen: Es bleibt die Buchung mit dem Beleg, sie bekommt Bankzeile und Zahlung der anderen. Ist es doch nicht derselbe Fall: „Ist nicht doppelt“.
2. **Ein Paar mit verschiedenen Beträgen** wird nicht zusammengeführt. Zuerst den Betrag der falschen Buchung berichtigen (öffnen, ändern, speichern), dann zusammenführen – oder die falsche Buchung löschen und die Bankzeile auf der Bankseite der richtigen zuordnen.
3. **Eine Buchung, die schon storniert wurde:** Ihre Bankzeile gilt wieder als ungeklärt. Auf der Bankseite die Zeile öffnen und der Buchung mit dem Beleg zuordnen. Das Storno-Paar bleibt stehen und zählt zusammen null.
4. **„Bank“ → ungeklärte Zeilen:** Den Vorschlag lesen. Nennt er eine Buchung, die schon bezahlt ist, stehen beide Tage dabei; „Zahlungsdatum der Bank übernehmen“ angehakt lassen, wenn der Tag der Bank stimmt. Eine Zeile, die Gutschrift und Rückrechnung verrechnet, zeigt beide Teile mit Vorzeichen. „Buchung anlegen“ nur wählen, wenn es zu der Zeile wirklich noch keine Buchung gibt – die Anwendung fragt sonst nach.
5. **Zum Schluss die Probe:** „Doppelte prüfen“ ist leer, auf der Bankseite ist keine Zeile mehr ungeklärt, und in der Buchungsliste hat jede bezahlte Buchung des Zeitraums eine Bankzeile – der Filter „Nur ohne Bankzeile“ zeigt, was über die Bank bezahlt ist und noch keine hat. Erst danach die UVA des Zeitraums ansehen.

Ist der Zeitraum schon gemeldet, ändert das Bereinigen die Meldung nicht; die Seite „UVA“ zeigt danach den Unterschied (`docs/AENDERN-STATT-STORNO.md`).

## Demo

„Sonnenstrom Muster GesbR“ hat ein erfundenes Paar: eine Reparatur von „Elektro Probe“, am 24.11.2026 aus der Bankzeile mit der Zahlungsreferenz `482915` gebucht und danach noch einmal aus ihrer Rechnung `0000482915` (`DemoDoppelteSeeder`).
