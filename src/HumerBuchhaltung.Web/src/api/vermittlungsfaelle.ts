import { queryOptions, useMutation, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { buchungenKeys } from './buchungen.ts'
import { api } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'

// The Vermittlungsfälle of a Mandant (/api/mandanten/<id>/vermittlungsfaelle), as the server sends them. The
// commission is calculated by the server – also while typing, through `berechneProvision` – never here. End customers
// are third persons: their name and place travel only in request and response bodies, never in an address or a key.

/** What a person sets: advised, or the end customer ordered at the installer. */
export type VermittlungsfallStand = 'Beraten' | 'AuftragErteilt'

/** Where a case stands. `Abgerechnet` and `Bezahlt` follow its invoice or the installer's credit note, never set by hand. */
export type VermittlungsfallStatus = 'Beraten' | 'AuftragErteilt' | 'Abgerechnet' | 'Bezahlt'

export type RechnungArt = 'Rechnung' | 'Stornorechnung'

/** An invoice named where it matters: the one that settles a case, or a draft that names it. A draft has no number. */
export interface RechnungVerweis {
  id: string
  art: RechnungArt
  nummer: string | null
  rechnungsdatum: string | null
}

/** The installer's credit note that settles a case: its Buchung, as the Buchungsliste names it, and whether it is paid. */
export interface GutschriftVerweis {
  buchungId: string
  belegnummer: string
  belegdatum: string
  zahlungsdatum: string | null
  /** The credit note was cancelled: it settles nothing any more, the case is open again. */
  storniert?: boolean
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
  /** Net, without Umsatzsteuer. */
  auftragssumme: number | null
  provisionssatzProzent: number | null
  /** Order sum × rate, as the server calculated it. */
  provisionBerechnet: number | null
  /** What an invoice takes: the amount set by hand, else the calculated one. */
  provision: number | null
  provisionUeberschrieben: boolean
  stand: VermittlungsfallStand
  status: VermittlungsfallStatus
  notiz: string | null
  rechnung: RechnungVerweis | null
  /** Drafts that name the case. */
  entwuerfe: RechnungVerweis[]
  gutschrift: GutschriftVerweis | null
  /**
   * The server's word whether the case can go on an invoice now (order, commission, nothing settles it). Optional: read
   * it through `istAbrechenbar`, which falls back to the same rule while a server does not send it.
   */
  abrechenbar?: boolean
  version: number
}

/** A case as entered; `version` is required for a change. `provisionBetrag` set means: this amount instead of the calculation. */
export interface VermittlungsfallEingabe {
  bezeichnung: string
  endkunde: string | null
  endkundeOrt: string | null
  auftraggeberId: string | null
  auftragsnummer: string | null
  auftragsdatum: string | null
  auftragssumme: number | null
  provisionssatzProzent: number | null
  provisionBetrag: number | null
  stand: VermittlungsfallStand
  notiz: string | null
  version?: number
}

/** The answer of the commission calculator: `betrag` is what counts, `berechnet` the calculation beside it. */
export interface ProvisionErgebnis {
  berechnet: number | null
  betrag: number | null
  ueberschrieben: boolean
}

/** A Buchung that can settle cases as the installer's credit note; `faelle` counts the cases it settles already. */
export interface GutschriftKandidat {
  buchungId: string
  belegnummer: string
  belegdatum: string
  zahlungsdatum: string | null
  brutto: number
  text: string | null
  faelle: number
}

export interface VermittlungsfaelleFilter {
  status?: VermittlungsfallStatus
  auftraggeberId?: string
  /** Only the cases no draft names. */
  ohneEntwurf?: boolean
}

export interface VermittlungsfallSumme {
  anzahl: number
  provision: number
}

/** The figures above the list, per status as the server computes it. */
export interface VermittlungsfaelleSummen {
  beraten: VermittlungsfallSumme
  auftragErteilt: VermittlungsfallSumme
  abgerechnet: VermittlungsfallSumme
  bezahlt: VermittlungsfallSumme
}

const base = (mandantId: string) => `/mandanten/${mandantId}/vermittlungsfaelle`

export const vermittlungsfaelleKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'vermittlungsfaelle'] as const,
  list: (mandantId: string, filter: VermittlungsfaelleFilter = {}) => [...vermittlungsfaelleKeys.all(mandantId), 'liste', filter] as const,
  detail: (mandantId: string, id: string) => [...vermittlungsfaelleKeys.all(mandantId), 'fall', id] as const,
  gutschriften: (mandantId: string, auftraggeberId: string) => [...vermittlungsfaelleKeys.all(mandantId), 'gutschriften', auftraggeberId] as const,
  summen: (mandantId: string) => [...vermittlungsfaelleKeys.all(mandantId), 'summen'] as const,
}

