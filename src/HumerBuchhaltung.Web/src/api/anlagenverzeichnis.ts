import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from './client.ts'
import type { VeranlagungZeile } from './veranlagung.ts'

// The asset register of a Mandant (/api/mandanten/<id>/wirtschaftsgueter). Every amount comes from
// the server, where the domain calculates it with the rules of the year; nothing here computes money.

/** Where a Wirtschaftsgut stands in a year of the register. */
export type AnlageVerlauf = 'NochNichtInBetrieb' | 'Laufend' | 'EndetImJahr' | 'Abgeschrieben' | 'ScheidetAus' | 'Ausgeschieden'

export type AbgangArt = 'Verkauf' | 'Ausscheiden' | 'Entnahme'

/** One line of the register as on the printed sheet: Buchwert 1.1. + Zugang − Abschreibung − Abgang = Buchwert 31.12. */
export interface AnlagenverzeichnisZeile {
  jahr: number
  verlauf: AnlageVerlauf
  anschaffungskosten: number
  buchwertBeginn: number
  zugang: number
  abschreibung: number
  abgang: number
  buchwertEnde: number
  /** A year up to the cut-off of a takeover: calculated for display, not from these books. */
  rekonstruiert: boolean
}

export interface AnlagenverzeichnisEintrag {
  id: string
  bezeichnung: string
  lieferant: string | null
  inbetriebnahme: string
  nutzungsdauerJahre: number
  zeile: AnlagenverzeichnisZeile
  /** The last year of the plan: fully depreciated with its end, or the year it leaves. */
  letztesJahr: number
  endetDurchAbgang: boolean
  abgangDatum: string | null
  /** The book value it was taken over with differs from the calculated one. */
  abweichung: boolean
  /** How the Arbeitnehmerveranlagung treats it. Missing from an older server. */
  veranlagungBehandlung?: VeranlagungBehandlung | null
}

export interface AnlagenverzeichnisSummen {
  jahr: number
  anzahl: number
  anschaffungskosten: number
  buchwertBeginn: number
  zugang: number
  abschreibung: number
  abgang: number
  buchwertEnde: number
}

export interface EndetBaldEintrag {
  id: string
  bezeichnung: string
  letztesJahr: number
}

export interface Anlagenverzeichnis {
  jahr: number
  /** The declaration of the year is filed: nothing that changes its lines can be saved. */
  abgeschlossen: boolean
  zeilen: AnlagenverzeichnisEintrag[]
  summen: AnlagenverzeichnisSummen
  endetBald: EndetBaldEintrag[]
}

export interface UebernahmeInput {
  /** Always a 31.12.; for these books the 31.12.2025. */
  stichtag: string | null
  buchwert: number | null
}

/** What is entered for a Wirtschaftsgut; with `uebernahme` it is taken over from earlier books. */
export interface WirtschaftsgutInput {
  bezeichnung: string | null
  technischeAnlageId: string | null
  lieferantId: string | null
  anschaffungsdatum: string | null
  inbetriebnahme: string | null
  anschaffungskosten: number | null
  nutzungsdauerJahre: number | null
  buchungId: string | null
  uebernahme: UebernahmeInput | null
  note: string | null
  /** Work equipment of an Arbeitnehmerveranlagung: the share of private use, which is not deducted. Only with `veranlagungZeile`. */
  privatanteilProzent?: number | null
  /** The line of the Arbeitnehmerveranlagung it counts for; without one it does not count there. The books of a business ignore it. */
  veranlagungZeile?: VeranlagungZeile | null
}

export interface AbgangInput {
  datum: string | null
  art: AbgangArt | null
  /** Sale price, or the value on withdrawal; empty when there is none. */
  erloes: number | null
  buchungId: string | null
}

/** A Wirtschaftsgut as stored after a change: enough to undo the change. */
export interface WirtschaftsgutStand {
  id: string
  version: number
  data: WirtschaftsgutInput
  abgang: AbgangInput | null
}

export interface AbschreibungsJahr {
  jahr: number
  buchwertBeginn: number
  zugang: number
  abschreibung: number
  abgang: number
  buchwertEnde: number
  /** Depreciation up to the end of this year. */
  kumuliert: number
  rekonstruiert: boolean
}

/** A takeover whose book value differs from what the plan calculates for the cut-off. */
export interface Buchwertabweichung {
  jahr: number
  berechnet: number
  uebernommen: number
  /** Taken over minus calculated: positive when more is left to depreciate. */
  differenz: number
}

export interface AbgangErgebnis {
  datum: string
  abschreibungImJahr: number
  restbuchwert: number
}

export interface WirtschaftsgutPlan {
  /** The year whose rules the plan was calculated with, and whose line `zeile` is. */
  jahr: number
  jahresbetrag: number
  halbeAbschreibungImErstenJahr: boolean
  erstesJahr: number
  letztesJahr: number
  endetDurchAbgang: boolean
  jahre: AbschreibungsJahr[]
  summeAbschreibung: number
  abweichung: Buchwertabweichung | null
  abgang: AbgangErgebnis | null
  zeile: AnlagenverzeichnisZeile
  /** How the Arbeitnehmerveranlagung treats it; the plan stays the plan of the Anlagen. Missing from an older server. */
  veranlagungBehandlung?: VeranlagungBehandlung | null
}

