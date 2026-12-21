# Arbeitnehmerveranlagung (Formular L 1)

Der Fachkern rechnet die Arbeitnehmerveranlagung eines Jahres als **Ausfüllhilfe für das Formular L 1**: je Zeile, was zählt und was in die Kennzahl gehört, mit jedem Schritt dorthin, dazu Telearbeit, ergonomisches Mobiliar, Nebeneinkünfte, ob die Veranlagung Pflicht ist und bis wann. Die Einkommensteuer selbst (Tarif, Absetzbeträge, Selbstbehalt) rechnet er noch nicht; das ist ein späterer Schritt.

- Regeln je Jahr: `src/HumerBuchhaltung.Domain/Regelwerk/Veranlagungsregeln.cs`, `VeranlagungZeile.cs`, `VeranlagungBausteine.cs` und die Abschnitte `Veranlagung()` in `Regelwerk2024.cs` bis `Regelwerk2027.cs`.
- Rechnung: `src/HumerBuchhaltung.Domain/Veranlagung/` – `VeranlagungRechner.Berechnen(regelwerk, grundlagen)` liefert eine unveränderliche `VeranlagungBerechnung`.
- Tests: `tests/HumerBuchhaltung.Domain.Tests/Veranlagung/`, alle mit erfundenen Fällen.

Kinder und Familienbonus (L 1k) sowie Kapitalerträge (E 1kv) gehören nicht dazu.

## Wie gerechnet wird

1. **Positionen** (bezahlte Ausgaben, § 19 EStG; bei Nebeneinkünften die Einkünfte) kommen je Zeile mit Bruttobetrag und Privatanteil. Der berufliche Anteil wird je Position kaufmännisch auf Cent gerundet (`Privatanteil.BusinessShare`); der Schritt nennt die Rundungsdifferenz.
2. **Arbeitsmittel** über der Grenze für geringwertige Wirtschaftsgüter (1.000 €, brutto, weil Arbeitnehmer keine Vorsteuer abziehen) werden mit demselben `Abschreibungsplan` wie die Anlagen abgeschrieben (Halbjahresregel, Übernahme mit Restbuchwert, Abgang); der berufliche Anteil der Jahres-AfA wird je Gerät gerundet. Bis zur Grenze oder mit einem Jahr Nutzungsdauer zählt der berufliche Anteil im Jahr der Anschaffung ganz. Ergonomisches Mobiliar wird nie abgeschrieben (§ 16 Abs. 1 Z 7a EStG schließt Z 8 aus) und zählt im Jahr der Anschaffung.
3. Je Zeile: Summe, dann die Regeln der Zeile – Kürzung digitaler Arbeitsmittel um die Telearbeitspauschale (2024 das Homeoffice-Pauschale, 2025, 2026), Höchstbetrag, Vortrag beim Mobiliar – und nie unter null (außer bei Einkünften).
4. **Einzutragen** ist meist, was zählt. Ausnahmen: Kennzahl 169 ungekürzt (das Finanzamt kürzt selbst), Kennzahl 158 nur die Ausgaben des Jahres (den Vortrag führt das Finanzamt selbst), übermittelte Zeilen (Kirchenbeitrag, inländische Spenden, freiwillige Weiterversicherung) gar nicht, Nebeneinkünfte nicht im L 1, sondern im E 1.
5. **Werbungskostenpauschale** 132 €: Zeilen mit Anrechnung (169, 719, 720, 721, 722, 300, 723, 159, 724) wirken erst über 132 €; 717, 274, 158 und die Differenz zur Telearbeitspauschale kommen dazu. Die Pauschale gilt nur mit einem Lohnzettel aus einem aktiven Dienstverhältnis.
6. **Hinweise** tragen nur einen Code (`VeranlagungHinweisCode`), eine Schwere, Zeile, Bezug und Betrag; den deutschen Satz bildet die Anwendung.

Ein Jahr ohne Regelwerk oder ohne Regeln für die Veranlagung ergibt `RegelwerkNotFoundException`; es gibt keinen Rückgriff auf ein anderes Jahr.

## Regeln je Jahr

