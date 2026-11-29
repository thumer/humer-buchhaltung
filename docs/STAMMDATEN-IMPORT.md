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
        { "validFrom": "2012-04-01", "gewinnermittlung": "EinnahmenAusgabenRechnung", "umsatzsteuer": "Regelbesteuerung", "verzichtAufKleinunternehmerbefreiung": true, "uvaZeitraum": "Quartal" }
      ],
      "bankkonten": [ { "label": "Firmenkonto", "iban": "AT61 1904 3002 3457 3201", "isActive": true } ],
      "kategorien": [
        { "key": "einspeisung", "data": { "name": "Einspeisung", "kind": "Einnahme", "isActive": true, "sortOrder": 10 } }
      ],
      "geschaeftspartner": [
        { "defaultKategorie": "einspeisung", "data": { "name": "Stromabnehmer Muster AG", "isCustomer": true } }
      ],
      "standorte": [ { "key": "wiese", "data": { "name": "Musterwiese" } } ],
      "anlagen": [
        { "key": "tracker", "standort": "wiese", "data": { "name": "PV Tracker", "kind": "Photovoltaik", "powerKwp": 19.89, "einspeisung": "Volleinspeisung" } }
      ],
      "zaehlpunkte": [
        { "standort": "wiese", "anlage": "tracker", "data": { "label": "Einspeisung Wiese", "direction": "Einspeisung" } }
      ]
    }
  ]
}
```

### Schlüssel

Datensätze verweisen über frei gewählte Schlüssel aufeinander. Ein Schlüssel gilt nur innerhalb eines Mandanten dieser Datei und wird nicht gespeichert.

| Wo | Feld | Verweist auf |
|---|---|---|
| `verteilungen[].anteile[]` | `person` | `personen[].key` |
| `geschaeftspartner[]` | `defaultKategorie` (optional) | `kategorien[].key` |
| `anlagen[]` | `standort` | `standorte[].key` |
| `zaehlpunkte[]` | `standort`, `anlage` (optional) | `standorte[].key`, `anlagen[].key` |

### Mögliche Werte

| Feld | Werte |
|---|---|
| `type` | `Personengemeinschaft`, `Einzelunternehmen`, `Privatperson` |
| `gewinnermittlung` | `EinnahmenAusgabenRechnung`, `Basispauschalierung`, `Keine` |
| `umsatzsteuer` | `Regelbesteuerung`, `Kleinunternehmer`, `KeinUnternehmer` |
| `uvaZeitraum` | `Quartal`, `Monat`, `Keiner` |
| `kind` einer Kategorie | `Einnahme`, `Ausgabe` |
| `kind` einer Anlage | `Photovoltaik`, `Speicher`, `Sonstige` |
| `einspeisung` | `Volleinspeisung`, `Ueberschuss`, `Keine` |
| `direction` eines Zählpunkts | `Einspeisung`, `Bezug` |

Datumsangaben stehen als `JJJJ-MM-TT`. Die Anteile eines Verteilungsschlüssels ergeben zusammen 100. Alle Felder der einzelnen Datensätze entsprechen den Formularen unter „Stammdaten“; es gelten dieselben Prüfungen (IBAN, UID-Nummer, Zählpunktnummer und so weiter).

## Die echte Datei

Die Datei mit den echten Stammdaten heißt `seed.privat.json` und liegt außerhalb des Repositorys. Dateien mit `privat` im Namen und Seed-Dateien außer `seed.demo.json` lehnt der PR-Build ab.

Echte Daten kommen erst ins System, wenn die Sicherung auf die NAS erprobt ist (Arbeitspaket S0-9).
