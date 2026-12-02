import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from './client.ts'

// The Prüflauf of a Mandant as the server sends it. Every hint – its sentence, severity and key – comes from the fixed rules
// of the server; nothing here decides what is noticeable. Days are ISO ("2026-11-30"), moments ISO with offset.

export type PruefSchwere = 'Fehler' | 'BitteAnsehen' | 'Hinweis'

/** `GeaendertSeitDurchsicht`: a conjecture of the language model whose Buchungen changed since its review; it waits for nobody. */
export type PruefhinweisZustand = 'Offen' | 'Entschieden' | 'GeaendertSeitEntscheidung' | 'GeaendertSeitDurchsicht'

export type PruefVerweisArt =
  | 'Buchung'
  | 'Beleg'
  | 'Geschaeftspartner'
  | 'Kategorie'
  | 'Vorlage'
  | 'UvaZeitraum'
  | 'Wirtschaftsgut'
  | 'TechnischeAnlage'
  | 'Eigenverbrauch'
  | 'EinnahmenAusgaben'
  | 'Kleinunternehmer'
  | 'Sozialversicherung'

/** A record a hint is about: kind, ID (or period, or year), name, and the year to open it in. */
export interface PruefVerweis {
  art: PruefVerweisArt
  kennung: string
  bezeichnung: string
  jahr: number | null
}

export interface PruefEntscheidung {
  id: string
  schluessel: string
  regel: string
  begruendung: string
  von: string | null
  am: string
  version: number
}

export interface Pruefhinweis {
  schluessel: string
  regel: string
  /** The rule in a few words. */
  titel: string
  schwere: PruefSchwere
  quelle: 'Regel' | 'Assistent'
  /** What is noticeable and what to do. */
  text: string
  verweise: PruefVerweis[]
  zustand: PruefhinweisZustand
  /** For a hint decided before: the decision, also when the hint changed since. */
  entscheidung: PruefEntscheidung | null
}

/**
 * Open hints of the fixed rules by severity, and how many hints are decided. `sauber`: no error and nothing to look at.
 * `vermutungen`: open conjectures of the review by the language model, counted apart; they never make a scope unclean.
 */
export interface PruefZahlen {
  fehler: number
  bitteAnsehen: number
  hinweise: number
  entschieden: number
  vermutungen: number
  offen: number
  sauber: boolean
}

/** The last review of the scope by the language model; `geaendert`: the Buchungen of the scope changed since. */
export interface PruefDurchsichtLetzte {
  am: string
  von: string | null
  durchgesehen: number
  gesamt: number
  vermutungen: number
  geaendert: boolean
}

/**
 * Whether a review can be asked for (`verfuegbar`: the language model is set up – the same one the Assistent asks, so it also
 * says whether the Assistent can be asked), whether one runs now, and the last one of the scope.
 */
export interface PruefDurchsichtStand {
  verfuegbar: boolean
  laeuft: boolean
  letzte: PruefDurchsichtLetzte | null
}

/** What a review ended with: the review stored now, or a calm sentence why there is none this time. */
export interface PruefDurchsichtErgebnis {
  problem: string | null
  letzte: PruefDurchsichtLetzte | null
}

export interface PruefLauf {
  am: string
  von: string | null
  zahlen: PruefZahlen
}

export interface PruefZeitraumWahl {
  kennung: string
  bezeichnung: string
}

/** A run of a year (`zeitraum` null) or of one Voranmeldungszeitraum. */
export interface Pruefung {
  jahr: number
  zeitraum: string | null
  bezeichnung: string
  von: string
  bis: string
  heute: string
  regelwerk: boolean
  zahlen: PruefZahlen
  /** Open, errors first. */
  offen: Pruefhinweis[]
  entschieden: Pruefhinweis[]
  /** The Voranmeldungszeiträume of the year to choose from; empty without UVA. */
  zeitraeume: PruefZeitraumWahl[]
  vorherigerLauf: PruefLauf | null
  durchsicht: PruefDurchsichtStand
  /** Conjectures of the language model whose Buchungen changed since its review: shown apart, counted nowhere. */
  ueberholt: Pruefhinweis[]
}