| Regel | 2024 | 2025 | 2026 | 2027 |
|---|---|---|---|---|
| Kennzahlen L 1 | Formular 2024 (gleich wie 2025; KZ 158 „für Homeoffice“) | Formular 2025 | Formular 2026 (gleich wie 2025) | **vorläufig** Formular 2026 |
| Werbungskostenpauschale (§ 16 Abs. 3 EStG) | 132 € | 132 € | 132 € | 132 € |
| Telearbeitspauschale (§ 26 Z 9 lit. a EStG) | Homeoffice-Pauschale: 3 € je Homeoffice-Tag, höchstens 100 Tage | 3 € je Tag, höchstens 100 Tage | 3 € je Tag, höchstens 100 Tage | abgeschafft |
| Kürzung digitaler Arbeitsmittel (§ 16 Abs. 1 Z 7 EStG) | um Homeoffice-Pauschale und Differenz | um Telearbeitspauschale und Differenz | ebenso | keine |
| Ergonomisches Mobiliar (§ 16 Abs. 1 Z 7a EStG) | bis 300 € im Jahr, ab 26 Homeoffice-Tagen, Vortrag | bis 300 € im Jahr, ab 26 Telearbeitstagen, Vortrag | ebenso | bis 300 € im Jahr bei Vereinbarung mit dem Arbeitgeber, ohne Tage, Vortrag |
| Kirchenbeitrag (§ 18 Abs. 1 Z 5 EStG) | höchstens 600 € (erstmals für 2024) | 600 € | 600 € | 600 € |
| Veranlagungsfreibetrag | 730 €, eingeschliffen bis 1.460 € (bis 19.7.2024 § 41 Abs. 3, danach § 39 Abs. 5 EStG) | 730 € (§ 39 Abs. 5 EStG), eingeschliffen bis 1.460 € | ebenso | ebenso |
| Pflichtveranlagung (§ 41 Abs. 1 EStG) | Z 1, Z 2, Z 3 (§ 69), Z 13 (Homeoffice-Pauschale) | Z 1, Z 2, Z 3 (§ 69), Z 13 (Telearbeitspauschale) | Z 1, Z 2, Z 10 (§ 69), Z 12 lit. f | Z 1, Z 2, Z 10 |
| Erklärungsgrenze (§ 42 Abs. 1 Z 3 EStG) | 13.981 € | 14.517 € | 14.769 € | 15.104 € |
| Abgabe Pflichtveranlagung (§ 134 Abs. 1 BAO) | 30.04.2025 / 30.06.2025 | 30.04.2026 / 30.06.2026 | 30.04.2027 / 30.06.2027 | 02.05.2028 / 30.06.2028 |
| Antragsveranlagung (§ 41 Abs. 2 EStG) | bis 31.12.2029 | bis 31.12.2030 | bis 31.12.2031 | bis 31.12.2032 |

Fristen, die auf ein Wochenende, einen Feiertag, den Karfreitag oder den 24. Dezember fallen, enden am nächsten Werktag (§ 108 Abs. 3 BAO, `Feiertage.Fristende`); deshalb endet die Papierfrist für 2027 am 2. Mai 2028.

**2024 heißt Homeoffice.** Bis 2024 sprechen Gesetz, Formular und Lohnzettel von „Homeoffice“ (Homeoffice-Tage, das Homeoffice-Pauschale), ab 2025 von „Telearbeit“ (§ 124b Z 453 EStG). Die Regeln sind dieselben. Die Wörter hängen am Regelwerk (`TelearbeitRegel.Begriffe`, `TelearbeitBegriffe.Homeoffice`); Seite, Hinweise und PDF sagen für 2024 „Homeoffice“, im Code heißt alles weiter `Telearbeit…`.

### Kennzahlen (2024 bis 2026, für 2027 übernommen)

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

- **2024 bis 2026:** Fällig sind 3 € je Telearbeitstag (2024: Homeoffice-Tag) laut Lohnzettel, höchstens 100 Tage. Was der Arbeitgeber weniger steuerfrei gezahlt hat, berücksichtigt das Finanzamt automatisch als Werbungskosten (nicht eintragen), außer bei einem Arbeitszimmer. Hat er mehr gezahlt (auch über mehrere Arbeitgeber zusammen), ist das ein Fall der Pflichtveranlagung. Digitale Arbeitsmittel (Positionen und AfA-Anteile zusammen) werden um den fälligen steuerfreien Teil plus die Differenz gekürzt, nie unter null.
- **Mobiliar:** Mit erfüllter Voraussetzung zuerst der Vortrag (ältere Beträge zuerst), dann die Ausgaben des Jahres, zusammen höchstens 300 €; der Rest geht ins nächste Jahr. Ohne Voraussetzung wird nichts abgezogen und alles vorgetragen (BFG RV/7101397/2024). Die Tage mehrerer Arbeitgeber zählen zusammen.
- **Ab 2027:** keine Telearbeitspauschale, keine Kürzung, keine Differenz; Mobiliar setzt eine Vereinbarung mit dem Arbeitgeber voraus (`TelearbeitVereinbart`), keine Mindesttage.

