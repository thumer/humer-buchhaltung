import { formatAmount } from '../../../ui/format.ts'
import { inZeitraum, stichtag, stornoZu, summeBuchung, type Betraege } from '../../calc.ts'
import type { Buchung, BuchungArt, BuchungStatus, Meldezeitraum, Position, PrototypStammdaten } from '../../model.ts'
import type { BuchungenSuche } from '../../search.ts'

// What the Buchungsliste shows: one row per Buchung, filtered and sorted in the browser. Sums are
// not made here; the page builds them with calc.einzelposten from exactly the rows shown.

const locale = 'de-AT'

/**
 * Expenses count negative in this list, so that a column sum is income minus expenses and the
 * sign tells income and expense apart without colour. A Storno of an expense turns positive.
 */
export function signed(art: BuchungArt, value: number): number {
  return art === 'Ausgabe' && value !== 0 ? -value : value
}

/** A Buchung still missing its Beleg. A Storno needs none: it refers to the original's. */
export function fehltBeleg(buchung: Buchung): boolean {
  return !buchung.belegId && !buchung.stornoVonId
}

export const statusLabels: Record<BuchungStatus, string> = {
  Vorschlag: 'Vorschlag',
  Geprueft: 'Geprüft',
  Gemeldet: 'Gemeldet',
  Festgeschrieben: 'Festgeschrieben',
}

export interface BuchungRow {
  buchung: Buchung
  /** The positions the filters let through: all of them unless a Kategorie is chosen. */
  positionen: Position[]
  partnerName: string
  /** Names of the Kategorien of `positionen`, each once. */
  kategorien: string[]
  /** Sums of `positionen`, expenses negative. */
  betraege: Betraege
  /** The Storno that cancels this Buchung, if it is in the same year. */
  storno?: Buchung
  /** The Buchung this Storno cancels, if it is in the same year. */
  original?: Buchung
  /** Lower-case text the free search looks in. */
  haystack: string
}

function signedBetraege(art: BuchungArt, positionen: readonly Position[]): Betraege {
  const sum = summeBuchung({ positionen: [...positionen] })
  return { netto: signed(art, sum.netto), ust: signed(art, sum.ust), brutto: signed(art, sum.brutto) }
}

function kategorieNamen(positionen: readonly Position[], namen: ReadonlyMap<string, string>): string[] {
  return [...new Set(positionen.map((position) => namen.get(position.kategorieId) ?? 'Ohne Kategorie'))]
}

/** One row per Buchung of the year, with the names the list shows and searches. */
export function buildRows(buchungen: readonly Buchung[], stammdaten: PrototypStammdaten): BuchungRow[] {
  const partnerNamen = new Map(stammdaten.partner.map((partner) => [partner.id, partner.name]))
  const kategorien = new Map(stammdaten.kategorien.map((kategorie) => [kategorie.id, kategorie.name]))
  const byId = new Map(buchungen.map((buchung) => [buchung.id, buchung]))

  return buchungen.map((buchung) => {
    const partnerName = partnerNamen.get(buchung.partnerId) ?? 'Unbekannter Partner'
    const namen = kategorieNamen(buchung.positionen, kategorien)
    const total = summeBuchung(buchung)
    // Amounts are searchable as printed ("1.150,00") and as typed without dots ("1150,00").
    const amounts = [total.netto, total.brutto].map((value) => formatAmount(Math.abs(value)))
    const haystack = [
      buchung.belegnummer,
      partnerName,
      ...buchung.positionen.map((position) => position.bezeichnung),
      ...namen,
      buchung.begruendung ?? '',
      ...amounts,
      ...amounts.map((amount) => amount.replace(/\./g, '')),
    ]
      .join('\n')
      .toLocaleLowerCase(locale)

    return {
      buchung,
      positionen: buchung.positionen,
      partnerName,
      kategorien: namen,
      betraege: signedBetraege(buchung.art, buchung.positionen),
      storno: stornoZu(buchung, buchungen),
      original: buchung.stornoVonId ? byId.get(buchung.stornoVonId) : undefined,
      haystack,
    }
  })
}

export type FilterKey = keyof BuchungenSuche

