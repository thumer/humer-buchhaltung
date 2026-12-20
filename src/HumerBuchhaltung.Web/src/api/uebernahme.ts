import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { buchungenKeys } from './buchungen.ts'
import { api } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'
import { stammdatenKey } from './stammdaten.ts'
import { uvaKeys } from './uva.ts'
import { vorschlaegeKeys } from './vorschlaege.ts'

// The Übernahme of the bisherige Excel-Mappen: the local tool `hb-uebernahme` reads a workbook and
// writes a transfer file (JSON); the page sends it unchanged. A trial run stores nothing; the
// Übernahme itself only creates Vorschläge for the Eingang, never Buchungen. The comparison per
// quarter sets the sums of the Mappe beside the confirmed Buchungen and the UVA. Every figure comes
// from the server.

// --- The transfer file, as the tool writes it ---------------------------------------------------

export interface UebernahmeQuelle {
  blatt: string
  zeile: number
}

export interface UebernahmeDateiHinweis {
  code: string
  stufe: string
  text: string
  bezug?: string[]
}

export interface UebernahmeDateiBuchung {
  key: string
  quelle: UebernahmeQuelle
  abschnitt: UebernahmeAbschnitt
  anlage?: string
  art: 'Einnahme' | 'Ausgabe'
  partner?: { name: string; normalisiert: string }
  belegnummer?: string | null
  belegnummerVorschlag: string
  belegdatum: string
  leistungsdatum?: string
  zahlungsdatum: string
  notiz?: string
  positionen: Array<{ bezeichnung?: string; steuerschluessel: string; netto: number; umsatzsteuer: number; brutto: number }>
  storno?: { stornoVon?: string; storniertDurch?: string; ersetzt?: string; ersetztDurch?: string }
  hinweise: Array<UebernahmeDateiHinweis & { stufe: 'Info' | 'Pruefen' }>
}

export interface UebernahmeDateiQuartal {
  quartal: number
  quelle?: { datei?: string; sha256?: string }
  buchungen: UebernahmeDateiBuchung[]
  kontrollsummen: Array<{
    quelle: UebernahmeQuelle
    zelle: string
    bezeichnung?: string
    formel?: string
    bedeutung: string
    art: 'Quartalssumme' | 'Zwischensumme'
    wert: number
  }>
  berechnet: { einnahmenNetto: number; ausgabenNetto: number; vorsteuer: number }
  nichtZugeordnet: Array<{ quelle: UebernahmeQuelle; grund: string; text: string; zellen: Record<string, string> }>
  hinweise: UebernahmeDateiHinweis[]
}

/** The file the tool writes. Only these fields matter here; the whole object goes to the server as read. */
export interface UebernahmeDatei {
  format: 'humer-buchhaltung/uebernahme'
  formatVersion: 1
  jahr: number
  werkzeug?: string
  datumsrolle?: string
  quartale: UebernahmeDateiQuartal[]
}

// --- Trial run ----------------------------------------------------------------------------------

export type UebernahmeAbschnitt = 'Einnahmen' | 'Ausgaben' | 'Eigenleistung'
/**
 * `Verschoben`: the same row with the same content, now in another row of the workbook (a row above
 * was deleted or inserted); nothing to do.
 */
export type UebernahmeZeilenStatus = 'Neu' | 'SchonUebernommen' | 'Verschoben' | 'Geaendert' | 'NichtUebernommen'
/**
 * `Gemeldet`: confirmed and its period reported (or a year it counts in closed) – information; while its year is open it is
 * still changed or deleted in the Buchungen. `Entfernt`: rejected in the Eingang or deleted from the Buchungen.
 */
export type UebernahmeVorschlagStand = 'Vorschlag' | 'Bestaetigt' | 'Gemeldet' | 'Entfernt'

