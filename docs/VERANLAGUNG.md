# Arbeitnehmerveranlagung (Formular L 1)

Der Fachkern rechnet die Arbeitnehmerveranlagung eines Jahres als **Ausfüllhilfe für das Formular L 1**: je Zeile, was zählt und was in die Kennzahl gehört, mit jedem Schritt dorthin, dazu Telearbeit, ergonomisches Mobiliar, Nebeneinkünfte, ob die Veranlagung Pflicht ist und bis wann. Die Einkommensteuer selbst (Tarif, Absetzbeträge, Selbstbehalt) rechnet er noch nicht; das ist ein späterer Schritt.

- Regeln je Jahr: `src/HumerBuchhaltung.Domain/Regelwerk/Veranlagungsregeln.cs`, `VeranlagungZeile.cs`, `VeranlagungBausteine.cs` und die Abschnitte `Veranlagung()` in `Regelwerk2025.cs` bis `Regelwerk2027.cs`.
- Rechnung: `src/HumerBuchhaltung.Domain/Veranlagung/` – `VeranlagungRechner.Berechnen(regelwerk, grundlagen)` liefert eine unveränderliche `VeranlagungBerechnung`.
- Tests: `tests/HumerBuchhaltung.Domain.Tests/Veranlagung/`, alle mit erfundenen Fällen.

Kinder und Familienbonus (L 1k) sowie Kapitalerträge (E 1kv) gehören nicht dazu.

## Wie gerechnet wird

1. **Positionen** (bezahlte Ausgaben, § 19 EStG; bei Nebeneinkünften die Einkünfte) kommen je Zeile mit Bruttobetrag und Privatanteil. Der berufliche Anteil wird je Position kaufmännisch auf Cent gerundet (`Privatanteil.BusinessShare`); der Schritt nennt die Rundungsdifferenz.
2. **Arbeitsmittel** über der Grenze für geringwertige Wirtschaftsgüter (1.000 €, brutto, weil Arbeitnehmer keine Vorsteuer abziehen) werden mit demselben `Abschreibungsplan` wie die Anlagen abgeschrieben (Halbjahresregel, Übernahme mit Restbuchwert, Abgang); der berufliche Anteil der Jahres-AfA wird je Gerät gerundet. Bis zur Grenze oder mit einem Jahr Nutzungsdauer zählt der berufliche Anteil im Jahr der Anschaffung ganz. Ergonomisches Mobiliar wird nie abgeschrieben (§ 16 Abs. 1 Z 7a EStG schließt Z 8 aus) und zählt im Jahr der Anschaffung.
3. Je Zeile: Summe, dann die Regeln der Zeile – Kürzung digitaler Arbeitsmittel um die Telearbeitspauschale (2025, 2026), Höchstbetrag, Vortrag beim Mobiliar – und nie unter null (außer bei Einkünften).
4. **Einzutragen** ist meist, was zählt. Ausnahmen: Kennzahl 169 ungekürzt (das Finanzamt kürzt selbst), Kennzahl 158 nur die Ausgaben des Jahres (den Vortrag führt das Finanzamt selbst), übermittelte Zeilen (Kirchenbeitrag, inländische Spenden, freiwillige Weiterversicherung) gar nicht, Nebeneinkünfte nicht im L 1, sondern im E 1.
5. **Werbungskostenpauschale** 132 €: Zeilen mit Anrechnung (169, 719, 720, 721, 722, 300, 723, 159, 724) wirken erst über 132 €; 717, 274, 158 und die Differenz zur Telearbeitspauschale kommen dazu. Die Pauschale gilt nur mit einem Lohnzettel aus einem aktiven Dienstverhältnis.
6. **Hinweise** tragen nur einen Code (`VeranlagungHinweisCode`), eine Schwere, Zeile, Bezug und Betrag; den deutschen Satz bildet die Anwendung.

Ein Jahr ohne Regelwerk oder ohne Regeln für die Veranlagung ergibt `RegelwerkNotFoundException`; es gibt keinen Rückgriff auf ein anderes Jahr.

## Regeln je Jahr

