# Welcher Tag zählt

Stand 21.12.2026

## Worum es geht

Bei der ersten echten Nutzung wurde eine Gutschrift vom 30.11. erfasst, deren Geld erst am 12.1. kam, und erwartet, dass sie im November zählt. Das Gesetz sagt etwas anderes, und die Anwendung folgt dem Gesetz. Neu ist, dass sie es bei jeder Buchung in einem Satz **sagt** – schon beim Tippen, bevor gespeichert wird.

## Die Regel

**UVA bei Ist-Besteuerung:** Maßgeblich ist der Zahlungstag. Eine Einnahme zählt in dem Voranmeldungszeitraum, in dem das Geld eingeht (§ 19 Abs. 2 Z 1 lit. b UStG). Eine Ausgabe zählt, sobald sie bezahlt ist und die Rechnung vorliegt (§ 12 Abs. 1 Z 1 lit. b UStG): am Zahlungstag, bei Vorauszahlung erst am Belegdatum. Das Belegdatum verschiebt bei Ist-Besteuerung nie einen Zeitraum nach vorn. Unbezahlt zählt eine Buchung in keinem Zeitraum.

**UVA bei Soll-Besteuerung:** Maßgeblich ist das Leistungsdatum; wird erst nach Ende des Leistungsmonats fakturiert, verschiebt sich der Zeitraum um höchstens einen Monat (Belegdatum, spätestens Monatsende danach). Eine Ausgabe zählt, wenn Leistung und Rechnung beide da sind. Ein innergemeinschaftlicher Erwerb zählt mit der Rechnung, spätestens am 15. des Folgemonats – bei jeder Versteuerungsart. Die Anwendung kennt beides; welche gilt, sagt das Steuerprofil am Leistungsdatum.

**Einnahmen-Ausgaben-Rechnung:** Zufluss und Abfluss (§ 19 EStG): Es zählt das Jahr der Zahlung, bei jeder Versteuerungsart.

**Ausnahme 15 Tage (§ 19 Abs. 1 Z 1 und Abs. 2 EStG):** Regelmäßig wiederkehrende Einnahmen und Ausgaben, die bis zu 15 Tage vor oder nach dem Jahreswechsel fließen und wirtschaftlich zum anderen Jahr gehören (Leistungsdatum), dürfen in jenem Jahr zählen. „Regelmäßig wiederkehrend“ ist eine Eigenschaft der Kategorie. Die Anwendung ordnet nie selbst zu: Eine Person entscheidet je Buchung („Zuordnen“, gespeichert als `Buchung.EaJahr`) oder vermerkt den Prüfhinweis „Jahreswechsel“ als „bewusst so“, wenn die Buchung im Jahr der Zahlung bleibt. Für die UVA ändert die Zuordnung nichts.

## Wo die Anwendung es sagt

- **An jeder bestätigten Buchung** (`BuchungView.zaehlt`, `Zaehlauskunft`): UVA-Zeitraum und Jahr der Einnahmen-Ausgaben-Rechnung, warum einer fehlt (unbezahlt, keine Kennzahl, keine UVA, keine Gewinnermittlung), welcher Tag entschieden hat (Zahlungsdatum, Belegdatum, Leistungsdatum, gesetzliche Frist, Zuordnung) und der fertige Satz, etwa „Belegdatum 30.11.2026, bezahlt 12.01.2027: Maßgeblich ist der Zahlungstag – UVA 1. Quartal 2027, Einnahmen-Ausgaben-Rechnung 2027.“ Für eine Privatperson ohne beides gibt es keinen Satz.
- **Beim Tippen** (`BuchungEinordnung.zaehlt`): dasselbe für die bisher eingegebenen Daten.
- **Am Jahreswechsel:** `zaehlt.jahreswechsel` sagt, ob die Zuordnung möglich und noch offen, gemacht oder bewusst unterlassen ist, mit eigenem Satz. `GET …/buchungen/jahreswechsel?jahr=` listet alle noch offenen eines Jahres (gezahlt im Jahr oder zu ihm gehörend); „Was ist zu tun?“ zählt sie als ruhigen Hinweis (`OffenePunkteView.Jahreswechsel`). In einem abgeschlossenen Jahr wird nichts mehr angeboten.

## Woher die Antwort kommt

Es gibt keine zweite Regel. Der Satz entsteht im Fachkern aus denselben Regeln, die den Zeitraum bestimmen: `Periodenzuordnung.UmsatzsteuerTag` (Tag und welcher Tag es ist), `Periodenzuordnung.EinnahmenAusgabenJahr` und `Periodenzuordnung.JahreswechselZiel`, die auch die Einnahmen-Ausgaben-Rechnung verwendet. Die Oberfläche zeigt nur, was der Server schickt.
