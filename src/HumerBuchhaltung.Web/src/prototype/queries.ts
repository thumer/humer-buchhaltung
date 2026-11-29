import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { BelegDatei, BuchungEingabe, EingangRueckgaengig, Rueckgaengig } from './model.ts'
import * as store from './store.ts'

export { EingangFehler } from './store.ts'

// Queries and mutations of the prototype, in the style of src/api/queries.ts: pages read with
// useQuery(xQuery(…)) and change with the hooks below. Every key starts with ['prototyp', Mandant].
// Almost every change moves several numbers at once (a confirmed Vorgang changes the Eingang,
// the Buchungen, the UVA and the start page), so a change invalidates everything of its Mandant.

export const prototypKeys = {
  all: ['prototyp'] as const,
  datenstand: ['prototyp', 'datenstand'] as const,
  mandant: (mandantId: string) => ['prototyp', mandantId] as const,
  stammdaten: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'stammdaten'] as const,
  buchungen: (mandantId: string, jahr: number) => [...prototypKeys.mandant(mandantId), 'buchungen', jahr] as const,
  buchung: (mandantId: string, buchungId: string) => [...prototypKeys.mandant(mandantId), 'buchung', buchungId] as const,
  eingang: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'eingang'] as const,
  belege: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'belege'] as const,
  belegpruefung: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'belegpruefung'] as const,
  beleg: (mandantId: string, belegId: string) => [...prototypKeys.mandant(mandantId), 'beleg', belegId] as const,
  wirtschaftsgueter: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'wirtschaftsgueter'] as const,
  meldezeitraeume: (mandantId: string, jahr: number) => [...prototypKeys.mandant(mandantId), 'meldezeitraeume', jahr] as const,
  uva: (mandantId: string, meldezeitraumId: string) => [...prototypKeys.mandant(mandantId), 'uva', meldezeitraumId] as const,
  vorlagen: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'vorlagen'] as const,
  fristen: (mandantId: string) => [...prototypKeys.mandant(mandantId), 'fristen'] as const,
  offenePunkte: (mandantId: string, jahr: number) => [...prototypKeys.mandant(mandantId), 'offene-punkte', jahr] as const,
}

// --- Reading ------------------------------------------------------------------------------------

/**
 * Changes whenever „Daten zurücksetzen“ starts over with the fictitious data. A page that keeps
 * something about the data (a draft, ticks, a selection) gives it to the part holding that state
 * as `key`, so that the state goes with the data. Undefined while loading.
 */
export function useDatenstand(): number | undefined {
  return useQuery({ queryKey: prototypKeys.datenstand, queryFn: store.getDatenstand, staleTime: Infinity }).data
}

/** Partner, Kategorien, Steuerschlüssel and Anlagen: what forms pick from and lists show names of. */
export const prototypStammdatenQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.stammdaten(mandantId), queryFn: () => store.getStammdaten(mandantId) })

export const buchungenQuery = (mandantId: string, jahr: number) =>
  queryOptions({ queryKey: prototypKeys.buchungen(mandantId, jahr), queryFn: () => store.listBuchungen(mandantId, jahr) })

export const buchungQuery = (mandantId: string, buchungId: string) =>
  queryOptions({ queryKey: prototypKeys.buchung(mandantId, buchungId), queryFn: () => store.getBuchung(mandantId, buchungId) })

/** All Eingangsvorgänge, also confirmed and rejected ones; the waiting ones are calc.offeneVorgaenge. */
export const eingangQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.eingang(mandantId), queryFn: () => store.listEingang(mandantId) })

export const belegeQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.belege(mandantId), queryFn: () => store.listBelege(mandantId) })

/** The Belege waiting for the Belegprüfung, oldest first. */
export const belegpruefungQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.belegpruefung(mandantId), queryFn: () => store.listBelegeZuPruefen(mandantId) })

export const belegQuery = (mandantId: string, belegId: string) =>
  queryOptions({ queryKey: prototypKeys.beleg(mandantId, belegId), queryFn: () => store.getBeleg(mandantId, belegId) })

/** The asset register: every Wirtschaftsgut with its depreciation plan over all years. */
export const wirtschaftsgueterQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.wirtschaftsgueter(mandantId), queryFn: () => store.listWirtschaftsgueter(mandantId) })

export const meldezeitraeumeQuery = (mandantId: string, jahr: number) =>
  queryOptions({ queryKey: prototypKeys.meldezeitraeume(mandantId, jahr), queryFn: () => store.listMeldezeitraeume(mandantId, jahr) })

/** The UVA figures of one period ("2026-Q4"), each with the positions behind it, and the result. */
export const uvaQuery = (mandantId: string, meldezeitraumId: string) =>
  queryOptions({ queryKey: prototypKeys.uva(mandantId, meldezeitraumId), queryFn: () => store.getUva(mandantId, meldezeitraumId) })

export const vorlagenQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.vorlagen(mandantId), queryFn: () => store.listVorlagen(mandantId) })