### Pflichtveranlagung

- Nebeneinkünfte über 730 € (730,00 nein, 730,01 ja). Der Freibetrag: bis 730 € die Einkünfte selbst, darüber 730 € minus den übersteigenden Betrag, ab 1.460 € nichts; für einen Verlust nichts.
- Zeitweise gleichzeitig zwei Bezüge (Arbeitgeber oder Pension) von **verschiedenen** Stellen; zwei überlappende Lohnzettel derselben Stelle ergeben nur einen Hinweis.
- Krankengeld und andere Bezüge nach § 69 EStG: Das Finanzamt veranlagt von Amts wegen; § 42 Abs. 1 Z 3 EStG nennt diesen Fall nicht (auch 2024 nicht: die Liste dort ist „§ 41 Abs. 1 Z 1, 2, 5, 6, 7, 12, 13, 14, 15, 16, 17 oder 18“), eine Abgabefrist gilt dafür nicht.
- Arbeitslosengeld (AMS) ist kein Pflichtfall, kann aber die Steuer auf den Rest des Jahres erhöhen (Hochrechnung, § 3 Abs. 2 EStG): Hinweis.
- `PflichtveranlagungErgebnis.Frist` ist die Frist bis Ende Juni, wenn ein Fall mit Erklärungspflicht vorliegt (streng nur bei einem Einkommen über der Erklärungsgrenze, das hier nicht gerechnet wird), sonst das Ende der Antragsveranlagung.

## Vorläufig

- **2027: Kennzahlen des L 1.** Das Formular 2027 ist nicht veröffentlicht (Stand 3. Dezember 2026). Verwendet werden die Kennzahlen 2026; `Jahresregelwerk.Vorlaeufig` trägt dafür einen Punkt mit `RegelwerkBereich.Veranlagung` („Arbeitnehmerveranlagung 2027 vorläufig: …“), die Rechnung einen Hinweis `RegelwerkVorlaeufig`. Alle anderen Werte 2027 sind kundgemacht und geprüft.
- **2024: nichts vorläufig.** Jeder Wert ist in der für 2024 geltenden Fassung gelesen (RIS mit `FassungVom=2024-06-30` und `2024-12-31`, BMF-Unterlagen zur Veranlagung 2024). Was sich nicht abbilden lässt, fehlt ausdrücklich statt geschätzt: die Kleinunternehmerregelung 2024 (35.000 € netto, einmal in fünf Jahren um bis zu 15 % überschreitbar) und damit auch die GSVG-Umsatzgrenze 2024. Eine Rechnung als Kleinunternehmer mit Datum 2024 lehnt die Anwendung ab; der Zähler sagt für 2024, dass er die Regel nicht abbildet. Das betrifft die Veranlagung nicht.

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

Für 2024 (gelesen am 3. Dezember 2026, Fassungen jeweils mit `FassungVom=2024-06-30` und `2024-12-31`):

