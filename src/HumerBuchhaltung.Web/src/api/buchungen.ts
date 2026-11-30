import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { belegeKeys } from './belege.ts'
import { ApiError, api } from './client.ts'
import { stammdatenKey } from './stammdaten.ts'

// The Buchungen of a Mandant as the server sends them; the rule set the form picks from is in
// regelwerke.ts. Amounts are euros with two decimals (decimal(18,2)), dates ISO days ("2026-11-29").

export type BuchungArt = 'Einnahme' | 'Ausgabe'
export type BuchungStatus = 'Vorschlag' | 'Geprueft' | 'Gemeldet' | 'Festgeschrieben'
export type Zahlungsweg = 'Bank' | 'Bar' | 'PrivatAusgelegt' | 'Entnahme'

/** The yearly transfer a Buchung carries; such a Buchung is changed or taken back only there. */
export interface BuchungJahresuebernahme {
  art: 'Fahrtenliste' | 'Eigenverbrauch'
  jahr: number
}

/** Where a Buchung came from; Uebernahme: taken over from the records kept before (a Vorschlag until confirmed). */
export type Herkunft = 'Manuell' | 'Email' | 'Bank' | 'Upload' | 'Foto' | 'Uebernahme'

export interface BuchungPositionView {
  nr: number
  bezeichnung: string | null
  kategorieId: string
  kategorieName: string
  steuerschluessel: string
  netto: number
  umsatzsteuer: number
  brutto: number
  privatanteilProzent: number | null
}

/** Another Buchung named where it matters, with the day that decides its period. */
export interface BuchungVerweis {
  id: string
  belegnummer: string
  datum: string
}

/**
 * A Buchung as the server shows it. `stichtag` is the day that decides period and year by the rule
 * set; while unpaid (Istbesteuerung) it is the Belegdatum and `stichtagVorlaeufig` is true.
 * `gesperrt`: reported, or in a reported period – then it is only cancelled, never changed.
 */
export interface BuchungView {
  id: string
  art: BuchungArt
  status: BuchungStatus
  geschaeftspartnerId: string
  partnerName: string
  belegnummer: string
  belegdatum: string
  leistungsdatum: string | null
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg
  technischeAnlageId: string | null
  begruendung: string | null
  herkunft: Herkunft
  stichtag: string
  stichtagVorlaeufig: boolean
  gesperrt: boolean
  gemeldetIn: string | null
  belegIds: string[]
  stornoVonId: string | null
  original: BuchungVerweis | null
  storniertDurch: BuchungVerweis | null
  confirmedAt: string | null
  version: number
  positionen: BuchungPositionView[]
  jahresuebernahme: BuchungJahresuebernahme | null
}

export interface GemeldeterZeitraum {
  bezeichnung: string
  von: string
  bis: string
  gemeldetAm: string
}

export interface BuchungenJahr {
  jahr: number
  versteuerungsart: 'Istbesteuerung' | 'Sollbesteuerung'
  buchungen: BuchungView[]
  gemeldeteZeitraeume: GemeldeterZeitraum[]
}

export interface BuchungPositionEingabe {
  bezeichnung?: string
  kategorieId: string
  steuerschluessel: string
  netto: number
  umsatzsteuer: number
  brutto: number
  privatanteilProzent?: number
}

/** What create and change take. `version` is required for a change: the version that was read. */
export interface BuchungEingabe {
  art: BuchungArt
  geschaeftspartnerId: string
  belegnummer: string
  belegdatum: string
  leistungsdatum?: string
  zahlungsdatum?: string
  zahlungsweg: Zahlungsweg
  technischeAnlageId?: string
  begruendung?: string
  positionen: BuchungPositionEingabe[]
  herkunft?: Herkunft
  /** Saves although a Buchung with the same partner and Belegnummer exists. */
  trotzdemSpeichern?: boolean
  version?: number
  /**
   * Only when creating: stored Belege that wait for the Belegprüfung and become the Belege of the
   * new Buchung in the same step. Refused (400 at `belegIds`) when one is unknown in this Mandant,
   * discarded or proves another Buchung; then nothing is saved.
   */
  belegIds?: string[]
}

const base = (mandantId: string) => `/mandanten/${mandantId}/buchungen`

export const buchungenKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'buchungen'] as const,
  jahr: (mandantId: string, jahr: number) => [...buchungenKeys.all(mandantId), 'jahr', jahr] as const,
  buchung: (mandantId: string, id: string) => [...buchungenKeys.all(mandantId), 'buchung', id] as const,
}

/** The Buchungen whose Stichtag falls into the year, oldest first, and the reported periods of that year. */
export const buchungenJahrQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: buchungenKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<BuchungenJahr>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

export const buchungQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: buchungenKeys.buchung(mandantId, id),
    queryFn: ({ signal }) => api<BuchungView>(`${base(mandantId)}/${id}`, { signal }),
  })

export const createBuchung = (mandantId: string, eingabe: BuchungEingabe) => api<BuchungView>(base(mandantId), { body: eingabe })

export const updateBuchung = (mandantId: string, id: string, eingabe: BuchungEingabe) =>
  api<BuchungView>(`${base(mandantId)}/${id}`, { method: 'PUT', body: eingabe })

/** Without `datum` the server dates the Storno today. */
export const stornoBuchung = (mandantId: string, id: string, storno: { datum?: string; zahlungsdatum?: string; begruendung?: string }) =>
  api<BuchungView>(`${base(mandantId)}/${id}/storno`, { body: storno })

export const deleteBuchung = (mandantId: string, id: string, version?: number) =>
  api<BuchungView>(`${base(mandantId)}/${id}${version === undefined ? '' : `?version=${version}`}`, { method: 'DELETE' })

/**
 * The server refused because the same Beleg seems booked already (same partner and Belegnummer);
 * saving again with `trotzdemSpeichern` books it anyway.
 */
export function istDoppelterBeleg(error: unknown): error is ApiError {
  return error instanceof ApiError && error.status === 409 && 'trotzdemSpeichern' in error.fieldErrors
}

/**
 * After any change every list and Buchung of the Mandant reloads: a Storno changes the original too.
 * So do the Belege (a new Buchung takes some along) and the list „Fehlt noch“ of the Vorlagen,
 * which compares Vorlagen with the Buchungen.
 */
function useBuchungMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: belegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: [...stammdatenKey(mandantId, 'vorlagen'), 'fehlend'] }),
      ]),
  })
}

export function useCreateBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, (eingabe: BuchungEingabe) => createBuchung(mandantId, eingabe))
}

/** Refused (409) when someone changed the Buchung since `eingabe.version`, or when it is locked. */
export function useUpdateBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: BuchungEingabe }) => updateBuchung(mandantId, id, eingabe))
}

export function useStornoBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, ({ id, begruendung }: { id: string; begruendung?: string }) => stornoBuchung(mandantId, id, { begruendung }))
}

/** Takes back a fresh entry („Rückgängig“). */
export function useDeleteBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, ({ id, version }: { id: string; version?: number }) => deleteBuchung(mandantId, id, version))
}
