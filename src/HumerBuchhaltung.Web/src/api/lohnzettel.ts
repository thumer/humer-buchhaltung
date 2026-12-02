import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { belegeKeys } from './belege.ts'
import { api, ApiError } from './client.ts'

// The Lohnzettel (L 16) of a Mandant as the server sends them: the figures of each paying office,
// copied from the paper or PDF for the Arbeitnehmerveranlagung. The office transmits the Lohnzettel
// to the tax office itself; nothing here is reported. Amounts have two decimals; an optional amount
// left empty is 0 on the server.

/** Who paid the Bezüge. */
export type LohnzettelArt = 'Arbeitgeber' | 'Krankenkasse' | 'Arbeitsmarktservice' | 'Pension' | 'Sonstige'

export const lohnzettelArten: readonly LohnzettelArt[] = ['Arbeitgeber', 'Krankenkasse', 'Arbeitsmarktservice', 'Pension', 'Sonstige']

export interface LohnzettelView {
  id: string
  jahr: number
  bezugsauszahlendeStelle: string
  art: LohnzettelArt
  /** ISO day within `jahr`. */
  von: string
  bis: string
  /** Kennzahl 210. */
  bruttobezuege: number
  /** Kennzahl 215. */
  steuerfreieBezuege: number
  /** Kennzahl 220. */
  sonstigeBezuege: number
  /** Kennzahl 225. */
  svBeitraegeSonstigeBezuege: number
  /** Kennzahl 230. */
  svBeitraegeLaufendeBezuege: number
  /** Kennzahl 243. */
  uebrigeAbzuege: number
  /** Kennzahl 245. */
  steuerpflichtigeBezuege: number
  /** Kennzahl 260. */
  anrechenbareLohnsteuer: number
  pendlerpauschale: number
  pendlereuro: number
  /** Homeoffice days up to 2024, Telearbeitstage from 2025: one field for both. */
  homeofficeTage: number
  homeofficePauschaleArbeitgeber: number
  /** The Beleg that is the PDF of this Lohnzettel. */
  belegId?: string | null
  belegDateiname?: string | null
  notiz?: string | null
  version: number
}

/** The Lohnzettel of one year in the order of their periods; `jahre`: every year that has any, newest first. */
export interface LohnzettelJahr {
  jahr: number
  lohnzettel: LohnzettelView[]
  jahre: number[]
}

/**
 * A Lohnzettel as entered. An optional amount sent as null counts as 0 €. `belegId` must name a Beleg that waits in the
 * Belegprüfung, or the one the Lohnzettel has already; null takes it out again. `version` is required for a change.
 */
export interface LohnzettelEingabe {
  jahr: number
  bezugsauszahlendeStelle: string
  art: LohnzettelArt
  von: string
  bis: string
  bruttobezuege: number | null
  steuerfreieBezuege: number | null
  sonstigeBezuege: number | null
  svBeitraegeSonstigeBezuege: number | null
  svBeitraegeLaufendeBezuege: number | null
  uebrigeAbzuege: number | null
  steuerpflichtigeBezuege: number | null
  anrechenbareLohnsteuer: number | null
  pendlerpauschale: number | null
  pendlereuro: number | null
  homeofficeTage: number | null
  homeofficePauschaleArbeitgeber: number | null
  belegId: string | null
  notiz: string | null
  version?: number
}

const base = (mandantId: string) => `/mandanten/${mandantId}/lohnzettel`

export const lohnzettelKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'lohnzettel'] as const,
  jahr: (mandantId: string, jahr: number) => [...lohnzettelKeys.all(mandantId), 'jahr', jahr] as const,
}

export const lohnzettelJahrQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: lohnzettelKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<LohnzettelJahr>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

export const createLohnzettel = (mandantId: string, eingabe: LohnzettelEingabe) => api<LohnzettelView>(base(mandantId), { body: eingabe })

