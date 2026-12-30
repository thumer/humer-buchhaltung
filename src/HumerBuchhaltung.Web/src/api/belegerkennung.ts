import { queryOptions, useMutation, useMutationState, useQueryClient } from '@tanstack/react-query'
import type { BuchungArt } from './belege.ts'
import { belegeKeys } from './belege.ts'
import { api, ApiError } from './client.ts'
import { vorschlaegeKeys } from './vorschlaege.ts'

/** Whether the Belegerkennung is set up, and how many pages it reads at most. */
export interface BelegerkennungStatus {
  verfuegbar: boolean
  maxSeiten: number
}

/** How sure the recognition is about a value: „Sicher erkannt“, „Bitte prüfen“, „Unsicher“. */
export type ErkennungsSicherheit = 'Hoch' | 'Mittel' | 'Niedrig'

/**
 * A field read off the document. `feld` is named as the fields of the Buchung form (`partnerId`,
 * `belegnummer`, `positionen.0.ust`); `iban` and `zahlungsreferenz` only inform. `text` is what was read.
 */
export interface ErkanntesFeld {
  feld: string
  label: string
  text: string | null
  sicherheit: ErkennungsSicherheit
  konfidenz: number | null
  stelle: { seite: number } | null
}

/** A field that was not found, or found but not matched; `gelesen` is what was read. */
export interface NichtGefunden {
  feld: string
  label: string
  gelesen: string | null
}

/** The prepared Buchung: what is known, the rest empty (null). */
export interface ErkannteBuchung {
  art: BuchungArt | null
  geschaeftspartnerId: string | null
  belegnummer: string | null
  belegdatum: string | null
  leistungsdatum: string | null
  zahlungsdatum: string | null
  zahlungsweg: 'Bank' | 'Bar' | 'PrivatAusgelegt' | 'Entnahme' | null
  technischeAnlageId: string | null
  positionen: {
    bezeichnung: string | null
    kategorieId: string | null
    steuerschluessel: string | null
    netto: number | null
    umsatzsteuer: number | null
    brutto: number | null
  }[]
}

/**
 * What was read of a Geschäftspartner the Mandant does not have yet, named as the fields of the Stammdaten. `country` is
 * null when the Beleg does not say it: a person has to.
 */
export interface PartnerVorschlag {
  name: string
  uid: string | null
  street: string | null
  postalCode: string | null
  city: string | null
  country: string | null
  ibans: string[]
}

/** The kept result of the last recognition of a Beleg. With `vorschlagId` a Vorschlag went to the Eingang. */
export interface BelegErkennung {
  belegId: string
  erkanntAm: string
  quelle: string
  seiten: number | null
  vorschlagId: string | null
  vorschlagOffen: boolean
  buchung: ErkannteBuchung
  felder: ErkanntesFeld[]
  nichtGefunden: NichtGefunden[]
  hinweise: string[]
  fehltFuerVorschlag: string[]
  /** Only when no known partner fits. */
  neuerPartner?: PartnerVorschlag | null
  /** The result was kept before address and IBAN of a new partner were: reading again gets them. */
  partnerNachlesen?: boolean
}

const base = (mandantId: string) => `/mandanten/${mandantId}/belege`

export const belegerkennungKeys = {
  status: (mandantId: string) => ['mandanten', mandantId, 'belegerkennung', 'status'] as const,
  ergebnis: (mandantId: string, belegId: string) => ['mandanten', mandantId, 'belegerkennung', 'ergebnis', belegId] as const,
}

export const belegerkennungStatusQuery = (mandantId: string) =>
  queryOptions({
    queryKey: belegerkennungKeys.status(mandantId),
    queryFn: ({ signal }) => api<BelegerkennungStatus>(`${base(mandantId)}/erkennung`, { signal }),
    staleTime: 5 * 60_000,
  })

/** The kept result; null while the Beleg was never recognised (the server answers 204, no error). */
export const belegErkennungQuery = (mandantId: string, belegId: string) =>
  queryOptions({
    queryKey: belegerkennungKeys.ergebnis(mandantId, belegId),
    queryFn: async ({ signal }) => (await api<BelegErkennung | undefined>(`${base(mandantId)}/${belegId}/erkennung`, { signal })) ?? null,
  })

/**
 * The refusal when the Beleg was read already (its result is kept, or its Vorschlag waits in the
 * Eingang): reading again costs again and replaces it, so only with `ersetzen`.
 */
export const istErsetzbar = (error: unknown) => error instanceof ApiError && error.status === 409 && error.extensions['ersetzbar'] === true

/**
 * Reads the Beleg (takes seconds). The result is kept by the server, also when the page is left
 * meanwhile; a complete one is in the Eingang as a Vorschlag, and the Beleg then waits there
 * instead of in the Belegprüfung. Reading again (`ersetzen`) may take an earlier Vorschlag out of
 * the Eingang, so Eingang and Belege reload after every run that replaced one.
 */
export function useBelegErkennen(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationKey: erkennenKey(mandantId),
    mutationFn: ({ belegId, ersetzen }: { belegId: string; ersetzen?: boolean }) =>
      api<BelegErkennung>(`${base(mandantId)}/${belegId}/erkennung`, { body: { ersetzen: ersetzen ?? false } }),
    onSuccess: (ergebnis, { ersetzen }) => {
      client.setQueryData(belegerkennungKeys.ergebnis(mandantId, ergebnis.belegId), ergebnis)
      if (ergebnis.vorschlagId || ersetzen) {
        void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
        void client.invalidateQueries({ queryKey: vorschlaegeKeys.all(mandantId) })
      }
    },
  })
}
const erkennenKey = (mandantId: string) => ['mandanten', mandantId, 'belegerkennung', 'erkennen'] as const

/**
 * Whether a recognition of this Beleg runs from this browser right now – also after the dialog or
 * card that started it is gone, so that a list can say „wird gelesen“ for its row.
 */
export function useWirdGelesen(mandantId: string, belegId: string): boolean {
  const laufend = useMutationState({
    filters: { mutationKey: erkennenKey(mandantId), status: 'pending' },
    select: (mutation) => (mutation.state.variables as { belegId: string } | undefined)?.belegId,
  })
  return laufend.includes(belegId)
}