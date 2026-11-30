import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { belegeKeys } from './belege.ts'
import { buchungenKeys, type Ruecknahme } from './buchungen.ts'
import { api } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'
import { stammdatenKey } from './stammdaten.ts'
import { uvaKeys } from './uva.ts'

// The Fahrtenliste of a Mandant as the server sends it. Kilometres have at most one decimal,
// amounts two; the Kilometergeld of every trip and of the year is calculated by the server with
// the rule set of the year – never here.

/** The rates of the rule set: euro per km, surcharge per passenger and km, the yearly limit in km. */
export interface KilometergeldSaetze {
  ratePerKm: number
  mitfahrerSurchargePerKm: number
  maxKmPerJahr: number
}

export interface FahrtenSummen {
  anzahl: number
  kmGefahren: number
  /** Kilometres with Kilometergeld: below `kmGefahren` only beyond the yearly limit. */
  kmAngesetzt: number
  kmUeberGrenze: number
  betrag: number
  mitfahrerZuschlag: number
}

export interface FahrtView {
  id: string
  datum: string
  streckeId: string | null
  streckeName: string | null
  von: string | null
  nach: string | null
  kmEinfach: number
  hinUndZurueck: boolean
  kmGefahren: number
  kmAngesetzt: number
  zweck: string
  fahrerId: string
  fahrerName: string
  mitfahrer: number
  mitfahrerNamen: string | null
  note: string | null
  betrag: number
  mitfahrerZuschlag: number
  version: number
}

/** The year as taken over into the books. `zuruecknehmbar`: its Buchung can still be taken back. */
export interface FahrtenUebernahme {
  uebernommenAm: string
  uebernommenVon: string | null
  buchungId: string
  belegnummer: string
  buchungsdatum: string | null
  summen: FahrtenSummen
  saetze: KilometergeldSaetze
  zuruecknehmbar: boolean
  ruecknahme: Ruecknahme
}

export interface Reisekategorie {
  id: string
  name: string
}

export interface FahrtenJahr {
  jahr: number
  saetze: KilometergeldSaetze
  /** In the order driven. */
  fahrten: FahrtView[]
  summen: FahrtenSummen
  uebernahme: FahrtenUebernahme | null
  /** The Kategorien that feed „Reise- und Fahrtspesen“ in this year. */
  reisekategorien: Reisekategorie[]
  vorgeschlagenerPartnerId: string | null
}

/**
 * A trip as entered. With `streckeId` the server takes from and to from the route; the form always
 * sends kilometres and „hin und zurück“ as shown. `version` is required for a change.
 */
export interface FahrtEingabe {
  datum: string
  streckeId: string | null
  von: string | null
  nach: string | null
  kmEinfach: number | null
  hinUndZurueck: boolean
  zweck: string
  fahrerId: string
  mitfahrer: number
  mitfahrerNamen: string | null
  note: string | null
  version?: number
}

export interface UebernahmeEingabe {
  geschaeftspartnerId: string
  kategorieId: string | null
  datum: string
}

/** A saved route, master data of the Mandant. */
export interface StreckeData {
  name: string
  von: string | null
  nach: string | null
  kmEinfach: number | null
  hinUndZurueck: boolean
  note: string | null
}

export interface Strecke {
  id: string
  data: StreckeData
}

const base = (mandantId: string) => `/mandanten/${mandantId}/fahrten`
const streckenBase = (mandantId: string) => `/mandanten/${mandantId}/strecken`

export const fahrtenKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'fahrten'] as const,
  jahr: (mandantId: string, jahr: number) => [...fahrtenKeys.all(mandantId), 'jahr', jahr] as const,
  strecken: (mandantId: string) => stammdatenKey(mandantId, 'strecken'),
}

/** 422 for a year without a rule set: there are no rates for it yet. */
export const fahrtenJahrQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: fahrtenKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<FahrtenJahr>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

export const streckenQuery = (mandantId: string) =>
  queryOptions({
    queryKey: fahrtenKeys.strecken(mandantId),
    queryFn: ({ signal }) => api<Strecke[]>(streckenBase(mandantId), { signal }),
  })

export const createFahrt = (mandantId: string, eingabe: FahrtEingabe) => api<FahrtView>(base(mandantId), { body: eingabe })