| Regel | 2025 | 2026 | 2027 |
|---|---|---|---|
| Kennzahlen L 1 | Formular 2025 | Formular 2026 (gleich wie 2025) | **vorläufig** Formular 2026 |
| Werbungskostenpauschale (§ 16 Abs. 3 EStG) | 132 € | 132 € | 132 € |
| Telearbeitspauschale (§ 26 Z 9 lit. a EStG) | 3 € je Tag, höchstens 100 Tage | 3 € je Tag, höchstens 100 Tage | abgeschafft |
| Kürzung digitaler Arbeitsmittel (§ 16 Abs. 1 Z 7 EStG) | um Telearbeitspauschale und Differenz | ebenso | keine |
| Ergonomisches Mobiliar (§ 16 Abs. 1 Z 7a EStG) | bis 300 € im Jahr, ab 26 Telearbeitstagen, Vortrag | ebenso | bis 300 € im Jahr bei Vereinbarung mit dem Arbeitgeber, ohne Tage, Vortrag |
| Kirchenbeitrag (§ 18 Abs. 1 Z 5 EStG) | höchstens 600 € | 600 € | 600 € |
| Veranlagungsfreibetrag (§ 39 Abs. 5 EStG) | 730 €, eingeschliffen bis 1.460 € | ebenso | ebenso |
| Pflichtveranlagung (§ 41 Abs. 1 EStG) | Z 1, Z 2, Z 3 (§ 69), Z 13 (Telearbeitspauschale) | Z 1, Z 2, Z 10 (§ 69), Z 12 lit. f | Z 1, Z 2, Z 10 |
| Erklärungsgrenze (§ 42 Abs. 1 Z 3 EStG) | 14.517 € | 14.769 € | 15.104 € |
| Abgabe Pflichtveranlagung (§ 134 Abs. 1 BAO) | 30.04.2026 / 30.06.2026 | 30.04.2027 / 30.06.2027 | 02.05.2028 / 30.06.2028 |
| Antragsveranlagung (§ 41 Abs. 2 EStG) | bis 31.12.2030 | bis 31.12.2031 | bis 31.12.2032 |

Fristen, die auf ein Wochenende, einen Feiertag, den Karfreitag oder den 24. Dezember fallen, enden am nächsten Werktag (§ 108 Abs. 3 BAO, `Feiertage.Fristende`); deshalb endet die Papierfrist für 2027 am 2. Mai 2028.

### Kennzahlen (2025 und 2026, für 2027 übernommen)

| Zeile | KZ | Gruppe | Behandlung |
|---|---|---|---|
| Gewerkschaftsbeiträge, Berufsverbände | 717 | Werbungskosten ohne Anrechnung | nur, soweit nicht im Lohnzettel |
| Ergonomisch geeignetes Mobiliar | 158 | Werbungskosten ohne Anrechnung | Ausgaben des Jahres |
| Pflichtbeiträge geringfügige Beschäftigung | 274 | Werbungskosten ohne Anrechnung | nur, soweit nicht im Lohnzettel |
| Digitale Arbeitsmittel | 169 | Werbungskosten | ungekürzt eintragen |
| Arbeitsmittel | 719 | Werbungskosten | |
| Fachliteratur | 720 | Werbungskosten | |
| Reisekosten | 721 | Werbungskosten | |
| Fortbildung, Ausbildung, Umschulung | 722 | Werbungskosten | |
| Familienheimfahrten | 300 | Werbungskosten | |
| Doppelte Haushaltsführung | 723 | Werbungskosten | |
| Arbeitszimmer | 159 | Werbungskosten | |
| Sonstige Werbungskosten | 724 | Werbungskosten | |
| Kirchenbeitrag | 458 | Sonderausgaben | übermittelt, KZ nur bei Abweichung |
| Spenden (Inland) | – | Sonderausgaben | übermittelt |
| Freiwillige Weiterversicherung | 284 | Sonderausgaben | übermittelt, KZ nur bei Abweichung |
| Steuerberatungskosten | 460 | Sonderausgaben | |
| Renten, dauernde Lasten | 280 | Sonderausgaben | |
| Krankheitskosten | 730 | außergewöhnliche Belastungen | mit Selbstbehalt |
| Begräbniskosten | 731 | außergewöhnliche Belastungen | mit Selbstbehalt |
| Kurkosten | 734 | außergewöhnliche Belastungen | mit Selbstbehalt |
| Sonstige außergewöhnliche Belastungen | 735 | außergewöhnliche Belastungen | mit Selbstbehalt |
| Katastrophenschäden | 475 | außergewöhnliche Belastungen | ohne Selbstbehalt |
| Nebeneinkünfte | – | Einkünfte | Formular E 1 |

### Telearbeit und Mobiliar im Einzelnen