/** The cases, newest first; optionally of one status or one Auftraggeber. Not bound to a year. */
export const vermittlungsfaelleQuery = (mandantId: string, filter: VermittlungsfaelleFilter = {}) =>
  queryOptions({
    queryKey: vermittlungsfaelleKeys.list(mandantId, filter),
    queryFn: ({ signal }) => {
      const query = new URLSearchParams()
      if (filter.status) query.set('status', filter.status)
      if (filter.auftraggeberId) query.set('auftraggeberId', filter.auftraggeberId)
      if (filter.ohneEntwurf) query.set('ohneEntwurf', 'true')
      const suffix = query.size > 0 ? `?${query.toString()}` : ''
      return api<VermittlungsfallView[]>(`${base(mandantId)}${suffix}`, {
        signal,
      })
    },
  })

export const vermittlungsfallQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: vermittlungsfaelleKeys.detail(mandantId, id),
    queryFn: ({ signal }) => api<VermittlungsfallView>(`${base(mandantId)}/${id}`, { signal }),
  })

/** Count and commission per status for the figures above the list; the page adds nothing itself. */
export const vermittlungsfaelleSummenQuery = (mandantId: string) =>
  queryOptions({
    queryKey: vermittlungsfaelleKeys.summen(mandantId),
    queryFn: ({ signal }) => api<VermittlungsfaelleSummen>(`${base(mandantId)}/summen`, { signal }),
  })

/** The credit notes to choose from, the newest first; `weitere`: the server has more than it sent. */
export interface GutschriftAuswahl {
  kandidaten: GutschriftKandidat[]
  weitere: boolean
}

/**
 * The confirmed Einnahmen of an Auftraggeber that can settle its cases as its credit note; the server decides which.
 * Read defensively: a plain list (as before), or an object with the list and a flag that more exist – the flag's name
 * is assumed (`weitere`, else `mehr`) until the server's shape is settled.
 */
export const gutschriftenQuery = (mandantId: string, auftraggeberId: string) =>
  queryOptions({
    queryKey: vermittlungsfaelleKeys.gutschriften(mandantId, auftraggeberId),
    queryFn: async ({ signal }): Promise<GutschriftAuswahl> => {
      const antwort = await api<GutschriftKandidat[] | { kandidaten?: GutschriftKandidat[]; weitere?: boolean; mehr?: boolean }>(
        `${base(mandantId)}/gutschriften?auftraggeberId=${auftraggeberId}`,
        { signal },
      )
      return Array.isArray(antwort)
        ? { kandidaten: antwort, weitere: false }
        : { kandidaten: antwort.kandidaten ?? [], weitere: Boolean(antwort.weitere ?? antwort.mehr) }
    },
    staleTime: 0,
  })

/** The commission calculator; stores nothing. */
export const berechneProvision = (
  mandantId: string,
  frage: {
    auftragssumme: number | null
    provisionssatzProzent: number | null
    provisionBetrag: number | null
  },
  signal?: AbortSignal,
) =>
  api<ProvisionErgebnis>(`${base(mandantId)}/provision`, {
    body: frage,
    signal,
  })

/** The case as it was entered, for entering it again (the undo of a delete). */
export function eingabeAus(fall: VermittlungsfallView): VermittlungsfallEingabe {
  return {
    bezeichnung: fall.bezeichnung,
    endkunde: fall.endkunde,
    endkundeOrt: fall.endkundeOrt,
    auftraggeberId: fall.auftraggeberId,
    auftragsnummer: fall.auftragsnummer,
    auftragsdatum: fall.auftragsdatum,
    auftragssumme: fall.auftragssumme,
    provisionssatzProzent: fall.provisionssatzProzent,
    provisionBetrag: fall.provisionUeberschrieben ? fall.provision : null,
    stand: fall.stand,
    notiz: fall.notiz,
  }
}

/**
 * What a change of cases touches: the cases, the invoices (a draft shows the case's commission, a settled case its
 * invoice), and with a credit note the books (the Buchung names its cases). „Was ist zu tun?“ is invalidated by the
 * query client after every change anyway.
 */
async function nachAenderung(queryClient: QueryClient, mandantId: string, buecher: boolean) {
  const keys: (readonly unknown[])[] = [vermittlungsfaelleKeys.all(mandantId), ['mandanten', mandantId, 'rechnungen']]
  if (buecher) keys.push(buchungenKeys.all(mandantId), einnahmenAusgabenKeys.all(mandantId))
  await Promise.all(keys.map((queryKey) => queryClient.invalidateQueries({ queryKey })))
}

function useFallMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>, buecher = false) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () => nachAenderung(queryClient, mandantId, buecher),
  })
}

export function useCreateVermittlungsfall(mandantId: string) {
  return useFallMutation(mandantId, (eingabe: VermittlungsfallEingabe) => api<VermittlungsfallView>(base(mandantId), { body: eingabe }))
}

/** Refused (409) when someone changed the case since `eingabe.version`, or when it is settled and more than the note changes. */
export function useUpdateVermittlungsfall(mandantId: string) {
  return useFallMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: VermittlungsfallEingabe }) =>
    api<VermittlungsfallView>(`${base(mandantId)}/${id}`, {
      method: 'PUT',
      body: eingabe,
    }),
  )
}

/** Refused (409) while an invoice or credit note settles the case or a draft names it. Returns the case, for an undo. */
export function useDeleteVermittlungsfall(mandantId: string) {
  return useFallMutation(mandantId, ({ id, version }: { id: string; version: number }) =>
    api<VermittlungsfallView>(`${base(mandantId)}/${id}?version=${version}`, {
      method: 'DELETE',
    }),
  )
}

/** Enters a deleted case again, as it was: the undo of a delete. It gets a new ID. */
export function useRestoreVermittlungsfall(mandantId: string) {
  return useFallMutation(mandantId, (fall: VermittlungsfallView) => api<VermittlungsfallView>(base(mandantId), { body: eingabeAus(fall) }))
}

/** Settles the cases with the installer's credit note; all of them or none. */
export function useGutschriftZuordnen(mandantId: string) {
  return useFallMutation(
    mandantId,
    ({ buchungId, fallIds }: { buchungId: string; fallIds: string[] }) =>
      api<VermittlungsfallView[]>(`${base(mandantId)}/gutschrift`, {
        method: 'PUT',
        body: { buchungId, fallIds },
      }),
    true,
  )
}

/** Takes the credit note off a case; it is open for an invoice again. */
export function useGutschriftLoesen(mandantId: string) {
  return useFallMutation(
    mandantId,
    ({ id, version }: { id: string; version: number }) =>
      api<VermittlungsfallView>(`${base(mandantId)}/${id}/gutschrift?version=${version}`, { method: 'DELETE' }),
    true,
  )
}

/** The draft „Abrechnen“ creates: one line per case, each taking its commission and order details from the case. */
export interface AbrechnungsEntwurf {
  geschaeftspartnerId: string
  leistungVon: string | null
  leistungBis: string | null
  betreff: string | null
  fallIds: string[]
}

/**
 * Creates an invoice draft for cases of one Auftraggeber (POST …/rechnungen). Nothing is issued: the draft opens on the
 * invoice page, where it is checked and issued by a person.
 */
export function useAbrechnen(mandantId: string) {
  return useFallMutation(mandantId, (entwurf: AbrechnungsEntwurf) =>
    api<{ id: string; version: number; summeNetto: number; summeBrutto: number | null }>(`/mandanten/${mandantId}/rechnungen`, {
      body: {
        geschaeftspartnerId: entwurf.geschaeftspartnerId,
        leistungVon: entwurf.leistungVon,
        leistungBis: entwurf.leistungBis,
        betreff: entwurf.betreff,
        positionen: entwurf.fallIds.map((vermittlungsfallId) => ({
          vermittlungsfallId,
        })),
      },
    }),
  )
}

/**
 * The one rule whether a case can go on an invoice: its order is given, its commission known and nothing settles it (a
 * cancelled credit note settles nothing). The server says it in `abrechenbar`; until it sends that, the status it
 * computes says the same. Whether a draft names the case already is a question of its own (`entwuerfe`).
 */
export function istAbrechenbar(fall: VermittlungsfallView): boolean {
  return fall.abrechenbar ?? (fall.status === 'AuftragErteilt' && fall.provision !== null)
}

/** Billable, and no draft names it yet: the case waits for „Abrechnen“. */
export const wartetAufRechnung = (fall: VermittlungsfallView) => istAbrechenbar(fall) && fall.entwuerfe.length === 0

/**
 * The commission of the cases ticked in a dialog, added up from the amounts the server calculated per case – only for a
 * selection, which no sum from the server can know beforehand. The draft the server creates shows its own total.
 */
export const summeDerAuswahl = (faelle: readonly VermittlungsfallView[]) =>
  Math.round(faelle.reduce((summe, fall) => summe + (fall.provision ?? 0), 0) * 100) / 100