/** One row of the workbook as the trial run sees it against what was taken over before. */
export interface UebernahmeProbeZeile {
  key: string
  /** Sheet and row: „Tabelle1!7“. */
  quelle: string
  abschnitt: UebernahmeAbschnitt
  art: 'Einnahme' | 'Ausgabe' | null
  partner: string | null
  bezeichnung: string | null
  zahlungsdatum: string | null
  netto: number
  umsatzsteuer: number
  status: UebernahmeZeilenStatus
  /** What became of the Vorschlag of an earlier Übernahme; null for a new row. */
  stand: UebernahmeVorschlagStand | null
  /** A changed row whose Vorschlag is still open: it can be replaced by the new one. */
  ersetzbar: boolean
  /** A row whose Vorschlag or Buchung was removed: handed in again only when the person ticks it. */
  erneut: boolean
  /** For a moved row: the row of the workbook it stood in before. */
  vorherQuelle: string | null
  hinweise: string[]
}

/** A row taken over before that the file no longer has; nothing happens to it by itself. */
export interface UebernahmeFehlendeZeile {
  key: string
  quartal: number
  quelle: string
  belegnummer: string | null
  netto: number
  umsatzsteuer: number
  stand: UebernahmeVorschlagStand
  /** What a person does if the row is not to count, as a German sentence. */
  weg: string
}

/** A row of the workbook the tool could not place; listed for information only. */
export interface UebernahmeNichtZugeordnet {
  quelle: string
  grund: string
  /** „B14=Text“. */
  zellen: string[]
}

export interface UebernahmeMappenSummen {
  einnahmenNetto: number | null
  ausgabenNetto: number | null
  vorsteuer: number | null
}

export interface UebernahmeProbeQuartal {
  quartal: number
  bezeichnung: string
  datei: string | null
  zeilen: UebernahmeProbeZeile[]
  nichtZugeordnet: UebernahmeNichtZugeordnet[]
  nichtMehrInDerMappe: UebernahmeFehlendeZeile[]
  hinweise: string[]
  mappe: UebernahmeMappenSummen
}

/**
 * A partner name of the workbook and what the server suggests for it: the partner of the same name
 * (`geschaeftspartnerId`), else partners with a similar name to choose from (`aehnliche`).
 */
export interface UebernahmePartnerVorschlag {
  name: string
  normalisiert: string
  einnahmen: number
  ausgaben: number
  geschaeftspartnerId: string | null
  kategorieEinnahmeId: string | null
  kategorieAusgabeId: string | null
  aehnliche: { id: string; name: string }[]
}

/** A heading of the workbook that names a technical Anlage. */
export interface UebernahmeAnlageVorschlag {
  anlage: string
  zeilen: number
  technischeAnlageId: string | null
}

export interface UebernahmeProbe {
  jahr: number
  dateiPruefsumme: string
  quartale: UebernahmeProbeQuartal[]
  partner: UebernahmePartnerVorschlag[]
  anlagen: UebernahmeAnlageVorschlag[]
  neu: number
  schonUebernommen: number
  verschoben: number
  geaendert: number
  nichtUebernommen: number
  nichtMehrInDerMappe: number
  /**
   * Whether handing in would store anything: new or moved rows, or a file that differs from the last
   * one taken over (its totals then count in the comparison).
   */
  speichert: boolean
}

// --- Übernahme ----------------------------------------------------------------------------------

export interface UebernahmePartnerZuordnung {
  normalisiert: string
  geschaeftspartnerId: string | null
  neuAnlegen: boolean
  kategorieEinnahmeId: string | null
  kategorieAusgabeId: string | null
}

export interface UebernahmeAnlageZuordnung {
  anlage: string
  technischeAnlageId: string | null
}

export interface UebernahmeAuftrag {
  datei: UebernahmeDatei
  partner: UebernahmePartnerZuordnung[]
  anlagen: UebernahmeAnlageZuordnung[]
  /** Keys of changed rows whose open Vorschlag is replaced. */
  ersetzen: string[]
  /** Keys of removed rows (`erneut`) the person ticked to hand in again. */
  erneut: string[]
}

export interface UebernahmeErgebnis {
  uebernahmeId: string
  jahr: number
  eingereicht: number
  ersetzt: number
  erneut: number
  verschoben: number
  schonUebernommen: number
  geaendert: number
  nichtUebernommen: number
  nichtMehrInDerMappe: number
  /** Names of the Geschäftspartner created with it. */
  neuePartner: string[]
}

