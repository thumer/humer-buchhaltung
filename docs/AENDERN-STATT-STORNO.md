# Ändern statt stornieren

Stand 20.12.2026 · Entscheidung der Eigentümer

## Die Regel

Eine Buchung lässt sich ändern und löschen, **bis ihr Jahr abgeschlossen ist** – auch wenn ihr Voranmeldungszeitraum schon gemeldet ist. Der Jahresabschluss (`AbgeschlossenesJahr`, Festschreibung, `docs/JAHRESABSCHLUSS.md`) ist die einzige Sperre. Gefragt wird sie an einer Stelle (`Jahresabschluesse` bzw. `IJahresabschlussService`); jede Ablehnung sagt in einem Satz, was stattdessen geht.

„Gemeldet“ an einer Buchung ist eine Auskunft, kein Schloss. `BuchungView.gesperrt` heißt genau „hier nicht änderbar“, `sperrgrund` sagt warum: abgeschlossenes Jahr, festgeschrieben, Storno oder storniertes Original, Buchung einer Rechnung (geändert bei der Rechnung), Buchung einer Jahresübernahme (geändert bei Fahrten oder Eigenverbrauch).

## Was gemeldet ist, bleibt stehen

- Eine Meldung (`UvaMeldung`) speichert beim Melden alle Kennzahlen mit Steuer, Kennzahl 095 mit Vorzeichen und das Regelwerk. Sie wird nie geändert oder gelöscht.
- Eine Korrektur ist eine eigene Meldung (Berichtigung), die die berichtigte nennt (`BerichtigtMeldungId`); die erste bleibt, wie sie ist.
- Die Seite „UVA“ zeigt je Zeitraum und für das ganze Jahr **gemeldet – laut Büchern – Unterschied**, je Kennzahl und für die Zahllast oder das Guthaben (`UvaAuswertungView.Vergleich`, `UvaJahr.Vergleich`, `UvaZeitraumView.Differenz`). Ein Unterschied ist kein Fehler. Eine Berichtigung meldet ihn, sonst gleicht ihn die Jahreserklärung aus.
- Welche Buchungen hinter einem Unterschied stehen, nennt `UvaAuswertungView.Abweichende`: nach der Meldung dazugekommen, seither geändert, oder jetzt in einem anderen Zeitraum. Eine gelöschte Buchung zeigt sich nur im Unterschied der Zahlen; das Änderungsprotokoll behält sie.

## Woran eine Buchung erkennt, dass sie abweicht

Beim Melden merkt sich jede Buchung des Zeitraums, mit welcher Meldung sie gemeldet ist (`MeldungId`) und was die UVA von ihr gelesen hat (`GemeldetStand`, ein Fingerabdruck aus Zeitraum, Art und je Position Steuerschlüssel, Netto, Umsatzsteuer und Privatanteil). Weicht das heute ab, sagt die Buchung das (`BuchungView.Uva.weichtAb`). Buchungen, die vor dieser Regel gemeldet wurden, haben keinen Fingerabdruck; bei ihnen zählt, ob sie nach der Meldung noch einmal bestätigt wurden.

## Löschen

Unter derselben Regel: Die Belege gehen zurück in „noch nicht gebucht“, ihre Bankzeilen sind wieder ungeklärt, die Meldung bleibt unberührt und zeigt den Unterschied. Ein Beleg, der je eine gemeldete oder festgeschriebene Buchung belegt hat, wird weiterhin nie endgültig gelöscht. Ein Storno-Paar und eine Buchung mit Wirtschaftsgut bleiben stehen.

## Kein Storno im laufenden Betrieb

- Im offenen Jahr lehnt „Stornieren“ ab (409 „Ändern statt stornieren“). Storniert wird nur noch eine Buchung eines abgeschlossenen Jahres – das Storno zählt dann im offenen Jahr.
- **Ausnahme:** Eine ausgestellte Rechnung ist beim Kunden. Sie wird mit einer Stornorechnung aufgehoben, wie in `docs/RECHNUNGEN.md` beschrieben.
- Bestehende Storno-Paare bleiben gültig und werden wie bisher gezeigt.

## Kein Nachholen mehr

Eine Buchung zählt in dem Zeitraum, den ihre Daten sagen (`Periodenzuordnung`), auch wenn er gemeldet ist. Es entsteht weder ein „Nachtrag“ noch nachgeholte Vorsteuer. Buchungen, die nach der früheren Regel nachgeholt wurden, zählen weiter dort, wo sie heute zählen – solange eine Änderung ihren eigenen Zeitraum nicht verschiebt und sie weiter nur Vorsteuer tragen.

## Jahresabschluss

Die Vorschau des Abschlusses nennt jeden gemeldeten Zeitraum, dessen Bücher von der Meldung abweichen, mit Kennzahl 095 gemeldet, laut Büchern und dem Unterschied, und das ganze Jahr je Kennzahl. Das ist ein Hinweis und hindert den Abschluss nicht. Danach bleibt alles, wie es ist.

## Die Spur

Jede Änderung und jedes Löschen steht im Änderungsprotokoll (wer, wann, vorher, nachher). Zusammen mit den unveränderten Meldungen ist nachvollziehbar, was gemeldet war und was sich seither geändert hat.