export const updateFahrt = (mandantId: string, id: string, eingabe: FahrtEingabe) => api<FahrtView>(`${base(mandantId)}/${id}`, { method: 'PUT', body: eingabe })

export const deleteFahrt = (mandantId: string, id: string, version?: number) =>
  api<FahrtView>(`${base(mandantId)}/${id}${version === undefined ? '' : `?version=${version}`}`, { method: 'DELETE' })

/** The trip as it was entered, for entering it again (the undo of a delete). */
export function eingabeAus(fahrt: FahrtView): FahrtEingabe {
  return {
    datum: fahrt.datum,
    streckeId: fahrt.streckeId,
    von: fahrt.von,
    nach: fahrt.nach,
    kmEinfach: fahrt.kmEinfach,
    hinUndZurueck: fahrt.hinUndZurueck,
    zweck: fahrt.zweck,
    fahrerId: fahrt.fahrerId,
    mitfahrer: fahrt.mitfahrer,
    mitfahrerNamen: fahrt.mitfahrerNamen,
    note: fahrt.note,
  }
}

/** After any change of a trip the year reloads: the Kilometergeld of a trip can depend on the others (yearly limit). */
function useFahrtenMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>, alsoBuchungen = false) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: fahrtenKeys.all(mandantId) })
      if (alsoBuchungen) {
        // The transfer changes the books: Buchungen, Belege, the Einnahmen-Ausgaben-Rechnung and the UVA reload.
        await Promise.all(
          [buchungenKeys.all(mandantId), belegeKeys.all(mandantId), einnahmenAusgabenKeys.all(mandantId), uvaKeys.all(mandantId)].map((queryKey) =>
            queryClient.invalidateQueries({ queryKey }),
          ),
        )
      }
    },
  })
}

export function useCreateFahrt(mandantId: string) {
  return useFahrtenMutation(mandantId, (eingabe: FahrtEingabe) => createFahrt(mandantId, eingabe))
}

/** Refused (409) when someone changed the trip since `eingabe.version`, or its year is taken over. */
export function useUpdateFahrt(mandantId: string) {
  return useFahrtenMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: FahrtEingabe }) => updateFahrt(mandantId, id, eingabe))
}

export function useDeleteFahrt(mandantId: string) {
  return useFahrtenMutation(mandantId, ({ id, version }: { id: string; version?: number }) => deleteFahrt(mandantId, id, version))
}

/** Enters a deleted trip again, as it was: the undo of a delete. It gets a new ID; nothing refers to a trip. */
export function useRestoreFahrt(mandantId: string) {
  return useFahrtenMutation(mandantId, (fahrt: FahrtView) => createFahrt(mandantId, eingabeAus(fahrt)))
}

/** Creates the Buchung of the year, so the Buchungen reload too. */
export function useUebernehmen(mandantId: string) {
  return useFahrtenMutation(
    mandantId,
    ({ jahr, eingabe }: { jahr: number; eingabe: UebernahmeEingabe }) => api<FahrtenJahr>(`${base(mandantId)}/jahre/${jahr}/uebernahme`, { body: eingabe }),
    true,
  )
}

export function useUebernahmeZuruecknehmen(mandantId: string) {
  return useFahrtenMutation(mandantId, (jahr: number) => api<FahrtenJahr>(`${base(mandantId)}/jahre/${jahr}/uebernahme`, { method: 'DELETE' }), true)
}

/** Creates or changes a route; the trips reload with it, because they show its name. */
export function useSaveStrecke(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, data }: { id?: string; data: StreckeData }) =>
      id ? api<Strecke>(`${streckenBase(mandantId)}/${id}`, { method: 'PUT', body: data }) : api<Strecke>(streckenBase(mandantId), { body: data }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: fahrtenKeys.strecken(mandantId) })
      await queryClient.invalidateQueries({ queryKey: fahrtenKeys.all(mandantId) })
    },
  })
}

/** Refused (409) while trips refer to the route. */
export function useDeleteStrecke(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => api<Strecke>(`${streckenBase(mandantId)}/${id}`, { method: 'DELETE' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: fahrtenKeys.strecken(mandantId) }),
  })
}
