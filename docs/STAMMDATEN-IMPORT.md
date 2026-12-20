# Stammdaten einspielen

Ganze Mandanten samt Stammdaten lassen sich aus einer Datei anlegen. So kommen die echten Stammdaten ins System, ohne je im Repository zu stehen: Die Datei liegt privat außerhalb des Repositorys und wird einmal hochgeladen.

## Ablauf

1. Als Administrator anmelden, **Verwaltung → Mandanten → Stammdaten einspielen**.
2. Datei wählen. Sie wird zuerst nur geprüft; angezeigt wird, was angelegt würde und wo Fehler sind.
3. Ist die Datei fehlerfrei, übernimmt **Einspielen** sie – vollständig oder gar nicht.

Regeln:

- Es werden nur **neue** Mandanten angelegt. Gibt es einen Mandanten mit demselben Namen schon, bleibt er unverändert und wird übersprungen. Der Import ist damit kein Weg, bestehende Daten zu lesen oder zu ändern.
- Enthält die Datei irgendeinen Fehler, wird nichts gespeichert.
- Zugeordnet werden nur Zugänge, die es schon gibt (Abgleich über die E-Mail-Adresse). Unbekannte Adressen werden gemeldet und lassen sich später unter „Mandanten“ zuordnen.
- Wer einspielt, bekommt dadurch keinen Zugriff auf den Mandanten.

## Aufbau der Datei

JSON mit einer Liste `mandanten`. Ein vollständiges Beispiel mit erfundenen Daten ist `src/HumerBuchhaltung.Infrastructure/Stammdaten/seed.demo.json`; daraus entstehen auch die Mandanten des Demo-Modus.

```json
{
  "mandanten": [
    {
      "name": "Sonnenstrom Muster GesbR",
      "type": "Personengemeinschaft",
      "users": ["anna.muster@example.invalid"],
      "stammdaten": { "officialName": "Muster Anna u Bernd", "uid": "ATU12345678" },
      "personen": [
        { "key": "anna", "data": { "firstName": "Anna", "lastName": "Muster" } }
      ],
      "verteilungen": [
        { "validFrom": "2012-04-01", "anteile": [ { "person": "anna", "sharePercent": 100 } ] }
      ],
      "steuerprofile": [
        { "validFrom": "2012-04-01", "gewinnermittlung": "EinnahmenAusgabenRechnung", "umsatzsteuer": "Regelbesteuerung", "verzichtAufKleinunternehmerbefreiung": true, "uvaZeitraum": "Quartal", "versteuerungsart": "Istbesteuerung" }
      ],
      "bankkonten": [ { "label": "Firmenkonto", "iban": "AT61 1904 3002 3457 3201", "isActive": true } ],
      "kategorien": [
        { "key": "einspeisung", "data": { "name": "Einspeisung", "kind": "Einnahme", "isActive": true, "sortOrder": 10, "auswertungszeilen": [ { "jahr": 2026, "zeile": "Erloese" } ] } },
        { "key": "eigenleistung", "data": { "name": "Eigenleistung der Beteiligten", "kind": "Ausgabe", "isActive": true, "sortOrder": 90, "nichtAnsetzbar": true, "nichtAnsetzbareKostenart": "EigeneArbeitsleistung" } }
      ],
      "geschaeftspartner": [
        { "key": "abnehmer", "defaultKategorie": "einspeisung", "data": { "name": "Stromabnehmer Muster AG", "isCustomer": true, "defaultSteuerschluessel": "RC" } }
      ],
      "standorte": [ { "key": "wiese", "data": { "name": "Musterwiese" } } ],
      "anlagen": [
        { "key": "tracker", "standort": "wiese", "data": { "name": "PV Tracker", "kind": "Photovoltaik", "powerKwp": 18.4, "einspeisung": "Volleinspeisung" } }
      ],
      "zaehlpunkte": [
        { "standort": "wiese", "anlage": "tracker", "data": { "label": "Einspeisung Wiese", "direction": "Einspeisung" } }
      ],
      "vorlagen": [
        { "geschaeftspartner": "abnehmer", "kategorie": "einspeisung", "anlage": "tracker", "data": { "bezeichnung": "Gutschrift Einspeisung Musterwiese", "art": "Einnahme", "steuerschluessel": "RC", "rhythmus": "Monatlich", "erwartetBrutto": 180.00, "zahlungsweg": "Bank", "erwartetAb": "2026-01-01", "isActive": true } }
      ]
    }
  ]
}
```

### Später hinzugekommene Felder

Alle Felder dieses Abschnitts sind freiwillig. Eine Datei ohne sie wird genau so eingespielt wie vorher; fehlt ein Feld, gilt der Wert in der letzten Spalte.

