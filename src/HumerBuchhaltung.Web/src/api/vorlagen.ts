import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'
import { stammdatenKey, type StoredRecord } from './stammdaten.ts'

/** A period for which a Vorlage expects a Buchung that is not there. */
export interface FehlendeBuchung {
  vorlageId: string
  bezeichnung: string
  art: 'Einnahme' | 'Ausgabe'
  geschaeftspartnerId: string
  rhythmus: 'Monatlich' | 'Quartal' | 'Jaehrlich'
  /** "Oktober 2026", "3. Quartal 2026", "2026". */
  zeitraum: string
  von: string
  bis: string
  erwartetBrutto: number
  /** The Leistungsdatum to start the Buchung with: the last day of the period. */
  leistungsdatum: string
}

/** The missing Buchungen of a year, up to today after a grace period of 20 days. Changes with every Buchung and Vorlage. */
export const fehlendeBuchungenQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: [...stammdatenKey(mandantId, 'vorlagen'), 'fehlend', jahr] as const,
    queryFn: ({ signal }) => api<FehlendeBuchung[]>(`/mandanten/${mandantId}/vorlagen/fehlend/${jahr}`, { signal }),
  })

/** A Buchung prepared from a Vorlage, as the Buchung form starts with it. Nothing is stored. */
export interface BuchungAusVorlage {
  bezeichnung: string
  /** The year whose rule set split the gross amount. */
  jahr: number
  /** False when that year has no such Steuerschlüssel; then only the gross amount is filled in. */
  steuerschluesselBekannt: boolean
  /** Same shape as the input of a Buchung; `belegnummer` is left empty. */
  buchung: StoredRecord['data']
}

/**
 * The Buchung from a Vorlage, dated today. For a missing period pass its last day as `leistungsdatum`;
 * `brutto` replaces the expected gross amount.
 */
export const buchungAusVorlage = (mandantId: string, vorlageId: string, options: { leistungsdatum?: string; brutto?: number } = {}, signal?: AbortSignal) => {
  const query = new URLSearchParams()
  if (options.leistungsdatum) query.set('leistungsdatum', options.leistungsdatum)
  if (options.brutto !== undefined) query.set('brutto', options.brutto.toFixed(2))
  const suffix = query.size > 0 ? `?${query.toString()}` : ''
  return api<{ id: string; data: BuchungAusVorlage }>(`/mandanten/${mandantId}/vorlagen/${vorlageId}/buchung${suffix}`, { signal }).then((answer) => answer.data)
}