/** All deadlines in the order they fall due, UVA ones included. */
export const fristenQuery = (mandantId: string) =>
  queryOptions({ queryKey: prototypKeys.fristen(mandantId), queryFn: () => store.listFristen(mandantId) })

/** "What is to do?": the numbers of the start page, each the length of a list another screen shows. */
export const offenePunkteQuery = (mandantId: string, jahr: number) =>
  queryOptions({ queryKey: prototypKeys.offenePunkte(mandantId, jahr), queryFn: () => store.getOffenePunkte(mandantId, jahr) })

// --- Changing -----------------------------------------------------------------------------------

/** A change in the prototype; afterwards everything of the Mandant reloads. Errors are ApiError with a German message. */
function usePrototypMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: prototypKeys.mandant(mandantId) }),
  })
}

/**
 * Creates a Buchung with status Geprueft; with `datei` a file chosen in the form becomes its
 * Beleg. Refused (409) in a reported period. Taken back with useUndo and `{ aktion: 'Gebucht' }`.
 */
export function useCreateBuchung(mandantId: string) {
  return usePrototypMutation(mandantId, (variables: BuchungEingabe | { eingabe: BuchungEingabe; datei?: BelegDatei }) =>
    'eingabe' in variables ? store.createBuchung(mandantId, variables.eingabe, variables.datei) : store.createBuchung(mandantId, variables),
  )
}

/** Refused (409) for a reported Buchung: that one can only be cancelled. */
export function useUpdateBuchung(mandantId: string) {
  return usePrototypMutation(mandantId, ({ buchungId, eingabe }: { buchungId: string; eingabe: BuchungEingabe }) => store.updateBuchung(mandantId, buchungId, eingabe))
}

/** Creates the Storno of a Buchung, dated today; returns the Storno. */
export function useStornoBuchung(mandantId: string) {
  return usePrototypMutation(mandantId, ({ buchungId, begruendung }: { buchungId: string; begruendung?: string }) =>
    store.stornoBuchung(mandantId, buchungId, begruendung),
  )
}

/**
 * Confirms one or several Vorgänge; `geaendert` holds corrected proposals by Vorgang ID.
 * The result goes to useUndoEingang for the "Rückgängig" button.
 */
export function useConfirmEingang(mandantId: string) {
  return usePrototypMutation(mandantId, ({ vorgangIds, geaendert }: { vorgangIds: readonly string[]; geaendert?: Readonly<Record<string, BuchungEingabe>> }) =>
    store.confirmEingang(mandantId, vorgangIds, geaendert),
  )
}

export function useRejectEingang(mandantId: string) {
  return usePrototypMutation(mandantId, (vorgangIds: readonly string[]) => store.rejectEingang(mandantId, vorgangIds))
}

export function useUndoEingang(mandantId: string) {
  return usePrototypMutation(mandantId, (rueckgaengig: EingangRueckgaengig) => store.undoEingang(mandantId, rueckgaengig))
}

/** Puts a photo or PDF from the phone into the Eingang, as a Vorgang to be completed there. */
export function useAddFotoBeleg(mandantId: string) {
  return usePrototypMutation(mandantId, (datei: BelegDatei) => store.addFotoBeleg(mandantId, datei))
}

/** Attaches a Beleg from the Belegprüfung to an existing Buchung. */
export function useAttachBeleg(mandantId: string) {
  return usePrototypMutation(mandantId, ({ buchungId, belegId }: { buchungId: string; belegId: string }) => store.attachBeleg(mandantId, buchungId, belegId))
}

/** Completes the Belegprüfung of one Beleg by booking what the person checked. */
export function useBookBeleg(mandantId: string) {
  return usePrototypMutation(mandantId, ({ belegId, eingabe }: { belegId: string; eingabe: BuchungEingabe }) => store.bookBeleg(mandantId, belegId, eingabe))
}

/** Discards a Beleg in the Belegprüfung; the result goes to useUndo for „Rückgängig“. */
export function useRejectBeleg(mandantId: string) {
  return usePrototypMutation(mandantId, (belegId: string) => store.rejectBeleg(mandantId, belegId))
}

/** Takes back a saved or booked Buchung, a Beleg laid to a Buchung, or a discarded Beleg. */
export function useUndo(mandantId: string) {
  return usePrototypMutation(mandantId, (rueckgaengig: Rueckgaengig) => store.undo(mandantId, rueckgaengig))
}

/** Marks a period as reported; its Buchungen are locked from then on. */
export function useMarkGemeldet(mandantId: string) {
  return usePrototypMutation(mandantId, (meldezeitraumId: string) => store.markGemeldet(mandantId, meldezeitraumId))
}

/** Starts over with the fictitious data of every Mandant. */
export function useResetDemoData() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: store.resetDemoData,
    // Everything, the Datenstand included, so that pages drop what they kept about the old data.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: prototypKeys.all }),
  })
}
