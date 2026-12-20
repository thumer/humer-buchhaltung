# Jahr abschließen

Stand 02.12.2026 · Arbeitspaket S1-14 (Stufe 3, Zweig `s3-jahresabschluss`) · Anforderungen J-03 (Checkliste) und J-04 (Festschreibung, Aufbewahrung)

Sind die Erklärungen eines Jahres abgegeben, wird das Jahr unter „Auswertungen → Jahr abschließen“ (`/m/<Mandant>/abschluss?jahr=`) ausdrücklich abgeschlossen. Danach ändert sich nichts mehr, was in diesem Jahr zählt. Korrekturen laufen als eigene Vorgänge im offenen Jahr (Storno, neue Buchung, Stornorechnung).

Bis dahin ist der Abschluss für Buchungen die **einzige Sperre**: Eine Buchung lässt sich ändern und löschen, auch wenn ihr Zeitraum schon gemeldet ist; die Meldung behält ihre Werte, die UVA zeigt den Unterschied (`docs/AENDERN-STATT-STORNO.md`). Erst der Abschluss schreibt fest.

## Die eine Auskunft

Ob ein Jahr abgeschlossen ist, sagt allein der Datensatz `AbgeschlossenesJahr` (Tabelle `core.AbgeschlosseneJahre`, je Mandant und Jahr höchstens einer). Bis S1-14 galt ein Jahr als abgeschlossen, sobald irgendeine Buchung festgeschrieben war, die in seiner Einnahmen-Ausgaben-Rechnung zählt; diese Ableitung ist ersetzt. Gefragt wird an einer Stelle: `Jahresabschluesse` in `Infrastructure/Jahresabschluss` (über `BuchungenQuery.AbgeschlosseneJahreAsync` für Buchungen, Einnahmen-Ausgaben-Rechnung und Anlagen; direkt für Fahrten, Eigenverbrauch und Übernahme) bzw. `IJahresabschlussService.IstAbgeschlossenAsync` für andere Pakete.

Arbeitsregel: Jede Änderung an Daten, die einem Jahr zugeordnet sind, fragt diese Auskunft und lehnt im abgeschlossenen Jahr ab. Für Buchungen ist das die einzige Sperre; ob eine Buchung gemeldet ist, ist eine Auskunft (`BuchungView.Uva`), kein Schloss. `BuchungView.Gesperrt` heißt genau „hier nicht änderbar“, `Sperrgrund` sagt mit einem Satz, warum und was stattdessen geht.

Der Datensatz wird nie geändert oder gelöscht (Regel `AbgeschlossenBleibtStehen` beim Speichern); es gibt kein Wiederöffnen. Er steht im Änderungsprotokoll (wer, wann, Notiz, Zahl der festgeschriebenen Buchungen) und in der Sicherung.

## In welchen Jahren eine Buchung zählt

- **Einnahmen-Ausgaben-Rechnung:** das bewusst zugeordnete Jahr (`EaJahr`, 15-Tage-Regel), sonst das Jahr der Zahlung; unbezahlt in keinem.
- **UVA:** das Jahr des Voranmeldungszeitraums, in dem sie zählt (bei Buchungen, deren Vorsteuer nach der früheren Regel in einem späteren Zeitraum nachgeholt wurde, dieser Zeitraum); keines, solange sie unbezahlt keinem Zeitraum angehört, keine Kennzahl berührt oder der Mandant an dem Tag keine UVA hat.

Eine Buchung wird mit dem **späteren** dieser Jahre festgeschrieben (`AbgeschlossenesJahr.FestgeschriebenMit`). Eine Buchung lässt sich nicht halb sperren; deshalb:

