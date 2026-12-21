import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { buchungenKeys, type BuchungEingabe, type BuchungView } from './buchungen.ts'
import { api } from './client.ts'

// The UVA of a Mandant as the server calculates it. Every figure comes from the rule set on the
// server; the page only shows, compares with zero and formats. Amounts are euros with two
// decimals, dates ISO days ("2026-11-30"). A period is named by its Kennung: "2026-Q3", "2026-07".

export type UvaZeitraumArt = 'Monat' | 'Quartal'
export type Versteuerungsart = 'Istbesteuerung' | 'Sollbesteuerung'
/** Not begun, running (today falls into it) or over – by today in Austria, as the server says. */
export type UvaLage = 'Kommend' | 'Laufend' | 'Abgeschlossen'
/** Not reported, reported once, or reported and corrected at least once. */
export type UvaZeitraumStatus = 'Offen' | 'Gemeldet' | 'Berichtigt'
export type UvaKennzahlRolle = 'Bemessungsgrundlage' | 'BemessungsgrundlageMitSteuer' | 'Umsatzsteuer' | 'Vorsteuer' | 'Ergebnis' | 'UmsatzsteuerBerichtigung' | 'VorsteuerBerichtigung'

/** Kennzahl 095 without a sign: the direction is in `art`, `betrag` is never negative. */
export interface UvaErgebnis {
  art: 'Zahllast' | 'Guthaben'
  betrag: number
}

/** One report: the first one or a Berichtigung, with the figures exactly as reported. */
export interface UvaMeldung {
  id: string
  berichtigung: boolean
  gemeldetAm: string
  erfasstAm: string
  erfasstVon: string
  ergebnis: UvaErgebnis
  regelwerk: string | null
  kennzahlen: { kennzahl: string; betrag: number; steuer: number | null }[]
}

/**
 * A period. `ergebnis` comes from today's data (null for a year without rule set). For a
 * reported one, `gemeldet` is the report that counts now and `abweichung` whether today's data differ – no error:
 * Buchungen stay changeable until the year is closed; a Berichtigung or the annual declaration settles it.
 */
export interface UvaZeitraum {
  kennung: string
  art: UvaZeitraumArt
  nummer: number
  bezeichnung: string
  von: string
  bis: string
  faelligAm: string
  lage: UvaLage
  status: UvaZeitraumStatus
  gemeldet: UvaMeldung | null
  ergebnis: UvaErgebnis | null
  abweichung: boolean
  /** The first day it can be marked as reported: the day after it ended. */
  meldbarAb: string
  /** A period of a past year before the books of the application begin: filed outside, never due here. */
  vorDerAnwendung: boolean
  /** Reported: Kennzahl 095 by the books minus as reported, signed (positive: more to pay or less credit); else null. */
  differenz?: number | null
}

/** One Kennzahl as reported (the stored report), by the books now and the difference (by the books minus reported). */
export interface UvaVergleichKennzahl {
  nummer: string
  label: string
  gemeldet: number
  lautBuechern: number
  differenz: number
  /** Only where the form has the tax column. */
  gemeldetSteuer: number | null
  lautBuechernSteuer: number | null
  steuerDifferenz: number | null
}

/** Kennzahl 095 as reported, by the books and the difference, signed (positive Zahllast, negative Guthaben), and said in words. */
export interface UvaVergleichErgebnis {
  gemeldet: number
  lautBuechern: number
  differenz: number
  gemeldetView: UvaErgebnis
  lautBuechernView: UvaErgebnis
}

/** Reported against the books for a period or a year: every Kennzahl in the order of the form, and 095. */
export interface UvaVergleich {
  kennzahlen: UvaVergleichKennzahl[]
  ergebnis: UvaVergleichErgebnis
  hatUnterschied: boolean
}

/** Why a Buchung makes the books differ from the report: added after it, changed since, or now in another period. */
export type UvaAbweichungsgrund = 'NichtGemeldet' | 'Geaendert' | 'Verschoben'

/** A Buchung behind a difference to the report; `jetztIn` names the period it counts in now when moved. */
export interface UvaBuchungAbweichung {
  buchungId: string
  belegnummer: string
  partnerName: string
  datum: string
  grund: UvaAbweichungsgrund
  jetztIn: string | null
}

export interface UvaJahr {
  jahr: number
  /** Today in Austria; decides `lage`. */
  heute: string
  /** Whether the year has a rule set; without one nothing can be calculated. */
  regelwerk: boolean
  zeitraeume: UvaZeitraum[]
  /** The reported periods of the year added up, as reported against the books; null while none is reported. */
  vergleich?: UvaVergleich | null
  /** Kennungen of the periods of the year without a report (not before the application), so a total is not taken for complete. */
  nichtGemeldet?: string[]
}

/** One item behind a figure: a position of a Buchung with what it adds to that figure. */
export interface UvaPosten {
  buchungId: string
  positionNr: number
  /** The Stichtag of the Buchung; the Belegdatum while unpaid. */
  datum: string
  belegnummer: string
  partnerName: string
  bezeichnung: string
  betrag: number
  /** An Ausgabe caught up here: the reported period it belongs to by its own date (`datum`). */
  nachgeholtAus: string | null
}

