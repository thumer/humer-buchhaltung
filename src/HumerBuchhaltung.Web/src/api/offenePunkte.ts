import { queryOptions, useQuery } from '@tanstack/react-query'
import { api } from './client.ts'
import type { GsvgAusnahmeStand } from './gsvg.ts'
import type { UvaZeitraum } from './uva.ts'
import type { VeranlagungOffen } from './veranlagung.ts'
import type { FehlendeBuchung } from './vorlagen.ts'

// „Was ist zu tun?“ for a Mandant and a year, as the server composes it from the services that own
// each figure. Every count is the length of the list it leads to; the page only shows and links.
// Amounts are euros with two decimals, dates ISO days ("2026-11-30") in Austria.

/** Things that wait for a person: how many, and the day the oldest one came in. */
export interface Wartend {
  anzahl: number
  aeltester: string | null
}

/** Buchungen of the year without Beleg (a Storno needs none), as the Buchungsliste shows them with „ohne Beleg“. */
export interface OhneBeleg {
  anzahl: number
  /** Gross amounts of their positions, added up. */
  summe: number
}

export type FristArt = 'Uva'

/** Something due. `tageBis` counts from today and is negative once passed; a UVA leads to its period. */
export interface Frist {
  art: FristArt
  titel: string
  faelligAm: string
  tageBis: number
  ueberfaellig: boolean
  /** The year of the period, for the address of the UVA page. */
  jahr: number
  /** The UVA period, "2026-Q4". */
  zeitraum: string | null
}

/** How many of the Buchungen the Vorlagen expect in the running period are there. */
export interface VorlagenStand {
  erwartet: number
  da: number
}

/**
 * The period today falls into: the UVA period, or the calendar quarter without UVA. `uva` is null
 * without UVA; its `ergebnis` is null for a year without rule set.
 */
export interface LaufenderZeitraum {
  bezeichnung: string
  von: string
  bis: string
  uva: UvaZeitraum | null
  vorlagen: VorlagenStand
}

/** What the start page puts first; the server decides by the accepted order (NaechsterSchrittRegel). */
export type NaechsterSchritt = 'Eingang' | 'Belege' | 'Frist' | 'Kleinunternehmer' | 'Sozialversicherung' | 'Ueberfaellig' | 'Abrechnen' | 'Entwurf' | 'Fehlend' | 'OhneBeleg' | 'Veranlagung' | 'Erledigt'

/** The open invoice overdue longest: where „ist seit 7 Tagen fällig“ leads. */
export interface UeberfaelligeRechnung {
  id: string
  nummer: string | null
  faelligAm: string
  ueberfaelligTage: number
}

/** Issued invoices not paid yet: how many and their gross sum, and how many of them are overdue. */
export interface OffeneRechnungenStand {
  anzahl: number
  summe: number
  ueberfaellig: number
  summeUeberfaellig: number
  aelteste: UeberfaelligeRechnung | null
}

/** Invoice drafts, whatever their year; `einzigerId` when there is exactly one, to open it. */
export interface RechnungsentwuerfeStand {
  anzahl: number
  einzigerId: string | null
}

/** Cases whose order came through and that no invoice or draft has yet; their commission added up by the server. */
export interface AbzurechnendeFaelle {
  anzahl: number
  provision: number
  /** The installers they belong to: one invoice each. */
  auftraggeber: number
}

export type KleinunternehmerStufe = 'ImRahmen' | 'NaehertSich' | 'Ueberschritten'
export type KleinunternehmerFolge = 'Keine' | 'EndetMitJahresende' | 'EndetSofort'

/** The counter of the Kleinunternehmer limit of the year, as the service of the invoices reports it. */
export interface Kleinunternehmerstand {
  jahr: number
  umsatzgrenze: number
  toleranzgrenze: number
  warngrenze: number
  umsatz: number
  umsatzVorjahr: number
  stufe: KleinunternehmerStufe
  folge: KleinunternehmerFolge
  vorjahrUeberschritten: boolean
  bisZurGrenze: number
  grenzeUeberschrittenAm: string | null
  toleranzUeberschrittenAm: string | null
  imEntwurf: number
  anzahl: number
}