/** Where the Prüfung of a scope stands now, and its last recorded run. */
export interface PruefStand {
  jahr: number
  zeitraum: string | null
  bezeichnung: string
  zahlen: PruefZahlen
  sauber: boolean
  letzterLauf: PruefLauf | null
}

const base = (mandantId: string) => `/mandanten/${mandantId}/pruefung`

export const pruefungKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'pruefung'] as const,
  laeufe: (mandantId: string) => [...pruefungKeys.all(mandantId), 'lauf'] as const,
  lauf: (mandantId: string, jahr: number, zeitraum: string | undefined) => [...pruefungKeys.laeufe(mandantId), jahr, zeitraum ?? 'jahr'] as const,
  stand: (mandantId: string, jahr: number, zeitraum: string | undefined) => [...pruefungKeys.all(mandantId), 'stand', jahr, zeitraum ?? 'jahr'] as const,
  durchsichtLaeuft: (mandantId: string) => [...pruefungKeys.all(mandantId), 'durchsicht-laeuft'] as const,
}

/**
 * Whether a review by the language model runs for the Mandant: a slim question for the page to ask while one runs, instead of
 * running the whole Prüfung again and again.
 */
export const durchsichtLaeuftQuery = (mandantId: string) =>
  queryOptions({
    queryKey: pruefungKeys.durchsichtLaeuft(mandantId),
    queryFn: ({ signal }) => api<{ laeuft: boolean }>(`${base(mandantId)}/durchsichten/laeuft`, { signal }),
    staleTime: 0,
  })

/**
 * A run of the scope. Each fetch is a run the server records (when, by whom, what it found), so it is a POST; the hints are
 * calculated anew each time and change with every Buchung, so the page always asks again when it is shown.
 */
export const pruefungQuery = (mandantId: string, jahr: number, zeitraum: string | undefined) =>
  queryOptions({
    queryKey: pruefungKeys.lauf(mandantId, jahr, zeitraum),
    queryFn: ({ signal }) => api<Pruefung>(`${base(mandantId)}/laeufe`, { body: { jahr, zeitraum: zeitraum ?? null }, signal }),
    staleTime: 0,
  })

/** The figures of a scope without recording a run: for the UVA and the start page. A whole run on the server, so kept a minute. */
export const pruefStandQuery = (mandantId: string, jahr: number, zeitraum: string | undefined) =>
  queryOptions({
    queryKey: pruefungKeys.stand(mandantId, jahr, zeitraum),
    queryFn: ({ signal }) =>
      api<PruefStand>(`${base(mandantId)}/stand?jahr=${jahr}${zeitraum ? `&zeitraum=${encodeURIComponent(zeitraum)}` : ''}`, { signal }),
    staleTime: 60_000,
  })

export interface EntscheidungEingabe {
  jahr: number
  zeitraum: string | null
  schluessel: string[]
  begruendung: string
}

function usePruefungMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: pruefungKeys.all(mandantId) }),
  })
}

/** Refused (409) when a hint is not found any more; nothing is decided then. */
export function useEntscheiden(mandantId: string) {
  return usePruefungMutation(mandantId, (eingabe: EntscheidungEingabe) => api<PruefEntscheidung[]>(`${base(mandantId)}/entscheidungen`, { body: eingabe }))
}

export function useEntscheidungZuruecknehmen(mandantId: string) {
  return usePruefungMutation(mandantId, (entscheidung: PruefEntscheidung) =>
    api<PruefEntscheidung>(`${base(mandantId)}/entscheidungen/${entscheidung.id}?version=${entscheidung.version}`, { method: 'DELETE' }),
  )
}

/**
 * Has the language model review the Buchungen of the scope: only on a person's click, it sends them to the model and costs
 * tokens. Refused (409) while a review of the Mandant runs; a problem (limit, not set up) comes back as a sentence.
 */
export function useDurchsehen(mandantId: string) {
  return usePruefungMutation(mandantId, ({ jahr, zeitraum }: { jahr: number; zeitraum: string | null }) =>
    api<PruefDurchsichtErgebnis>(`${base(mandantId)}/durchsichten`, { body: { jahr, zeitraum } }),
  )
}