export interface Verweis {
  id: string
  bezeichnung: string
}

export interface BuchungVerweis {
  id: string
  belegnummer: string
  belegdatum: string
}

export interface WirtschaftsgutDetail {
  stand: WirtschaftsgutStand
  technischeAnlage: Verweis | null
  lieferant: Verweis | null
  buchung: BuchungVerweis | null
  abgangBuchung: BuchungVerweis | null
  plan: WirtschaftsgutPlan
}

/**
 * How the Arbeitnehmerveranlagung treats a Wirtschaftsgut with a line there: by the plan, in full in
 * the year of the Inbetriebnahme (geringwertig or one year of use), or as furniture up to a maximum.
 * Null without a line or without a rule set for that year.
 */
export type VeranlagungBehandlung = 'Abschreibung' | 'Sofortabzug' | 'Mobiliar'

const base = (mandantId: string) => `/mandanten/${mandantId}/wirtschaftsgueter`

export const anlagenKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'wirtschaftsgueter'] as const,
  verzeichnis: (mandantId: string, jahr: number) => [...anlagenKeys.all(mandantId), 'verzeichnis', jahr] as const,
  wirtschaftsgut: (mandantId: string, id: string, jahr: number) => [...anlagenKeys.all(mandantId), 'detail', id, jahr] as const,
}

/** The register of a year. A year without a rule set answers 422 with a sentence that says so. */
export const anlagenverzeichnisQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: anlagenKeys.verzeichnis(mandantId, jahr),
    queryFn: ({ signal }) => api<Anlagenverzeichnis>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

/** One Wirtschaftsgut with its plan over all years, calculated with the rules of `jahr`. */
export const wirtschaftsgutQuery = (mandantId: string, id: string, jahr: number) =>
  queryOptions({
    queryKey: anlagenKeys.wirtschaftsgut(mandantId, id, jahr),
    queryFn: ({ signal }) => api<WirtschaftsgutDetail>(`${base(mandantId)}/${id}?jahr=${jahr}`, { signal }),
  })

export const createWirtschaftsgut = (mandantId: string, data: WirtschaftsgutInput) => api<WirtschaftsgutStand>(base(mandantId), { body: data })

export const updateWirtschaftsgut = (mandantId: string, id: string, version: number, data: WirtschaftsgutInput) =>
  api<WirtschaftsgutStand>(`${base(mandantId)}/${id}`, { method: 'PUT', body: { version, data } })

export const deleteWirtschaftsgut = (mandantId: string, id: string, version: number) =>
  api<WirtschaftsgutStand>(`${base(mandantId)}/${id}?version=${version}`, { method: 'DELETE' })

export const recordAbgang = (mandantId: string, id: string, version: number, data: AbgangInput) =>
  api<WirtschaftsgutStand>(`${base(mandantId)}/${id}/abgang`, { body: { version, data } })

export const revokeAbgang = (mandantId: string, id: string, version: number) =>
  api<WirtschaftsgutStand>(`${base(mandantId)}/${id}/abgang?version=${version}`, { method: 'DELETE' })

/** After any change every register and plan of the Mandant may differ: all of them reload. */
function useInvalidate(mandantId: string) {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: anlagenKeys.all(mandantId) })
}

export function useCreateWirtschaftsgut(mandantId: string) {
  const invalidate = useInvalidate(mandantId)
  return useMutation({ mutationFn: (data: WirtschaftsgutInput) => createWirtschaftsgut(mandantId, data), onSuccess: invalidate })
}

export function useUpdateWirtschaftsgut(mandantId: string) {
  const invalidate = useInvalidate(mandantId)
  return useMutation({
    mutationFn: ({ id, version, data }: { id: string; version: number; data: WirtschaftsgutInput }) => updateWirtschaftsgut(mandantId, id, version, data),
    onSuccess: invalidate,
  })
}

export function useDeleteWirtschaftsgut(mandantId: string) {
  const invalidate = useInvalidate(mandantId)
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version: number }) => deleteWirtschaftsgut(mandantId, id, version),
    onSuccess: invalidate,
  })
}

export function useRecordAbgang(mandantId: string) {
  const invalidate = useInvalidate(mandantId)
  return useMutation({
    mutationFn: ({ id, version, data }: { id: string; version: number; data: AbgangInput }) => recordAbgang(mandantId, id, version, data),
    onSuccess: invalidate,
  })
}

export function useRevokeAbgang(mandantId: string) {
  const invalidate = useInvalidate(mandantId)
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version: number }) => revokeAbgang(mandantId, id, version),
    onSuccess: invalidate,
  })
}

/**
 * Enters a deleted Wirtschaftsgut again, with its Abgang if it had one: the undo of a delete.
 * It gets a new ID; nothing refers to a Wirtschaftsgut, so nothing is lost.
 */
export function useRestoreWirtschaftsgut(mandantId: string) {
  const invalidate = useInvalidate(mandantId)
  return useMutation({
    mutationFn: async (stand: WirtschaftsgutStand) => {
      const created = await createWirtschaftsgut(mandantId, stand.data)
      return stand.abgang ? recordAbgang(mandantId, created.id, created.version, stand.abgang) : created
    },
    onSuccess: invalidate,
  })
}