- **2025 und 2026:** Fällig sind 3 € je Telearbeitstag laut Lohnzettel, höchstens 100 Tage. Was der Arbeitgeber weniger steuerfrei gezahlt hat, berücksichtigt das Finanzamt automatisch als Werbungskosten (nicht eintragen), außer bei einem Arbeitszimmer. Hat er mehr gezahlt (auch über mehrere Arbeitgeber zusammen), ist das ein Fall der Pflichtveranlagung. Digitale Arbeitsmittel (Positionen und AfA-Anteile zusammen) werden um den fälligen steuerfreien Teil plus die Differenz gekürzt, nie unter null.
- **Mobiliar:** Mit erfüllter Voraussetzung zuerst der Vortrag (ältere Beträge zuerst), dann die Ausgaben des Jahres, zusammen höchstens 300 €; der Rest geht ins nächste Jahr. Ohne Voraussetzung wird nichts abgezogen und alles vorgetragen (BFG RV/7101397/2024). Die Tage mehrerer Arbeitgeber zählen zusammen.
- **Ab 2027:** keine Telearbeitspauschale, keine Kürzung, keine Differenz; Mobiliar setzt eine Vereinbarung mit dem Arbeitgeber voraus (`TelearbeitVereinbart`), keine Mindesttage.

### Pflichtveranlagung

- Nebeneinkünfte über 730 € (730,00 nein, 730,01 ja). Der Freibetrag: bis 730 € die Einkünfte selbst, darüber 730 € minus den übersteigenden Betrag, ab 1.460 € nichts; für einen Verlust nichts.
- Zeitweise gleichzeitig zwei Bezüge (Arbeitgeber oder Pension) von **verschiedenen** Stellen; zwei überlappende Lohnzettel derselben Stelle ergeben nur einen Hinweis.
- Krankengeld und andere Bezüge nach § 69 EStG: Das Finanzamt veranlagt von Amts wegen; § 42 Abs. 1 Z 3 EStG nennt diesen Fall nicht, eine Abgabefrist gilt dafür nicht.
- Arbeitslosengeld (AMS) ist kein Pflichtfall, kann aber die Steuer auf den Rest des Jahres erhöhen (Hochrechnung, § 3 Abs. 2 EStG): Hinweis.
- `PflichtveranlagungErgebnis.Frist` ist die Frist bis Ende Juni, wenn ein Fall mit Erklärungspflicht vorliegt (streng nur bei einem Einkommen über der Erklärungsgrenze, das hier nicht gerechnet wird), sonst das Ende der Antragsveranlagung.

## Vorläufig

- **2027: Kennzahlen des L 1.** Das Formular 2027 ist nicht veröffentlicht (Stand 3. Dezember 2026). Verwendet werden die Kennzahlen 2026; `Jahresregelwerk.Vorlaeufig` trägt dafür einen Punkt mit `RegelwerkBereich.Veranlagung` („Arbeitnehmerveranlagung 2027 vorläufig: …“), die Rechnung einen Hinweis `RegelwerkVorlaeufig`. Alle anderen Werte 2027 sind kundgemacht und geprüft.

## Quellen (gelesen am 2. und 3. Dezember 2026)

- § 16 EStG, RIS: https://www.ris.bka.gv.at/NormDokument.wxe?Abfrage=Bundesnormen&Gesetzesnummer=10004570&Paragraf=16 – Fassungen BGBl. I Nr. 144/2024 (2025), Nr. 97/2025 (24.12.2025 bis 31.12.2026) und Nr. 62/2026 (ab 1.1.2027, Budgetbegleitgesetz 2027–2028, kundgemacht 29.7.2026; erstmals für die Veranlagung 2027 nach § 124b Z 497 EStG).
- § 26 EStG (Z 9), RIS, Paragraf=26 – Fassungen 2025, 2026 und ab 17.10.2026 (BGBl. I Nr. 88/2026, Z 9 unverändert).
- § 18 EStG, RIS, Paragraf=18 – Fassung BGBl. I Nr. 113/2024, keine spätere bis 2027.
- § 34 EStG, RIS, Paragraf=34 – Selbstbehalt (Abs. 4) und Fälle ohne Selbstbehalt (Abs. 6).
- § 39 EStG, RIS, Paragraf=39 – Abs. 5 in der Fassung BGBl. I Nr. 113/2024, keine spätere bis 2027.
- § 41 EStG, RIS, Paragraf=41 – Fassungen 1.1.–23.12.2025 (BGBl. I Nr. 144/2024), ab 24.12.2025 (BGBl. I Nr. 97/2025), ab 1.1.2027 (BGBl. I Nr. 88/2026; lit. f aufgehoben durch BGBl. I Nr. 62/2026).
- § 42 EStG, RIS, Paragraf=42 – Fassung vom 30.06.2025 (14.517 €), Fassung ab 1.1.2026 (14.769 €, Betrag 2027 15.104 € laut BGBl. II Nr. 260/2026).
- § 134 BAO, RIS: https://www.ris.bka.gv.at/NormDokument.wxe?Abfrage=Bundesnormen&Gesetzesnummer=10003940&Paragraf=134 – Fassung BGBl. I Nr. 113/2024.
- BMF, FinanzOnline/Softwarehersteller, Arbeitnehmerveranlagung 2025, Allgemeines (Stand 8.10.2025): https://www.bmf.gv.at/dam/jcr:d3ad1562-2905-4195-b08c-22f3780919fc/BMF_Allgemeines_Arbeitnehmerveranlagung_2025.pdf
- BMF, dasselbe für 2026 (Stand 7.10.2026): https://www.bmf.gv.at/dam/jcr:eb55cf73-a1a9-40d1-9398-9976eb867158/BMF_Allgemeines_Arbeitnehmerveranlagung_2026.pdf
- BMF, Steuerbuch 2025: https://www.bmf.gv.at/dam/jcr:0c40b589-5eef-44fa-88e5-e61f3ad6f3be/241218_Steuerbuch2025_DE_BF.pdf – S. 77–82 (Sonderausgaben, Übermittlung), 87 und 94–95 (Arbeitsmittel, GWG, Halbjahres-AfA, Privatanteil Computer), 106 (Homeoffice), 109 und 117 (Selbstbehalt), 167 (fünf Jahre), 173–175 (Pflichtveranlagung), 192–195 (Ausfüllen des L 1: KZ 158 nur Ausgaben des Jahres, KZ 169 ungekürzt).
- BMF, Home-Office-Pauschale: https://www.bmf.gv.at/themen/steuern/arbeitnehmerveranlagung/was-kann-ich-geltend-machen/werbungskosten/home-office-pauschale.html (aktualisiert 1.1.2026).
- oesterreich.gv.at, Telearbeitspauschale (aktualisiert 1.1.2026): Differenz wird automatisch berücksichtigt.
- LStR 2002 Rz 277 (Kürzung digitaler Arbeitsmittel, Beispiel Laptop).
- BFG 7.1.2025, RV/7101397/2024 (Mobiliar: 26 Tage je Jahr, Vortrag auch aus Jahren ohne Voraussetzung, ältere Beträge zuerst), zusammengefasst von KPMG: https://kpmg.com/at/de/home/insights/2025/06/tn-kmu-steuerliche-geltendmachung-von-ergonomisch-geeignetem-mobiliar.html
- Budgetbegleitgesetz 2027–2028 zur Telearbeit: tax.at Steuernews, November 2026.