- § 26 Z 9 lit. a EStG (Homeoffice-Pauschale 3 €, 100 Tage) – Fassungen BGBl. I Nr. 108/2022 und Nr. 144/2024 (ab 10.10.2024), inhaltlich gleich; „Telearbeit“ erst ab 2025 (§ 124b Z 453 EStG).
- § 16 Abs. 1 Z 7 und Z 7a EStG (Kürzung digitaler Arbeitsmittel, Mobiliar bis 300 € ab 26 Homeoffice-Tagen mit Vortrag) – Fassungen BGBl. I Nr. 153/2023 und Nr. 144/2024; § 124b Z 373 und 374 ohne Enddatum; § 16 Abs. 3 (132 €).
- § 18 Abs. 1 Z 5 EStG (Kirchenbeitrag 600 €) in der Fassung BGBl. I Nr. 12/2024, erstmals für die Veranlagung 2024 (§ 124b Z 448 EStG).
- § 41 Abs. 3 EStG (bis 19.7.2024) und § 39 Abs. 5 EStG (ab 20.7.2024, BGBl. I Nr. 113/2024, § 124b Z 460): Veranlagungsfreibetrag 730 €.
- § 41 Abs. 1 Z 1, 2, 3 und 13, Abs. 2 EStG in den Fassungen BGBl. I Nr. 200/2023 und 144/2024.
- § 42 Abs. 1 Z 3 EStG in der Fassung BGBl. I Nr. 188/2023 (gültig 1.1.–9.10.2024): 13.981 € für die Fälle „§ 41 Abs. 1 Z 1, 2, 5, 6, 7, 12, 13, 14, 15, 16, 17 oder 18“.
- § 134 Abs. 1 BAO in der Fassung BGBl. I Nr. 113/2024 (ab 20.7.2024): 30.4.2025 (Mittwoch), elektronisch 30.6.2025 (Montag).
- BMF, FinanzOnline/Softwarehersteller, Arbeitnehmerveranlagung 2024, Allgemeines (Stand 2.10.2024): https://www.bmf.gv.at/dam/jcr:59b21231-3da6-4437-9ce0-41f8896ebad5/BMF_Allgemeines_Arbeitnehmerveranlagung_2024.2024-10-02-11-15-44.pdf – KZ 158 „Gesamte Ausgaben für ergonomisch geeignetes Mobiliar für Homeoffice“.
- BMF, XSD-Schema Arbeitnehmerveranlagung 2024: https://www.bmf.gv.at/dam/jcr:2b483742-3726-4b40-93f9-fac621c6e48d/BMF_XSD_Schema_Arbeitnehmerveranlagung_2024.2024-10-02-11-15-44.xsd – dieselben Kennzahlen wie 2025.
- BMF, Steuerbuch 2025 (für die Veranlagung 2024): https://www.bmf.gv.at/dam/jcr:060eafef-ba40-43e1-bce2-ac046673681c/250506_Steuerbuch2025_DE_BF.2025-05-07-15-40-48.pdf – Muster L 1 2024, KZ 169 „ohne Kürzung um ein allfälliges Homeoffice-Pauschale“.
- BFG-Newsletter 01/2025 zu RV/7101397/2024 (Mobiliar-Vortrag nur in einem Jahr mit 26 Tagen).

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
12. **In einem früheren Jahr zu wenig abgeschrieben:** Ein Arbeitsmittel wird mit dem Buchwert übernommen, der sich aus den früheren Veranlagungen ergibt. Ist er höher als der Plan rechnet, weil in einem Jahr weniger abgesetzt wurde, setzt die Anwendung im ursprünglich letzten Jahr nur den Betrag des ursprünglichen Plans an (mit Halbjahresregel die halbe Jahresabschreibung) und den Rest im Jahr danach. Drei Lesarten: (a) wie gebaut, der Plan läuft länger; (b) der ganze Rest im ursprünglich letzten Jahr, höchstens eine volle Jahresabschreibung; (c) der zu wenig abgesetzte Betrag ist verloren und lässt sich nur im damaligen Jahr berichtigen. Welche gilt? Stand im Code und was davon abhängt: Zeile „Befund: Abschreibung …“ in `docs/UMSETZUNGSPLAN.md`.

## Anwendung

Die Anwendung sammelt die Grundlagen eines Mandanten, lässt den Fachkern rechnen und ordnet nur an; sie rechnet selbst keinen Betrag. Umsetzung: `src/HumerBuchhaltung.Infrastructure/Veranlagung/` (`VeranlagungService`, `VeranlagungDaten`, `VeranlagungStandardkategorien`), Sätze in `src/HumerBuchhaltung.Application/Veranlagung/VeranlagungTexte.cs`, PDF in `Export/PdfVeranlagung.cs`. Die Seite ist für jeden Mandanten erreichbar; das Menü bietet sie einer Privatperson an.

### Woher die Zahlen kommen