| Fall | beim Abschluss von 2026 | Begründung |
|---|---|---|
| Bezahlt und gemeldet in 2026 | festgeschrieben | zählt nur in 2026 |
| Zahlung im Jänner 2027, der E/A 2026 zugeordnet (UVA im 1. Quartal 2027) | bleibt bestätigt, wird mit 2027 festgeschrieben | ihre UVA kommt erst; als „festgeschrieben“ könnte sie nicht mehr in die Meldung aufgenommen werden. Weil sie in der abgeschlossenen E/A 2026 zählt, lehnt jede Änderung trotzdem ab. Das neue Jahr 2027 wird dadurch **nicht** abgeschlossen |
| Gemeldet im 4. Quartal 2026, der E/A 2027 zugeordnet | bleibt gemeldet, wird mit 2027 festgeschrieben | ihre E/A ist noch offen; aus 2027 heraus in das abgeschlossene 2026 zuordnen geht nicht |
| Rechnung im Dezember 2026 unter Sollbesteuerung gemeldet, unbezahlt | bleibt gemeldet | die Zahlung im offenen Jahr muss noch eingetragen werden können; eine Zahlung mit Datum in 2026 wird abgelehnt |
| Unbezahlt mit Datum in 2026 (Istbesteuerung) | bleibt offen | zählt erst im Jahr der Zahlung |

## Checkliste

Der Server rechnet sie (`IJahresabschlussService.GetAsync`), die Seite zeigt sie nur. Jeder Punkt führt zur Seite, wo er erledigt wird.

**Hindert den Abschluss**

- Das Jahr ist nicht vorbei: abschließen frühestens am 1. Jänner des Folgejahres (Uhr über `TimeProvider`, Tag in Österreich).
- Vorschläge im Eingang, die bestätigt in dem Jahr zählen würden (Zahlung oder Zeitraum).
- Mit UVA: ein Voranmeldungszeitraum des Jahres ist nicht als gemeldet markiert. Zeiträume vor dem Beginn der Bücher in der Anwendung zählen als außerhalb gemeldet.

**Hinweis (Abschluss möglich)**

- Mit UVA: Die Bücher weichen von gemeldeten Zeiträumen ab (eine Buchung wurde nach der Meldung geändert, gelöscht oder dazugebucht). Die Vorschau nennt jeden solchen Zeitraum mit Kennzahl 095 gemeldet, laut Büchern und dem Unterschied (`JahresabschlussStand.UvaDifferenzen`) und das ganze Jahr gemeldet gegen laut Büchern je Kennzahl (`UvaVergleich`). Das hindert nicht: Eine Berichtigung meldet den Unterschied, sonst gleicht ihn die Jahreserklärung aus. Nach dem Abschluss bleiben die Buchungen, wie sie sind, und mit ihnen der Unterschied.
- Belege in der Belegprüfung, die bis Jahresende eingegangen sind.
- Buchungen ohne Beleg (dieselbe Zahl wie die gefilterte Buchungsliste).
- Unbezahlte Buchungen mit Datum im Jahr – sie bleiben offen.
- Anlagenverzeichnis mit Abschreibung des Jahres; Hinweis, wenn ein übernommener Buchwert vom berechneten abweicht.
- Eigenverbrauch des Jahres je Standort nicht übernommen (nur Mandanten mit Standort).
- Fahrten des Jahres nicht übernommen.
- Das Vorjahr hat Buchungen und ist nicht abgeschlossen.
- Bankzeilen mit Buchungsdatum im Jahr, die noch nicht geklärt sind (nur bei Mandanten mit importierten Auszügen; gezählt nach den Regeln der Bank).
- Prüfung (Prüflauf, `IPruefungService.StandAsync` für das Jahr): offene Fehler und Punkte zum Ansehen. Auch Fehler hindern nicht – der Mensch entscheidet, ob sie zählen; berichtigt oder „bewusst so“ entschieden wird auf der Seite „Prüfung“.
- Jahresmappe herunterladen: eine Empfehlung, ob sie geladen wurde, lässt sich nicht feststellen (der Export speichert nichts).

Der Abschluss ist nur für Mandanten mit Gewinnermittlung im Jahr möglich (dieselbe Regel wie das Menü, `src/app/bereiche.ts`).

## Abschließen