export const updateLohnzettel = (mandantId: string, id: string, eingabe: LohnzettelEingabe) =>
  api<LohnzettelView>(`${base(mandantId)}/${id}`, { method: 'PUT', body: eingabe })

/** Answers with the Lohnzettel as it was, so that „Rückgängig“ can enter it again. */
export const deleteLohnzettel = (mandantId: string, id: string, version: number) =>
  api<LohnzettelView>(`${base(mandantId)}/${id}?version=${version}`, { method: 'DELETE' })

/** The Lohnzettel as it was entered, for entering it again (the undo of a delete or a change). */
export function eingabeAus(lohnzettel: LohnzettelView): LohnzettelEingabe {
  return {
    jahr: lohnzettel.jahr,
    bezugsauszahlendeStelle: lohnzettel.bezugsauszahlendeStelle,
    art: lohnzettel.art,
    von: lohnzettel.von,
    bis: lohnzettel.bis,
    bruttobezuege: lohnzettel.bruttobezuege,
    steuerfreieBezuege: lohnzettel.steuerfreieBezuege,
    sonstigeBezuege: lohnzettel.sonstigeBezuege,
    svBeitraegeSonstigeBezuege: lohnzettel.svBeitraegeSonstigeBezuege,
    svBeitraegeLaufendeBezuege: lohnzettel.svBeitraegeLaufendeBezuege,
    uebrigeAbzuege: lohnzettel.uebrigeAbzuege,
    steuerpflichtigeBezuege: lohnzettel.steuerpflichtigeBezuege,
    anrechenbareLohnsteuer: lohnzettel.anrechenbareLohnsteuer,
    pendlerpauschale: lohnzettel.pendlerpauschale,
    pendlereuro: lohnzettel.pendlereuro,
    homeofficeTage: lohnzettel.homeofficeTage,
    homeofficePauschaleArbeitgeber: lohnzettel.homeofficePauschaleArbeitgeber,
    belegId: lohnzettel.belegId ?? null,
    notiz: lohnzettel.notiz ?? null,
  }
}

/**
 * After every change the Lohnzettel reload, and so do the Belege: a Beleg laid to a Lohnzettel or taken out of one
 * changes its state. A refusal because someone changed the Lohnzettel meanwhile (409) or deleted it (404) reloads the
 * list too, so that closing the dialog shows what is stored now.
 */
function useLohnzettelMutation<Variables>(mandantId: string, change: (variables: Variables) => Promise<LohnzettelView>) {
  const queryClient = useQueryClient()
  const reload = () =>
    Promise.all([queryClient.invalidateQueries({ queryKey: lohnzettelKeys.all(mandantId) }), queryClient.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })])
  return useMutation({
    mutationFn: change,
    onSuccess: reload,
    onError: (error) => {
      if (error instanceof ApiError && (error.status === 409 || error.status === 404)) void reload()
    },
  })
}

export function useCreateLohnzettel(mandantId: string) {
  return useLohnzettelMutation(mandantId, (eingabe: LohnzettelEingabe) => createLohnzettel(mandantId, eingabe))
}

/** Refused (409) when someone changed the Lohnzettel since `eingabe.version`. */
export function useUpdateLohnzettel(mandantId: string) {
  return useLohnzettelMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: LohnzettelEingabe }) => updateLohnzettel(mandantId, id, eingabe))
}

/** Its Beleg stays and waits in the Belegprüfung again. */
export function useDeleteLohnzettel(mandantId: string) {
  return useLohnzettelMutation(mandantId, ({ id, version }: { id: string; version: number }) => deleteLohnzettel(mandantId, id, version))
}

/** Enters a deleted Lohnzettel again, as it was, with its Beleg if that still waits: the undo of a delete. It gets a new ID. */
export function useRestoreLohnzettel(mandantId: string) {
  return useLohnzettelMutation(mandantId, (lohnzettel: LohnzettelView) => createLohnzettel(mandantId, eingabeAus(lohnzettel)))
}