- **Zeile einer Kategorie:** Jede Kategorie kann eine Zeile der Veranlagung tragen (`veranlagungZeile`, der Name des Werts von `VeranlagungZeile`, genau so geschrieben). Eine Kategorie „nicht ansetzbar“ trägt keine. Der Import und Export der Stammdaten führt das Feld mit. „Standardkategorien anlegen“ legt die üblichen Kategorien einer Arbeitnehmerveranlagung an, nur was fehlt (gleiche Art und Zeile oder gleicher Name gilt als vorhanden); zweimal aufgerufen ändert es nichts.
- **Welche Buchungen zählen:** bestätigte, bezahlte Buchungen nach der Jahresregel der Einnahmen-Ausgaben-Rechnung (`Periodenzuordnung.EinnahmenAusgabenJahr`: das Jahr der Zahlung, außer eine Person hat die Buchung um den Jahreswechsel bewusst dem Nachbarjahr zugeordnet). Vorschläge zählen nicht. Ein Storno zählt mit umgekehrten Beträgen in seinem eigenen Zahlungsjahr, wie in der Einnahmen-Ausgaben-Rechnung.
- **Position:** je Position mit Zeile der Bruttobetrag mit dem Privatanteil der Position. Eine Einnahme (Erstattung) zählt negativ und mindert ihre Zeile. Bei Nebeneinkünften ist es umgekehrt (Einnahme positiv, Ausgabe negativ), ohne Privatanteil. Der Schritt nennt Buchung, Bezeichnung, Zahlungstag und ob ein Beleg da ist. Fällt die Zahlung über die Jahresregel in das Nachbarjahr, trägt der Schritt den 1. Jänner bzw. 31. Dezember des gerechneten Jahres.
- **Ohne Zeile:** Buchungen des Jahres mit mindestens einer Position ohne Zeile werden gezählt (`ohneZeile`, Anzahl und Bruttosumme dieser Positionen); sie zählen nicht.
- **Nicht bezahlt:** Eine bestätigte Buchung ohne Zahlungstag zählt nirgends (§ 19 EStG). Damit eine Ausgabe nicht still fehlt, nennt `nichtBezahlt` (Anzahl, Summe) die bestätigten Buchungen ohne Zahlungstag, deren Belegdatum im Jahr liegt und die mindestens eine Position mit Zeile haben; die Summe ist das Brutto dieser Positionen mit dem Vorzeichen, mit dem sie zählen würden (Ausgabe positiv, Erstattung negativ, Nebeneinkünfte umgekehrt). Nicht dabei: Vorschläge, eine unbezahlte Buchung, die vor der Zahlung storniert wurde, samt ihrem Storno (wie in der Einnahmen-Ausgaben-Rechnung), und die verknüpfte Anschaffung eines Arbeitsmittels (es zählt über seine Inbetriebnahme). Mit dem Zahlungstag zählt die Buchung im Jahr der Zahlung. Auch im Jahr ohne Regeln geliefert; das PDF nennt sie unter „Hinweise“. Einen eigenen Hinweis des Fachkerns gibt es dafür nicht; die Oberfläche bildet ihn.
- **Arbeitsmittel:** Ein Wirtschaftsgut des Anlagenverzeichnisses mit Zeile (nur Digitale Arbeitsmittel, Arbeitsmittel, Ergonomisches Mobiliar) und Privatanteil wird zum Arbeitsmittel. Wie es zählt, entscheidet an einer Stelle `ArbeitsmittelBehandlungen.Fuer` (`Domain/Veranlagung/ArbeitsmittelBehandlung.cs`), die auch der Rechner verwendet: `Mobiliar` für Ergonomisches Mobiliar (nie abgeschrieben, zählt im Jahr der Inbetriebnahme), `Sofortabzug` bis zur GWG-Grenze (brutto) oder mit einem Jahr Nutzungsdauer, sonst `Abschreibung` nach dem Plan der Anlagen. Mobiliar mit Übernahme aus früheren Jahren wird abgelehnt (der Vortrag steht in den Einstellungen). Ein Privatanteil ohne Zeile wird abgelehnt. Anlagenverzeichnis und Einnahmen-Ausgaben-Rechnung rechnen mit den beiden Feldern nicht; für einen Betrieb bleibt alles, wie es war.
- **Plan und Veranlagung:** Das Anlagenverzeichnis zeigt auch für ein Arbeitsmittel den Abschreibungsplan der Anlagen, unverändert. Daneben steht `veranlagungBehandlung` (`Abschreibung` | `Sofortabzug` | `Mobiliar`), bestimmt mit dem Regelwerk des Jahres der Inbetriebnahme; ohne Zeile oder ohne Regelwerk für dieses Jahr `null`. Bei `Sofortabzug` und `Mobiliar` folgt die Veranlagung dem Plan nicht; die Oberfläche zeigt dann statt des Plans einen Satz. Der Rechner selbst entscheidet mit dem Regelwerk des gerechneten Jahres; solange die GWG-Grenze gleich bleibt (1.000 € in 2024 bis 2027), ist das dasselbe.
- **Keine doppelte Zählung:** Wie in der Einnahmen-Ausgaben-Rechnung entscheidet die Verknüpfung: Ist eine Buchung als Anschaffung eines Arbeitsmittels verknüpft (`Wirtschaftsgut.BuchungId`), zählen sie und ihr Storno weder als Position noch unter „ohne Zeile“; es zählt die Abschreibung. Die Standardkategorie „Anschaffung Arbeitsmittel (über der Grenze)“ hat keine Zeile. Eine unverknüpfte Position über der GWG-Grenze meldet der Fachkern (`PositionUeberGwgGrenze`).
- **Lohnzettel:** Arbeitgeber → aktive Bezüge, Pension → Pension, Arbeitsmarktservice → Arbeitslosengeld, Krankenkasse → Krankengeld, **Sonstige → sonstige Bezüge nach § 69 (Annahme)**: Eine sonstige auszahlende Stelle stellt den Lohnzettel meist nach § 69 EStG aus (Krankengeld, Rehabilitationsgeld, Bauarbeiter-Urlaubskasse); im Zweifel ist der Fall damit eine Veranlagung von Amts wegen, nicht eine übersehene Pflicht. Homeoffice-Tage → Telearbeitstage, Homeoffice-Pauschale des Arbeitgebers → steuerfreie Telearbeitspauschale.
- **Einstellungen des Jahres** (`VeranlagungJahr`, höchstens eine je Mandant und Jahr): Mobiliar-Vortrag als Startwert, Vereinbarung über Telearbeit (ab 2027), Notiz; Version beginnt bei 1, gespeichert wird nur auf der gelesenen Version (0, solange keine gespeichert ist).
- **Mobiliar-Vortrag** in ein Jahr: der eingegebene Startwert (`Eingegeben`); sonst der Vortrag ins Folgejahr des Vorjahres (`AusVorjahr`) – aus dessen gültiger Einreichung, sonst jetzt gerechnet (rekursiv bis zum ersten Jahr mit Regeln); sonst keiner (`Keiner`).