## Offene Fragen an die Steuerberatung

1. **Kürzung digitaler Arbeitsmittel um die AfA:** Gekürzt wird die Summe der Zeile aus Positionen und AfA-Anteilen. Gilt die Kürzung auch für die Jahres-AfA eines teuren Geräts?
2. **Mobiliar ohne Voraussetzung:** Ausgaben eines Jahres mit weniger als 26 Telearbeitstagen gehen in den Vortrag (BFG). Ist KZ 158 in so einem Jahr trotzdem einzutragen, damit das Finanzamt den Vortrag führt?
3. **Vortrag 2026 nach 2027:** Darf ein Mobiliar-Vortrag aus 2025/2026 ab 2027 unter der neuen Voraussetzung (Vereinbarung) verbraucht werden?
4. **GWG-Grenze:** Geprüft wird an den vollen Anschaffungskosten (brutto), nicht am beruflichen Anteil. Richtig?
5. **Restbuchwert beim Abgang:** Wird ein Arbeitsmittel vor Ende der Nutzungsdauer verkauft oder entsorgt, zieht die Rechnung den Restbuchwert nicht ab (nur Hinweis). Ist er bei Entsorgung als Werbungskosten absetzbar?
6. **Krankengeld:** Gilt bei § 69-Fällen eine Abgabefrist, oder wartet man auf das Finanzamt?
7. **Pension allein:** Keine Werbungskostenpauschale ohne aktives Dienstverhältnis – so umgesetzt. Bitte bestätigen.
8. **Spenden:** Die Grenze von 10 % des Gesamtbetrags der Einkünfte wird nicht geprüft (nur Hinweis).
9. **Arbeitszimmer und Telearbeit:** Mit einem Arbeitszimmer entfällt die automatische Differenz; Mobiliar wird trotzdem gerechnet. Richtig?
10. **Nebeneinkünfte bis 730 €:** Müssen sie in einer Antragsveranlagung mit E 1 erklärt werden, oder reicht das L 1?
11. **Gemeinsame Versteuerung:** Zwei gleichzeitige Bezüge, die ein Arbeitgeber gemeinsam versteuert hat, sind kein Pflichtfall; die Lohnzettel sagen das hier nicht. Wie erkennen?

## Später

- Einkommensteuer nach Tarif, Absetzbeträge, Selbstbehalt und Spendengrenze, sobald das Einkommen gerechnet wird.
- Die Zuordnung gespeicherter Lohnzettel auf `BezugsArt` und der Positionen/Belege auf Zeilen macht ein Service in der Anwendung, nicht der Fachkern.
