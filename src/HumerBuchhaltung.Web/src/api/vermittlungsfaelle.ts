import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'

// The Vermittlungsfälle of a Mandant as the server sends them: an advised end customer up to the
// order at the installer, and how it is settled. The commission is calculated by the server
// (order sum × rate, or an amount set by hand) – never here. End customers are third persons:
// they never go into an address, and lists show project and order number.

export type VermittlungsfallStand = 'Beraten' | 'AuftragErteilt'

/** Beraten and AuftragErteilt are set by a person; Abgerechnet and Bezahlt follow the invoice or the credit note. */
export type VermittlungsfallStatus = 'Beraten' | 'AuftragErteilt' | 'Abgerechnet' | 'Bezahlt'

/** An invoice named by a case: the one that settles it, or a draft that names it. */
export interface FallRechnungVerweis {
  id: string
  art: 'Rechnung' | 'Stornorechnung'
  nummer: string | null
  rechnungsdatum: string | null
}

/** The installer's credit note that settles a case instead of an own invoice. */
export interface GutschriftVerweis {
  buchungId: string
  belegnummer: string
  belegdatum: string
  zahlungsdatum: string | null
}

export interface VermittlungsfallView {
  id: string
  bezeichnung: string
  endkunde: string | null
  endkundeOrt: string | null
  auftraggeberId: string | null
  auftraggeberName: string | null
  auftragsnummer: string | null
  auftragsdatum: string | null
  auftragssumme: number | null
  provisionssatzProzent: number | null
  provisionBerechnet: number | null
  /** What an invoice takes: set by hand or calculated. */
  provision: number | null
  provisionUeberschrieben: boolean
  stand: VermittlungsfallStand
  status: VermittlungsfallStatus
  notiz: string | null
  rechnung: FallRechnungVerweis | null
  entwuerfe: FallRechnungVerweis[]
  gutschrift: GutschriftVerweis | null
  version: number
}

const base = (mandantId: string) => `/mandanten/${mandantId}/vermittlungsfaelle`

export const vermittlungsfaelleKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'vermittlungsfaelle'] as const,
  liste: (mandantId: string, filter: { status?: VermittlungsfallStatus; auftraggeberId?: string } = {}) =>
    [...vermittlungsfaelleKeys.all(mandantId), 'liste', filter.status ?? null, filter.auftraggeberId ?? null] as const,
  fall: (mandantId: string, id: string) => [...vermittlungsfaelleKeys.all(mandantId), 'fall', id] as const,
}

/** The cases, newest first; optionally of one status or one Auftraggeber (only identifiers in the address). */
export const vermittlungsfaelleQuery = (mandantId: string, filter: { status?: VermittlungsfallStatus; auftraggeberId?: string } = {}) =>
  queryOptions({
    queryKey: vermittlungsfaelleKeys.liste(mandantId, filter),
    queryFn: ({ signal }) => {
      const query = new URLSearchParams()
      if (filter.status) query.set('status', filter.status)
      if (filter.auftraggeberId) query.set('auftraggeberId', filter.auftraggeberId)
      return api<VermittlungsfallView[]>(`${base(mandantId)}${query.size > 0 ? `?${query.toString()}` : ''}`, { signal })
    },
  })

/** A case can go on an invoice once its order is given, its commission known and nothing settles it yet. */
export function istAbrechenbar(fall: VermittlungsfallView): boolean {
  return fall.status === 'AuftragErteilt' && fall.provision !== null && fall.gutschrift === null && fall.rechnung === null
}