export interface OffenePunkte {
  jahr: number
  /** Today in Austria. */
  heute: string
  /** Vorschläge waiting for a confirmation, whatever their year. */
  eingang: Wartend
  /** Belege waiting for the Belegprüfung, whatever their year. */
  belege: Wartend
  ohneBeleg: OhneBeleg
  /** Expected Buchungen of the year that are missing, after the grace period. */
  fehlend: FehlendeBuchung[]
  /** What is due, earliest first, whatever year is chosen. */
  fristen: Frist[]
  /** Only when today lies in the chosen year. */
  laufend: LaufenderZeitraum | null
  /** Open invoices of today, whatever year is chosen. */
  rechnungen: OffeneRechnungenStand
  entwuerfe: RechnungsentwuerfeStand
  /** Orders waiting for their invoice, whatever year is chosen. */
  abrechnen: AbzurechnendeFaelle
  /** Only for a Kleinunternehmer in a year with rule set. */
  kleinunternehmer: Kleinunternehmerstand | null
  /** The GSVG exemption counter of the year; only when an exemption period touches it. */
  gsvg: GsvgAusnahmeStand | null
  naechsterSchritt: NaechsterSchritt
  /** The year before today's when nothing hinders closing it any more; a quiet hint, never the next step. */
  abschliessbaresJahr: number | null
  /** Imported bank lines nobody cleared yet, whatever their year; null while the Mandant has imported none. */
  bankzeilen: Wartend | null
  /** The Arbeitnehmerveranlagung of the year before today's that is open, or whose Lohnzettel are missing; only for a Privatperson. */
  veranlagung: VeranlagungOffen | null
  /**
   * The pairs of Buchungen of the year that likely count one business case twice (docs/DOPPELTE.md); null when there is
   * none. A quiet hint, never the next step.
   */
  moeglicheDoppelte?: number | null
  /**
   * The payments around the turn of the year a person may assign to the neighbouring year of the Einnahmen-Ausgaben-Rechnung
   * and nobody decided about (`jahreswechselOffenQuery` lists them); null when there is none. A quiet hint, never the next step.
   */
  jahreswechsel?: number | null
  /**
   * Attachments from a shared mailbox folder that wait for this person to say which Mandant they belong to
   * (docs/POSTFACH.md); null when there is none or the person may not decide them. A quiet hint, never the next step.
   */
  postfachZuordnen?: number | null
}

export const offenePunkteKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'offene-punkte'] as const,
  jahr: (mandantId: string, jahr: number) => [...offenePunkteKeys.all(mandantId), jahr] as const,
}

/**
 * Whether a cached query is „Was ist zu tun?“ of some Mandant. Almost every change anywhere moves
 * one of its numbers (a Buchung, a Beleg, a Vorlage, a report, a Steuerprofil), so the query client
 * marks it stale after every successful change (src/api/queries.ts) instead of each change naming it.
 */
export function istOffenePunkte(queryKey: readonly unknown[]): boolean {
  return queryKey[0] === 'mandanten' && queryKey[2] === 'offene-punkte'
}

/**
 * Asked anew on every visit of the start page: what it shows changes with every Buchung, Beleg,
 * Vorlage and report elsewhere, and the answer is cheap.
 */
export const offenePunkteQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: offenePunkteKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<OffenePunkte>(`/mandanten/${mandantId}/offene-punkte?jahr=${jahr}`, { signal }),
    staleTime: 0,
  })

export function useOffenePunkte(mandantId: string, jahr: number) {
  return useQuery(offenePunkteQuery(mandantId, jahr))
}

/**
 * How many Vorschläge wait in the Eingang, for the number at the menu entry. Read from the same
 * query as the start page, so the number and the page never disagree and the start page asks once.
 */
export function useEingangAnzahl(mandantId: string | undefined, jahr: number): number | undefined {
  return useQuery({
    ...offenePunkteQuery(mandantId ?? '', jahr),
    enabled: mandantId !== undefined,
    // The menu stays mounted: changes mark the query stale anyway, so opening the phone menu need not ask again.
    staleTime: 30_000,
    select: (punkte) => punkte.eingang.anzahl,
  }).data
}