`POST /api/mandanten/{mandantId}/jahresabschluss/{jahr}` mit `bestaetigt: true`, dem `stand` der gelesenen Checkliste und einer freiwilligen Notiz. Der Stand wird neu gerechnet und verglichen (ein Fingerabdruck über Checkliste und die festzuschreibenden Buchungen samt Version), dann werden die Buchungen festgeschrieben und der Abschluss gespeichert – in einem Speichern, also einer Transaktion. Eine inzwischen geänderte Buchung lässt das Speichern an ihrer Version scheitern (409 „Inzwischen geändert“); zweimal gleichzeitig: einer gelingt, der andere bekommt 409 (eindeutiger Index). Eine serialisierbare Transaktion um die ganze Checkliste wäre sicherer gegen neue Buchungen im selben Augenblick, liest aber halb die Bücher und verklemmte sich unter Last mit anderer Arbeit; das Restfenster deckt die Regel beim Speichern. Die Startseite nennt das Vorjahr ruhig unter „Jahresabschluss“, sobald nichts mehr hindert – nie als nächsten Schritt vor einer Frist.

## Was danach abgelehnt wird

Jeweils mit einem Satz, was stattdessen geht:

- Buchungen: neu, ändern, löschen, Zahlung oder Zuordnung (`EaJahr`) in das Jahr oder aus ihm heraus, Storno mit Datum im Jahr. Ein Storno mit heutigem Datum bleibt möglich und zählt im offenen Jahr – das ist der Weg für eine Buchung des abgeschlossenen Jahres; im offenen Jahr wird statt storniert geändert oder gelöscht.
- Vorschläge: bestätigen in das Jahr; verwerfen geht.
- Rechnungen: ausstellen oder übernehmen mit Datum im Jahr, „bezahlt am“ im Jahr, Zahlung zurücknehmen. Die Stornorechnung heute bleibt möglich.
- Anlagen: jede Änderung, die die Abschreibung des Jahres ändert (wie bisher, nur mit der neuen Auskunft).
- Fahrten, Eigenverbrauch und ihre Übernahme in die Buchhaltung; die Übernahme der Quartalsmappen in das Jahr.
- Bank und Assistent über die Schritte der Bücher: eine Bankzeile, die eine Buchung im Jahr bezahlen würde, eine Zuordnung zurücknehmen, die eine Zahlung im Jahr gesetzt hat, eine Buchung aus einer Bankzeile im Jahr, eine Karte „Kategorie ändern“ an einer Buchung des Jahres (schließt als „nicht mehr möglich“). Ein Vorschlag aus Bank oder Assistent darf in den Eingang, bestätigt wird er nicht. Eine reine Zuordnung zu einer schon bezahlten Buchung des Jahres, die an der Buchung nichts ändert, bleibt möglich: Sie klärt nur die Bankzeile.
- Belege einer Buchung, die ein abgeschlossenes Jahr sperrt (festgeschrieben, oder in der abgeschlossenen E/A gezählt und erst mit dem Folgejahr festgeschrieben): lösen und verwerfen. Endgültig gelöscht wird auch kein Beleg, der laut Änderungsprotokoll je eine solche Buchung belegt hat (über `Buchung.LabelOf`, wie beim „je gemeldet“), also auch nicht beim Kleinunternehmer ohne UVA. Zuordnen eines fehlenden Belegs bleibt möglich.
- Stammdaten, soweit sie etwas des Jahres rechnen (siehe unten).

**Aufbewahrung, eine Regel:** sieben Jahre ab dem Ende des spätesten Jahres, in dem eine Buchung zählt (E/A oder UVA, § 132 BAO, „mindestens“). Ein Beleg zeigt das für seine Buchung („Aufzubewahren mindestens bis …“). Die Abschluss-Seite nennt für das Jahr 31.12.<Jahr+7>; Belege einer Buchung, die auch im Folgejahr zählt (Jänner-Zahlung, dem alten Jahr zugeordnet), zeigen ein Jahr mehr – das sagt die Seite dazu.

## Stammdaten eines abgeschlossenen Jahres

Gesperrt ist genau, was eine Zahl des abgeschlossenen Jahres ändern würde (`StammdatenSperre`, Feldfehler „Das Jahr … ist abgeschlossen …“ mit dem Weg über einen neuen Eintrag im offenen Jahr):