### Einreichung

- Die Anwendung reicht nichts ein. Eine Person markiert das Jahr als in FinanzOnline eingereicht, mit dem Tag (nach dem Jahr, nicht in der Zukunft). Gespeichert werden die Zahlen, wie sie in diesem Moment gerechnet sind: je Zeile Kennzahl, Einzutragen, Anzusetzen; Anzahl und Summen der Lohnzettel (KZ 245, 260); Mobiliar-Vortrag ins Folgejahr.
- Eine Einreichung wird nie geändert oder gelöscht (Regel beim Speichern im `AuditInterceptor`, Protokoll). Sie kann einmal mit Grund zurückgenommen werden, nur die gültige. Eine Berichtigung ist eine neue Einreichung, die die gültige nennt; eine zweite ohne diesen Verweis ergibt 409. Gültig ist das Ende der Kette nicht zurückgenommener Berichtigungen; zwei gefilterte eindeutige Indizes halten das auch bei gleichzeitigen Anfragen ein. Wird eine Berichtigung zurückgenommen, gilt wieder die davor.
- Danach rechnet das Jahr weiter; `eingereicht.abweichungen` nennt, was sich seither geändert hat (je Zeile Einzutragen, bei Gleichheit Anzusetzen; Lohnzettel; Mobiliar-Vortrag). Das Folgejahr rechnet mit dem eingereichten Vortrag.
- Geschlossene Jahre (Jahresabschluss) sperren die neuen Felder an Kategorie und Wirtschaftsgut nicht eigens; was nach einer Einreichung geändert wird, zeigen die Abweichungen.

### Startseite

Nur bei einer Privatperson und für das Vorjahr von heute (in Österreich), wenn es Regeln hat und keine gültige Einreichung: „Lohnzettel {Jahr} fehlt“ ab dem 1. März, wenn Ausgaben oder Arbeitsmittel da sind, aber kein Lohnzettel; sonst mit Lohnzettel oder Ausgaben „Veranlagung {Jahr} offen“ mit der Frist der Pflichtveranlagung (`offene-punkte` → `veranlagung`). Als nächster Schritt (`Veranlagung`) steht der Punkt bei einer Frist von höchstens 14 Tagen wie eine Frist, sonst nach dem Geld und vor fehlenden Buchungen.

### Demo

„Anna Muster privat“ (`DemoVeranlagungSeeder`, nach den Lohnzetteln): Standardkategorien, Buchungen 2025 und 2026 mit erfundenen Lieferanten und Beispielbelegen (eine Spende ohne Beleg), Bildschirm mit Privatanteil, Bürostuhl über dem Höchstbetrag (Vortrag nach 2026), Nebeneinkunft, Erstattung einer Fortbildung, Notebook über der Grenze im Anlagenverzeichnis mit 20 % Privatanteil. 2025 bleibt offen. Für 2024 hat die Demo bewusst keine Daten: 2025 bleibt so ohne Vortrag aus Vorjahren, und das Jahr 2024 lässt sich im Jahreswähler leer ansehen.

## Schnittstelle

Alle Adressen unter `/api/mandanten/{mandantId}`; JSON in camelCase, Aufzählungen als Text (Name des Werts), Daten als `JJJJ-MM-TT`, Beträge als Zahl.