export interface FilterContext {
  /** The chosen quarter of the year, resolved from the address; none for the whole year. */
  zeitraum: Meldezeitraum | undefined
  /** Kategorie names by ID, for rows narrowed to one Kategorie. */
  kategorieNamen: ReadonlyMap<string, string>
}

/**
 * The rows that pass every filter except `except` (used to count what another choice would
 * show). With a Kategorie, a row keeps only the positions of that Kategorie and sums those.
 */
export function filterRows(rows: readonly BuchungRow[], filter: BuchungenSuche, context: FilterContext, except?: FilterKey): BuchungRow[] {
  const { zeitraum } = context
  const applies = (key: FilterKey) => key !== except
  const needle = applies('suche') ? (filter.suche ?? '').trim().toLocaleLowerCase(locale) : ''

  return rows.flatMap((row) => {
    const { buchung } = row
    if (applies('zeitraum') && zeitraum && !inZeitraum(stichtag(buchung), zeitraum.von, zeitraum.bis)) return []
    if (applies('art') && filter.art && buchung.art !== filter.art) return []
    if (applies('status') && filter.status && buchung.status !== filter.status) return []
    if (applies('partner') && filter.partner && buchung.partnerId !== filter.partner) return []
    if (applies('ohneBeleg') && filter.ohneBeleg && !fehltBeleg(buchung)) return []
    if (needle && !row.haystack.includes(needle)) return []

    if (applies('kategorie') && filter.kategorie) {
      const positionen = buchung.positionen.filter((position) => position.kategorieId === filter.kategorie)
      if (positionen.length === 0) return []
      if (positionen.length === buchung.positionen.length) return [row]
      return [{ ...row, positionen, kategorien: kategorieNamen(positionen, context.kategorieNamen), betraege: signedBetraege(buchung.art, positionen) }]
    }
    return [row]
  })
}

export type SortKey = 'datum' | 'belegnummer' | 'netto' | 'ust' | 'brutto'

export interface Sort {
  key: SortKey
  descending: boolean
}

export const defaultSort: Sort = { key: 'datum', descending: false }

const collator = new Intl.Collator(locale, { numeric: true, sensitivity: 'base' })

function byDatum(a: BuchungRow, b: BuchungRow): number {
  return stichtag(a.buchung).localeCompare(stichtag(b.buchung)) || collator.compare(a.buchung.belegnummer, b.buchung.belegnummer)
}

/**
 * A sorted copy. Amounts sort by size without sign, so that income and expenses of the same
 * size stand together. Equal values keep date order, so that a Storno stays after its original.
 */
export function sortRows(rows: readonly BuchungRow[], sort: Sort): BuchungRow[] {
  const compare = (a: BuchungRow, b: BuchungRow): number => {
    switch (sort.key) {
      case 'datum':
        return byDatum(a, b)
      case 'belegnummer':
        return collator.compare(a.buchung.belegnummer, b.buchung.belegnummer)
      case 'netto':
      case 'ust':
      case 'brutto':
        // By size, whether income or expense: when checking, one looks for the large amounts.
        return Math.abs(a.betraege[sort.key]) - Math.abs(b.betraege[sort.key])
    }
  }
  const direction = sort.descending ? -1 : 1
  return [...rows].sort((a, b) => direction * compare(a, b) || byDatum(a, b))
}

const sortNames: Record<SortKey, string> = { datum: 'Datum', belegnummer: 'Beleg-Nr.', netto: 'Netto', ust: 'USt', brutto: 'Brutto' }

/** „größte zuerst“, „älteste zuerst“: the direction in the words of the column. */
export function sortDirectionLabel(sort: Sort): string {
  switch (sort.key) {
    case 'datum':
      return sort.descending ? 'neueste zuerst' : 'älteste zuerst'
    case 'belegnummer':
      return sort.descending ? 'absteigend' : 'aufsteigend'
    default:
      return sort.descending ? 'größte zuerst' : 'kleinste zuerst'
  }
}

/** „nach Brutto, größte zuerst“. */
export function sortLabel(sort: Sort): string {
  return `nach ${sortNames[sort.key]}, ${sortDirectionLabel(sort)}`
}

/** „1 Buchung“, „2 Buchungen“. */
export function anzahlBuchungen(count: number): string {
  return count === 1 ? '1 Buchung' : `${count} Buchungen`
}
