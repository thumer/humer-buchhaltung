import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'
import { stammdatenKey } from './stammdaten.ts'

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

/** The input of a Buchung as a Vorlage prepares it: one position, amounts split by the server. */
export interface VorbereiteteBuchung {
  art: 'Einnahme' | 'Ausgabe'
  geschaeftspartnerId: string
  /** Left empty: the person types it from the Beleg. */
  belegnummer: string | null
  belegdatum: string
  leistungsdatum: string | null
  zahlungsdatum: string | null
  zahlungsweg: 'Bank' | 'Bar' | 'PrivatAusgelegt'
  technischeAnlageId: string | null
  begruendung: string | null
  positionen: {
    bezeichnung: string | null
    kategorieId: string
    steuerschluessel: string
    /** Null when the year has no such Steuerschlüssel (`steuerschluesselBekannt` false). */
    netto: number | null
    umsatzsteuer: number | null
    brutto: number
    privatanteilProzent: number | null
  }[]
}

/** A Buchung prepared from a Vorlage, as the Buchung form starts with it. Nothing is stored. */
export interface BuchungAusVorlage {
  bezeichnung: string
  /** The year whose rule set split the gross amount. */
  jahr: number
  /** False when that year has no such Steuerschlüssel; then only the gross amount is filled in. */
  steuerschluesselBekannt: boolean
  /** Same shape as the input of a Buchung; `belegnummer` is left empty. */
  buchung: VorbereiteteBuchung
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

/**
 * The Buchung from a Vorlage as the form starts with it, dated today; for a missing period with its
 * last day as `leistungsdatum`. 404 for a Vorlage that is not (or no longer) in the Mandant. The
 * gross amount is the expected one: when the Beleg says otherwise, the person types it and the form
 * has the server split it again.
 */
export const buchungAusVorlageQuery = (mandantId: string, vorlageId: string, leistungsdatum?: string) =>
  queryOptions({
    queryKey: [...stammdatenKey(mandantId, 'vorlagen'), 'buchung', vorlageId, leistungsdatum ?? null] as const,
    queryFn: ({ signal }) => buchungAusVorlage(mandantId, vorlageId, { leistungsdatum }, signal),
  })