| Methode und Adresse | Name | Antwort |
|---|---|---|
| `GET veranlagung?jahr=2025` | `GetVeranlagung` | `VeranlagungView`; 400 ohne oder außerhalb 2000–2100 |
| `PUT veranlagung/einstellungen?jahr=2025` | `SetVeranlagungEinstellungen` | `VeranlagungEinstellungen`; 400, 409 bei veralteter Version |
| `POST veranlagung/einreichungen` | `CreateVeranlagungEinreichung` | `VeranlagungEinreichungView`; 400, 409 (schon eine gültige oder falscher Verweis), 422 ohne Regeln |
| `POST veranlagung/einreichungen/{id}/zuruecknahme` | `ZuruecknehmenVeranlagungEinreichung` | `VeranlagungEinreichungView`; 400 ohne Grund, 404, 409 wenn nicht die gültige |
| `POST veranlagung/standardkategorien` | `CreateVeranlagungStandardkategorien` | `{ angelegt: StandardkategorieView[], vorhanden: StandardkategorieView[] }` |
| `GET export/pdf/veranlagung?jahr=2025` | `ExportVeranlagungPdf` | PDF als Anhang; 422 ohne Regeln |

Eingaben:

```json
PUT einstellungen   { "mobiliarVortragStart": 120.00, "telearbeitVereinbart": false, "notiz": "…", "version": 0 }
POST einreichungen  { "jahr": 2025, "datum": "2026-03-20", "berichtigtEinreichungId": null }
POST zuruecknahme   { "grund": "Versehentlich markiert." }
Kategorie           { …, "veranlagungZeile": "Fachliteratur" }
Wirtschaftsgut      { …, "privatanteilProzent": 20, "veranlagungZeile": "DigitaleArbeitsmittel" }
```

`VeranlagungView` (ein Jahr ohne Regeln: `regelnVorhanden: false`, nur `jahr`, `jahreMitRegeln`, `einstellungen`, `einreichungen`, `ohneZeile`, `nichtBezahlt`, alles andere leer oder `null`):

```json
{
  "jahr": 2025,
  "regelnVorhanden": true,
  "jahreMitRegeln": [2024, 2025, 2026, 2027],
  "einstellungen": { "jahr": 2025, "mobiliarVortragStart": null, "telearbeitVereinbart": false, "notiz": null, "version": 0 },
  "zeilen": [{
    "code": "DigitaleArbeitsmittel", "kennzahl": "169", "name": "…", "gruppe": "Werbungskosten", "erfassung": "Eintragen",
    "summe": 167.40, "anzusetzen": 41.40, "einzutragen": 167.40,
    "herleitung": [{
      "art": "Position", "betrag": 167.40, "ausgangsbetrag": 279.00, "privatanteilProzent": 40, "rundung": 0, "tage": null,
      "abschreibung": null,
      "referenz": { "art": "Buchung", "id": "…", "bezeichnung": "Bildschirm 27 Zoll" },
      "datum": "2025-02-11", "mitBeleg": true
    }]
  }],
  "gruppen": [{ "gruppe": "Werbungskosten", "betrag": 0, "einzutragen": 0 }],
  "werbungskosten": { "mitAnrechnung": 0, "ohneAnrechnung": 0, "telearbeitDifferenz": 0, "pauschaleAnwendbar": true, "pauschale": 132, "ueberDerPauschale": 0, "insgesamt": 0 },
  "telearbeit": { "telearbeitstage": 42, "anrechenbareTage": 42, "pauschale": 126, "vomArbeitgeberSteuerfrei": 126, "differenz": 0, "zuVielSteuerfrei": 0, "kuerzungDigitaleArbeitsmittel": 126 },
  "mobiliar": { "aufwandDesJahres": 489, "vortragAusVorjahren": 0, "voraussetzung": true, "vortragVerwendet": 0, "aufwandVerwendet": 300, "anzusetzen": 300, "vortragInsFolgejahr": 189, "vortragQuelle": "Keiner", "vortragAusJahr": null, "vortragAusEinreichung": false },
  "nebeneinkuenfte": { "summe": 450, "freibetrag": 450, "steuerpflichtig": 0, "erklaerungE1": false },
  "pflichtveranlagung": { "pflicht": false, "gruende": [{ "grund": "…", "fundstelle": "…", "erklaerungspflichtUeberGrenze": false, "text": "…" }], "erklaerungsgrenze": 14517, "abgabePapier": "2026-04-30", "abgabeElektronisch": "2026-06-30", "antragBis": "2030-12-31", "frist": "2030-12-31", "text": "…" },
  "lohnzettel": { "anzahl": 1, "steuerpflichtigeBezuege": 0, "anrechenbareLohnsteuer": 0, "pendlerpauschale": 0, "pendlereuro": 0 },
  "hinweise": [{ "code": "OhneBeleg", "schwere": "BitteAnsehen", "text": "…", "zeile": "Spenden", "verweis": { "art": "Buchung", "id": "…", "bezeichnung": "…" }, "betrag": null }],
  "eingereicht": { "einreichung": "VeranlagungEinreichungView", "abweichungen": [{ "art": "Zeile", "zeile": "Fachliteratur", "kennzahl": "720", "bezeichnung": "…", "eingereicht": 0, "jetzt": 49.90 }] },
  "einreichungen": ["VeranlagungEinreichungView, die neueste zuerst"],
  "vorjahr": null,
  "ohneZeile": { "anzahl": 0, "summe": 0 },
  "vorlaeufig": ["Arbeitnehmerveranlagung 2027 vorläufig: …"],
  "nichtBezahlt": { "anzahl": 2, "summe": 29.90 }
}
```