export interface UvaKennzahl {
  nummer: string
  rolle: UvaKennzahlRolle
  label: string
  erklaerung: string
  betrag: number
  /** Only where the form shows the tax beside the amount (022, 029). */
  steuer: number | null
  posten: UvaPosten[]
  steuerPosten: UvaPosten[]
  /** Reported other than its items add up to (a negative total, see the hints): what the items add up to. */
  rechnerischBetrag?: number | null
  rechnerischSteuer?: number | null
}

/** A Kennzahl where today's data differ from the report; `posten` are the Buchungen not in any report yet. */
export interface UvaAbweichung {
  nummer: string
  label: string
  gemeldet: number
  heute: number
  differenz: number
  gemeldetSteuer: number | null
  heuteSteuer: number | null
  steuerDifferenz: number | null
  posten: UvaPosten[]
}

/** What should be done before reporting. Amounts of the items are gross, Ausgaben negative. */
export interface UvaNochOffen {
  vorschlaege: number
  belegeZuPruefen: number
  ohneBeleg: UvaPosten[]
  unbezahlt: UvaPosten[]
}

/**
 * The UVA of one period. `kennzahlen` and `ergebnis` are today's data: what to type into
 * FinanzOnline while the period is open. Once reported, `gemeldet` holds the figures that count
 * (with the items of the reported Buchungen), `meldungen` the chain of reports, `abweichungen`
 * what differs today, and `nachtraege` the Buchungen in no report yet.
 */
export interface UvaAuswertung {
  zeitraum: UvaZeitraum
  versteuerungsart: Versteuerungsart
  regelwerk: string | null
  kennzahlen: UvaKennzahl[]
  ergebnis: UvaErgebnis | null
  meldungen: UvaMeldung[]
  gemeldet: UvaKennzahl[]
  abweichungen: UvaAbweichung[]
  nachtraege: UvaPosten[]
  nochOffen: UvaNochOffen
  /** What of the rule set of the year is still provisional for the UVA, as sentences to show; empty when nothing is. */
  vorlaeufig?: string[] | null
  /** How a negative figure of the period is reported, or that it needs to be clarified; sentences to show. */
  hinweise?: string[] | null
  /** Reported: gemeldet, laut Büchern and Differenz for every Kennzahl and 095; null while not reported. */
  vergleich?: UvaVergleich | null
  /** Reported: the Buchungen behind a difference; a deleted one shows only in the figures. */
  abweichende?: UvaBuchungAbweichung[]
}

const base = (mandantId: string) => `/mandanten/${mandantId}/uva`

export const uvaKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'uva'] as const,
  jahr: (mandantId: string, jahr: number) => [...uvaKeys.all(mandantId), 'jahr', jahr] as const,
  zeitraum: (mandantId: string, kennung: string) => [...uvaKeys.all(mandantId), 'zeitraum', kennung] as const,
}

/** The periods of a year by the Steuerprofil: quarters or months. */
export const uvaJahrQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: uvaKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<UvaJahr>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

export const uvaQuery = (mandantId: string, kennung: string) =>
  queryOptions({
    queryKey: uvaKeys.zeitraum(mandantId, kennung),
    queryFn: ({ signal }) => api<UvaAuswertung>(`${base(mandantId)}/${encodeURIComponent(kennung)}`, { signal }),
  })

/**
 * After reporting, correcting or a Nachtrag the UVA and the Buchungen of the Mandant reload:
 * reported Buchungen are locked from then on.
 */
function useUvaMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: uvaKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
      ]),
  })
}

/**
 * Refused (409) before the day after the period ended (`meldbarAb`), a second time, and while Vorschläge of the period
 * wait in the Eingang unless `trotzOffenerVorschlaege` confirms it.
 */
export function useMeldeUva(mandantId: string) {
  return useUvaMutation(mandantId, ({ kennung, gemeldetAm, trotzOffenerVorschlaege }: { kennung: string; gemeldetAm: string; trotzOffenerVorschlaege?: boolean }) =>
    api<UvaAuswertung>(`${base(mandantId)}/${encodeURIComponent(kennung)}/meldung`, { body: { gemeldetAm, trotzOffenerVorschlaege } }),
  )
}

/** Refused (409) while today's data give what was reported. */
export function useBerichtigeUva(mandantId: string) {
  return useUvaMutation(mandantId, ({ kennung, gemeldetAm }: { kennung: string; gemeldetAm: string }) =>
    api<UvaAuswertung>(`${base(mandantId)}/${encodeURIComponent(kennung)}/berichtigung`, { body: { gemeldetAm } }),
  )
}

/** A Buchung missing from a reported period; it counts there once the Berichtigung is reported. */
export function useUvaNachtrag(mandantId: string) {
  return useUvaMutation(mandantId, ({ kennung, eingabe }: { kennung: string; eingabe: BuchungEingabe }) =>
    api<BuchungView>(`${base(mandantId)}/${encodeURIComponent(kennung)}/nachtraege`, { body: eingabe }),
  )
}