| Wo | Feld | Bedeutung | Ohne Angabe |
|---|---|---|---|
| `steuerprofile[]` | `versteuerungsart` | Wann die Umsatzsteuer entsteht: mit der Zahlung (`Istbesteuerung`) oder mit der Leistung (`Sollbesteuerung`). | `Istbesteuerung` |
| `kategorien[].data` | `auswertungszeilen` | Je Jahr die Zeile der Einnahmen-Ausgaben-Rechnung, höchstens eine je Jahr: `[ { "jahr": 2026, "zeile": "Erloese" } ]`. Die Zeile muss es im Regelwerk des Jahres geben und zur Art passen. | keine (in der Auswertung „nicht zugeordnet“) |
| `kategorien[].data` | `regelmaessigWiederkehrend` | Zahlungen bis 15 Tage um den Jahreswechsel zählen im Jahr, zu dem sie gehören. | `false` (jede Zahlung zählt im Jahr der Zahlung) |
| `kategorien[].data` | `nichtAnsetzbar`, `hinweis` | Kosten, die nicht angesetzt werden (nur zur Information, ohne Vorsteuer), mit dem Grund. Nur für Ausgaben. | `false` |
| `kategorien[].data` | `nichtAnsetzbareKostenart` | Die allgemeine Kostenart aus dem Regelwerk, für die die Kategorie steht; ihr Hinweis gilt, wenn `hinweis` leer ist. Ohne sie braucht eine nicht ansetzbare Kategorie einen eigenen `hinweis`. | keine |
| `kategorien[].data` | `veranlagungZeile` | Die Zeile der Arbeitnehmerveranlagung, genau wie der Wert von `VeranlagungZeile` heißt (`"Fachliteratur"`, siehe `docs/VERANLAGUNG.md`). Nicht bei einer nicht ansetzbaren Kategorie. | keine (zählt in der Veranlagung nicht) |
| `kategorien[].data` | `ueblicherPrivatanteilProzent` | Der übliche Privatanteil einer Position in Prozent (0 bis 100, höchstens zwei Nachkommastellen), zum Beispiel `40` für Büromaterial, das auch privat genutzt wird. Nur für Ausgaben. Nur ein Vorschlag, den das Buchungsformular einträgt; er ändert keine Berechnung und keine Buchung. | keiner |
| `geschaeftspartner[]` | `key` | Schlüssel, über den eine Vorlage auf den Partner verweist. | keiner |
| `geschaeftspartner[].data` | `defaultSteuerschluessel` | Steuerschlüssel, der bei neuen Buchungen vorgeschlagen wird. | keiner |
| Mandant | `vorlagen` | Regelmäßig erwartete Buchungen; daraus entsteht die Liste „Fehlt noch“. | keine |
| Mandant | `gsvgAusnahmen` | Zeiträume der Ausnahme von der Pflichtversicherung nach § 4 Abs. 1 Z 7 GSVG: `[ { "von": "2026-09-01", "bis": null, "note": null } ]`; je `von` nur einmal. | keine (keine Ausnahme) |

### Schlüssel

Datensätze verweisen über frei gewählte Schlüssel aufeinander. Ein Schlüssel gilt nur innerhalb eines Mandanten dieser Datei und wird nicht gespeichert.

| Wo | Feld | Verweist auf |
|---|---|---|
| `verteilungen[].anteile[]` | `person` | `personen[].key` |
| `geschaeftspartner[]` | `defaultKategorie` (optional) | `kategorien[].key` |
| `anlagen[]` | `standort` | `standorte[].key` |
| `zaehlpunkte[]` | `standort`, `anlage` (optional) | `standorte[].key`, `anlagen[].key` |
| `vorlagen[]` | `geschaeftspartner`, `kategorie`, `anlage` (optional) | `geschaeftspartner[].key`, `kategorien[].key`, `anlagen[].key` |

### Mögliche Werte

| Feld | Werte |
|---|---|
| `type` | `Personengemeinschaft`, `Einzelunternehmen`, `Privatperson` |
| `gewinnermittlung` | `EinnahmenAusgabenRechnung`, `Basispauschalierung`, `Keine` |
| `umsatzsteuer` | `Regelbesteuerung`, `Kleinunternehmer`, `KeinUnternehmer` |
| `uvaZeitraum` | `Quartal`, `Monat`, `Keiner` |
| `versteuerungsart` | `Istbesteuerung`, `Sollbesteuerung` |
| `kind` einer Kategorie | `Einnahme`, `Ausgabe` |
| `zeile` einer Auswertungszeile | laut Regelwerk des Jahres, 2025 und 2026: `Erloese`, `Eigenverbrauch`, `UebrigeErtraege` (Einnahmen); `Material`, `Instandhaltung`, `ReiseUndFahrtspesen`, `VersicherungenGebuehrenZinsen`, `Abschreibung`, `UebrigeAufwendungen` (Ausgaben) |
| `nichtAnsetzbareKostenart` | `EigeneArbeitsleistung`, `Grundstueckskosten` |
| `defaultSteuerschluessel`, `steuerschluessel` | laut Regelwerk, etwa `USt20`, `USt10`, `RC` (Einnahmen), `VSt20`, `VSt10`, `VSt0` (Ausgaben); eine Vorlage braucht einen Schlüssel ihrer Art |
| `kind` einer Anlage | `Photovoltaik`, `Speicher`, `Sonstige` |
| `einspeisung` | `Volleinspeisung`, `Ueberschuss`, `Keine` |
| `direction` eines Zählpunkts | `Einspeisung`, `Bezug` |
| `art` einer Vorlage | `Einnahme`, `Ausgabe` |
| `rhythmus` | `Monatlich`, `Quartal`, `Jaehrlich` |
| `zahlungsweg` | `Bank`, `Bar`, `PrivatAusgelegt` |

Die aktuelle Liste der Zeilen, Schlüssel und Kostenarten je Jahr liefert `GET /api/regelwerke`. Datumsangaben stehen als `JJJJ-MM-TT`. Die Anteile eines Verteilungsschlüssels ergeben zusammen 100. Alle Felder der einzelnen Datensätze entsprechen den Formularen unter „Stammdaten“; es gelten dieselben Prüfungen (IBAN, UID-Nummer, Zählpunktnummer und so weiter).

## Die echte Datei

Die Datei mit den echten Stammdaten heißt `seed.privat.json` und liegt außerhalb des Repositorys. Dateien mit `privat` im Namen und Seed-Dateien außer `seed.demo.json` lehnt der PR-Build ab.

Echte Daten kommen erst ins System, wenn die Sicherung auf die NAS erprobt ist (Arbeitspaket S0-9).