// --- Comparison per quarter ---------------------------------------------------------------------

export type UebernahmeBedeutung = 'EinnahmenNetto' | 'AusgabenNetto' | 'Vorsteuer'
export type UvaZeitraumStatus = 'Offen' | 'Gemeldet' | 'Berichtigt'

export interface UebernahmeVergleichsZeile {
  bedeutung: UebernahmeBedeutung
  bezeichnung: string
  /** The sum the workbook states; null when it states none. */
  mappe: number | null
  /** The cell it stands in: „Tabelle1!F42“. */
  mappeQuelle: string | null
  /** The sum of the confirmed Buchungen. */
  buchungen: number
  kennzahl: string | null
  uva: number | null
  stimmt: boolean
  differenz: number | null
}

/** A row of the workbook that explains a difference, for example a correction booked elsewhere. */
export interface UebernahmeErklaerung {
  quelle: string
  text: string
  netto: number
  umsatzsteuer: number
}

export interface UebernahmeVergleichQuartal {
  quartal: number
  /** The UVA period: „2026-Q1“. */
  kennung: string
  bezeichnung: string
  uvaStatus: UvaZeitraumStatus | null
  zeilen: number
  /** Rows whose Vorschlag is still in the Eingang: confirm them before the quarter is reported. */
  offen: number
  /** Of those, Einnahmen whose period is reported already: only a Nachtrag with a Berichtigung is possible. */
  offenImGemeldeten: number
  bestaetigt: number
  /** Rows whose Vorschlag was rejected or whose Buchung was deleted. */
  entfernt: number
  werte: UebernahmeVergleichsZeile[]
  erklaerungen: UebernahmeErklaerung[]
  stimmt: boolean
}

export interface UebernahmeEintrag {
  id: string
  eingereichtAm: string
  eingereichtVon: string
  eingereicht: number
  ersetzt: number
}

export interface UebernahmeVergleich {
  jahr: number
  uebernahmen: UebernahmeEintrag[]
  quartale: UebernahmeVergleichQuartal[]
}

// --- Requests -----------------------------------------------------------------------------------

const base = (mandantId: string) => `/mandanten/${mandantId}/uebernahme`

export const uebernahmeKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'uebernahme'] as const,
  vergleich: (mandantId: string, jahr: number) => [...uebernahmeKeys.all(mandantId), 'vergleich', jahr] as const,
}

/** Fetched anew each time: Vorschläge are confirmed and periods reported elsewhere. */
export const uebernahmeVergleichQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: uebernahmeKeys.vergleich(mandantId, jahr),
    staleTime: 0,
    queryFn: ({ signal }) => api<UebernahmeVergleich>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

/** The trial run: what the Übernahme would do. Stores nothing, so nothing reloads afterwards. */
export function usePruefen(mandantId: string) {
  return useMutation({
    mutationFn: (datei: UebernahmeDatei) => api<UebernahmeProbe>(`${base(mandantId)}/pruefen`, { body: { datei } }),
  })
}

/**
 * The Übernahme: Vorschläge for the Eingang and, where asked, new Geschäftspartner. Afterwards the
 * Eingang, the partners, the Buchungen (a replaced Vorschlag disappears), the UVA (open Vorschläge),
 * the Einnahmen-Ausgaben-Rechnung and the comparison reload.
 */
export function useUebernehmen(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (auftrag: UebernahmeAuftrag) => api<UebernahmeErgebnis>(base(mandantId), { body: auftrag }),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: uebernahmeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: vorschlaegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: stammdatenKey(mandantId, 'geschaeftspartner') }),
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: uvaKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: einnahmenAusgabenKeys.all(mandantId) }),
      ]),
  })
}

/** Field errors of a refusal by their prefix: `partner:<normalisiert>` → { <normalisiert>: sentences }. */
export function fehlerMitPrefix(fieldErrors: Readonly<Record<string, readonly string[]>>, prefix: string): Record<string, readonly string[]> {
  return Object.fromEntries(
    Object.entries(fieldErrors)
      .filter(([key]) => key.startsWith(prefix))
      .map(([key, saetze]) => [key.slice(prefix.length), saetze]),
  )
}