`VeranlagungEinreichungView`:

```json
{
  "id": "…", "jahr": 2025, "eingereichtAm": "2026-03-20", "eingetragenVon": "Anzeigename", "eingetragenAm": "2026-03-20T09:00:00+00:00",
  "zeilen": [{ "code": "ErgonomischesMobiliar", "kennzahl": "158", "name": "…", "einzutragen": 489.00, "anzusetzen": 300.00 }],
  "lohnzettelAnzahl": 1, "steuerpflichtigeBezuege": 0, "anrechenbareLohnsteuer": 0, "mobiliarVortragInsFolgejahr": 189.00,
  "berichtigtEinreichungId": null, "zurueckgenommenAm": null, "zurueckgenommenVon": null, "zuruecknahmeGrund": null, "gueltig": true
}
```

`vorjahr` ist gesetzt, wenn das Vorjahr Regeln und Daten hat (für 2026: `{ "jahr": 2025, "zeilen": [{ "code": "Fachliteratur", "kennzahl": "720", "name": "…", "vorjahr": 49.90, "jahr": 64.50 }] }`, je Zeile das Einzutragende).

`StandardkategorieView`: `{ "id": "…", "name": "Fachliteratur", "kind": "Ausgabe", "veranlagungZeile": "Fachliteratur" }`. Auf der Startseite (`GET offene-punkte`): `"veranlagung": { "art": "Offen" | "LohnzettelFehlt", "jahr": 2025, "titel": "Veranlagung 2025 offen", "faelligAm": "2030-12-31", "tageBis": 1489 }` oder `null`, dazu `"naechsterSchritt": "Veranlagung"`.

**Anlagenverzeichnis** (`/wirtschaftsgueter`): Für ein Wirtschaftsgut mit `veranlagungZeile` tragen
- die Liste `GET wirtschaftsgueter?jahr=2025` je Eintrag `zeilen[].veranlagungBehandlung` und
- die Einzelansicht `GET wirtschaftsgueter/{id}?jahr=2025` im Plan `plan.veranlagungBehandlung`

den Wert `"Abschreibung"`, `"Sofortabzug"` oder `"Mobiliar"` (Aufzählung `ArbeitsmittelBehandlung`, `Domain/Veranlagung/ArbeitsmittelBehandlung.cs`); sonst `null`. Der Plan daneben bleibt der Plan der Anlagen. Die Antworten auf Anlegen und Ändern (`WirtschaftsgutStand`) tragen das Feld nicht.

Die Werte der Aufzählungen: `VeranlagungZeile`, `VeranlagungGruppe`, `VeranlagungErfassung`, `VeranlagungSchrittArt`, `VeranlagungHinweisCode`, `PflichtveranlagungGrund` (Fachkern, `Domain/Regelwerk` und `Domain/Veranlagung`); `VeranlagungQuelle`, `MobiliarVortragQuelle`, `VeranlagungAbweichungArt`, `VeranlagungOffenArt` (`Application/Veranlagung/IVeranlagungService.cs`).

## Später

- Einkommensteuer nach Tarif, Absetzbeträge, Selbstbehalt und Spendengrenze, sobald das Einkommen gerechnet wird.
- Ein eigener Steuerschlüssel für Einnahmen einer Person ohne Unternehmereigenschaft; bis dahin tragen Erstattungen und Nebeneinkünfte „20 %“ mit 0,00 € Umsatzsteuer (sie fließen in keine UVA, weil eine Privatperson keine hat).
