import type { StoredRecord } from '../api/stammdaten.ts'
import type { UebernahmeDatei, UebernahmeProbeZeile, UebernahmeVorschlagStand, UebernahmeZeilenStatus } from '../api/uebernahme.ts'

// Words, file handling and small helpers of the Übernahme page. Nothing here calculates a figure.

/** Larger files are refused before sending; the request limit of the server is a little above. */
export const maxDateiBytes = 5 * 1024 * 1024

export const statusText: Record<UebernahmeZeilenStatus, { label: string; tone: 'accent' | 'neutral' | 'warning' }> = {
  Neu: { label: 'neu', tone: 'accent' },
  SchonUebernommen: { label: 'schon übernommen', tone: 'neutral' },
  Verschoben: { label: 'verschoben', tone: 'neutral' },
  Geaendert: { label: 'geändert', tone: 'warning' },
  NichtUebernommen: { label: 'nicht übernommen', tone: 'neutral' },
}

/** What became of a row taken over before, as a person says it. */
export const standText: Record<UebernahmeVorschlagStand, string> = {
  Vorschlag: 'im Eingang, noch nicht bestätigt',
  Bestaetigt: 'bestätigt',
  Gemeldet: 'gebucht und gemeldet',
  Entfernt: 'abgelehnt oder gelöscht',
}

/** Said before a changed row replaces its Vorschlag, so that nobody expects the Eingang's choices to go. */
export const ersetzenErklaerung = 'Partner, Kategorie, Anlage und Privatanteil bleiben wie im Eingang; übernommen werden Datum, Beträge und Text aus der Mappe.'

/** What a row says about itself beside its badge; null when the badge says it all. */
export function zeilenSatz(zeile: UebernahmeProbeZeile): string | null {
  switch (zeile.status) {
    case 'Neu':
      return null
    case 'NichtUebernommen':
      return zeile.abschnitt === 'Eigenleistung' ? 'nicht übernommen – eigene Arbeitszeit ist keine Ausgabe' : null
    case 'Verschoben':
      return zeile.vorherQuelle ? `verschoben von ${zeile.vorherQuelle} – nichts zu tun` : 'verschoben – nichts zu tun'
    case 'SchonUebernommen':
      // The usual case says nothing beyond its badge; only a removed row needs a word.
      return zeile.stand === 'Entfernt' ? 'schon übernommen, dann abgelehnt oder gelöscht – zählt nicht' : null
    case 'Geaendert':
      if (zeile.ersetzbar) return 'geändert seit der Übernahme – der Vorschlag ist noch im Eingang'
      switch (zeile.stand) {
        case 'Bestaetigt':
          return 'geändert seit der Übernahme – die Buchung ist schon bestätigt; bitte unter Buchungen korrigieren'
        case 'Gemeldet':
          return 'geändert seit der Übernahme – die Buchung ist schon gemeldet; bitte unter Buchungen ändern, solange ihr Jahr nicht abgeschlossen ist'
        case 'Entfernt':
          return 'geändert seit der Übernahme – der Vorschlag wurde abgelehnt oder gelöscht'
        default:
          return 'geändert seit der Übernahme'
      }
  }
}

/** Counts of a quarter's rows by state, for the line above its table. */
export function zaehlen(zeilen: readonly UebernahmeProbeZeile[]): Record<UebernahmeZeilenStatus, number> {
  const anzahl: Record<UebernahmeZeilenStatus, number> = { Neu: 0, SchonUebernommen: 0, Verschoben: 0, Geaendert: 0, NichtUebernommen: 0 }
  for (const zeile of zeilen) anzahl[zeile.status]++
  return anzahl
}

export type Gelesen = { datei: UebernahmeDatei; name: string } | { fehler: string }

/**
 * Reads a chosen file as the server would get it. Refuses what is too large or no JSON with a
 * sentence that says what to do; everything else about the content is checked by the server.
 */
export async function dateiLesen(file: File): Promise<Gelesen> {
  if (file.size > maxDateiBytes) {
    return { fehler: 'Die Datei ist größer als 5 MB. Bitte in Teilen übernehmen: hb-uebernahme je Quartal mit einem eigenen Ordner laufen lassen und die Dateien nacheinander wählen.' }
  }

  let text: string
  try {
    text = await file.text()
  } catch {
    return { fehler: 'Die Datei ließ sich nicht lesen. Bitte noch einmal wählen.' }
  }
  return textLesen(text, file.name)
}

/** The content of a transfer file as text: the chosen file, or the example of the demo. */
export function textLesen(text: string, name: string): Gelesen {
  let inhalt: unknown
  try {
    inhalt = JSON.parse(text)
  } catch {
    return { fehler: 'Das ist keine JSON-Datei. Bitte die Datei wählen, die hb-uebernahme geschrieben hat (Endung .json), nicht die Excel-Mappe selbst.' }
  }

  if (typeof inhalt !== 'object' || inhalt === null || (inhalt as { format?: unknown }).format !== 'humer-buchhaltung/uebernahme') {
    return { fehler: 'Diese JSON-Datei kommt nicht von hb-uebernahme. Bitte die Datei wählen, die das Werkzeug aus der Mappe geschrieben hat.' }
  }
  return { datei: inhalt as UebernahmeDatei, name }
}

/** Offers a text as a file to save, from the page's own address so that the security headers allow it. */
export function alsDateiSpeichern(text: string, name: string) {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }))
  const link = document.createElement('a')
  link.href = url
  link.download = name
  link.rel = 'noopener'
  document.body.append(link)
  link.click()
  link.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000)
}

export interface Auswahl {
  id: string
  name: string
}

function text(record: StoredRecord, field: string): string {
  const value = record.data[field]
  return typeof value === 'string' ? value : ''
}

/** Records by name, for a select. */
export function nachName(records: readonly StoredRecord[] | undefined): Auswahl[] {
  return (records ?? []).map((record) => ({ id: record.id, name: text(record, 'name') })).sort((a, b) => a.name.localeCompare(b.name, 'de-AT'))
}

/**
 * The Kategorien of one kind that are in use, in their order; one chosen already (the suggestion of
 * the server) stays in the list even when it is no longer in use.
 */
export function kategorienDerArt(records: readonly StoredRecord[] | undefined, art: 'Einnahme' | 'Ausgabe', behalten: string | null): Auswahl[] {
  const reihenfolge = (record: StoredRecord) => (typeof record.data['sortOrder'] === 'number' ? record.data['sortOrder'] : 0)
  return (records ?? [])
    .filter((record) => record.data['kind'] === art && (record.data['isActive'] !== false || record.id === behalten))
    .sort((a, b) => reihenfolge(a) - reihenfolge(b) || text(a, 'name').localeCompare(text(b, 'name'), 'de-AT'))
    .map((record) => ({ id: record.id, name: text(record, 'name') }))
}