| Stammdaten | gesperrt | frei |
|---|---|---|
| Kategorie, die eine Buchung der abgeschlossenen E/A verwendet | Zeile der E/A und Kennzahl für das abgeschlossene Jahr, Art (Einnahme/Ausgabe), „nicht ansetzbar“ und Kostenart | Name, Sortierung, Notiz, Hinweis, aktiv, regelmäßig wiederkehrend (wirkt nur auf neue Zuordnungen, die im abgeschlossenen Jahr ohnehin abgelehnt werden), Zeilen anderer Jahre |
| Steuerprofil, dessen Geltungszeit ein abgeschlossenes Jahr berührt (ab „gültig ab“ bis zum nächsten Profil) | anlegen, ändern, löschen | die Notiz; ein neues Profil ab 1. Jänner eines offenen Jahres |
| Verteilungsschlüssel (Beteiligungen), dessen Geltungszeit ein abgeschlossenes Jahr berührt | ändern, neu im Jahr, löschen | unverändert speichern; ein neuer Schlüssel ab 1. Jänner eines offenen Jahres |

Bewusst nicht gesperrt: Personen, Geschäftspartner, Bankkonten, Standorte, technische Anlagen, Zählpunkte, Strecken, Vorlagen, Rechnungseinstellungen und Ausnahmen von der Pflichtversicherung. Sie beschreiben, rechnen aber keine Zahl eines abgeschlossenen Jahres: Fahrten speichern ihre Kilometer selbst, ein übernommener Eigenverbrauch rechnet aus seinem gespeicherten Stand, die Auswertung je Anlage hängt an der Kennung der Anlage, nicht an ihren Angaben, die Ausnahme von der Pflichtversicherung ist ein Zähler für die Sozialversicherung und kein Teil der Erklärung. Das Land eines Geschäftspartners ändert nur einen Hinweis beim Erfassen.

## Regel beim Speichern

`AbgeschlossenBleibtStehen` hält im Änderungsprotokoll-Interceptor fest, was durchrutschen könnte (etwa ein Schritt genau im Moment des Abschlusses): bestätigte Buchungen der abgeschlossenen E/A (außer den Schritten der Meldung: in eine Meldung aufnehmen, und festschreiben), Wirtschaftsgüter mit Wirkung auf die Abschreibung des Jahres, Fahrten, Übernahme der Fahrtenliste, Eigenverbrauch samt Quellen und Rechnungszeilen, Belege gesperrter Buchungen. Sie wirft `JahrAbgeschlossenException`; die API beantwortet sie an einer Stelle (Middleware `JahrAbgeschlossenAntwort`) wie die Ablehnung der Dienste: 409 „Jahr abgeschlossen“, nie als Fehler.

Auswertungen (Einnahmen-Ausgaben-Rechnung, UVA, Anlagen, Export) zeigen das Jahr als abgeschlossen.

## Grenzen und Offenes

- Restfenster: Die Regel beim Speichern liest den Abschluss, bevor sie schreibt. Speichert jemand genau in den Millisekunden zwischen dieser Prüfung und dem Schreiben, während der Abschluss läuft, kann der Schritt noch durchgehen. Bei einer Familie mit wenigen Benutzern hingenommen.
- Ob ein Vorjahr vor dem Abschluss abgeschlossen sein muss, ist fachlich nicht geklärt; die Anwendung weist nur darauf hin.
- Ob vor dem Abschluss wirklich alle UVA gemeldet sein müssen, ist eine Annahme (vorsichtig: ja). Ein Unterschied zwischen Meldung und Büchern hindert dagegen nicht: Nach der Jahreserklärung (U 1) wären Berichtigungen einzelner Voranmeldungen ohnehin nicht mehr üblich.
- Ein Mandant ohne UVA (Kleinunternehmer) hat keinen UVA-Punkt; sonst gilt dasselbe.
- Die Jahresmappe wird nicht gespeichert; ob sie heruntergeladen wurde, weiß die Anwendung nicht.
