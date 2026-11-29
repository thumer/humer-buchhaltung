import { formatAmount } from '../../../ui/format.ts'
import { fehltBeleg, inZeitraum, stichtag, summeBuchung, type Betraege } from '../../calc.ts'
import type { Buchung, BuchungArt, Meldezeitraum, Position, PrototypStammdaten } from '../../model.ts'
import type { TableSort } from '../../../ui/Table.tsx'
import { sortierungen, type BuchungenSuche, type Sortierung } from '../../search.ts'

// What the Buchungsliste shows: one row per Buchung, filtered in the browser; the table sorts.
// Sums are not made here; the page builds them with calc.einzelposten from exactly the rows shown.

const locale = 'de-AT'

/**
 * Expenses count negative in this list, so that a column sum is income minus expenses and the
 * sign tells income and expense apart without colour. A Storno of an expense turns positive.
 */
export function signed(art: BuchungArt, value: number): number {
  return art === 'Ausgabe' && value !== 0 ? -value : value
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
  /** Lower-case text the free search looks in. */
  haystack: string
}

function signedBetraege(art: BuchungArt, positionen: readonly Position[]): Betraege {
  const sum = summeBuchung({ positionen })
  return { netto: signed(art, sum.netto), ust: signed(art, sum.ust), brutto: signed(art, sum.brutto) }
}

function kategorieNamen(positionen: readonly Position[], namen: ReadonlyMap<string, string>): string[] {
  return [...new Set(positionen.map((position) => namen.get(position.kategorieId) ?? 'Ohne Kategorie'))]
}

/** One row per Buchung of the year, with the names the list shows and searches. */
export function buildRows(buchungen: readonly Buchung[], stammdaten: PrototypStammdaten): BuchungRow[] {
  const partnerNamen = new Map(stammdaten.partner.map((partner) => [partner.id, partner.name]))
  const kategorien = new Map(stammdaten.kategorien.map((kategorie) => [kategorie.id, kategorie.name]))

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

/** The usual order of the list: by date, oldest first, as the store hands the rows out. */
export const nachDatum: TableSort = { key: 'datum', descending: false }

/** The order kept in the address ("brutto-ab") as the table takes it; left out means by date. */
export function sortAus(sortierung: Sortierung | undefined): TableSort {
  if (!sortierung) return nachDatum
  const [key = 'datum', richtung] = sortierung.split('-')
  return { key, descending: richtung === 'ab' }
}

/** The other way round; the usual order is left out of the address. */
export function sortierungAus(sort: TableSort): Sortierung | undefined {
  const sortierung = `${sort.key}-${sort.descending ? 'ab' : 'auf'}`
  return sortierung === 'datum-auf' ? undefined : sortierungen.find((entry) => entry === sortierung)
}

const collator = new Intl.Collator(locale, { numeric: true, sensitivity: 'base' })

/** By date, and on one day by Beleg-Nr., so that a Storno stays after its original. */
export function nachStichtag(a: BuchungRow, b: BuchungRow): number {
  return stichtag(a.buchung).localeCompare(stichtag(b.buchung)) || collator.compare(a.buchung.belegnummer, b.buchung.belegnummer)
}

/** By size, whether income or expense: when checking, one looks for the large amounts. */
export function nachBetrag(key: keyof Betraege): (a: BuchungRow, b: BuchungRow) => number {
  return (a, b) => Math.abs(a.betraege[key]) - Math.abs(b.betraege[key])
}
