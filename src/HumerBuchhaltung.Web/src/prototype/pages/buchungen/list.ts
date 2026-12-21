import type { BuchungBankzeile, BuchungView, DoppeltesPaar, GeschaeftsfallStaerke } from '../../../api/buchungen.ts'
import { formatAmount } from '../../../ui/format.ts'
import { fehltBeleg, inZeitraum, summeBuchung, type Betraege } from '../../calc.ts'
import type { BuchungArt, Einzelposten, IsoDate, Meldezeitraum, Position } from '../../model.ts'
import type { TableSort } from '../../../ui/Table.tsx'
import { zuBuchung, type EchteBuchung } from '../../buchung/echteDaten.ts'
import { buchungHerkunft } from '../../buchung/herkunftTexte.ts'
import { sortierungen, type BuchungenSuche, type Sortierung } from '../../search.ts'

// What the Buchungsliste shows: one row per Buchung of the server, filtered in the browser; the
// table sorts. The day of a row is the server's Stichtag (the rule set decides the period).
// Sums are plain display sums of exactly the rows shown, made of their Einzelposten in whole
// cents; nothing tax-relevant is calculated here – the UVA figures come from the server.

const locale = 'de-AT'

/**
 * Expenses count negative in this list, so that a column sum is income minus expenses and the
 * sign tells income and expense apart without colour. A Storno of an expense turns positive.
 */
export function signed(art: BuchungArt, value: number): number {
  return art === 'Ausgabe' && value !== 0 ? -value : value
}

export interface BuchungRow {
  buchung: EchteBuchung
  /** The bank lines that pay the Buchung, oldest first; empty when none. */
  bankzeilen: readonly BuchungBankzeile[]
  /** Where it came from in a few words („aus Beleg“); none for an origin without words yet. */
  herkunft: string | undefined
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

/** A Buchung and its Storno cancel each other: neither waits for a payment or a bank line. */
function imStornoPaar(buchung: EchteBuchung): boolean {
  return Boolean(buchung.stornoVonId || buchung.storniertDurch)
}

/** Not paid yet. An Entnahme moves no money and is never „unbezahlt“. */
export function istUnbezahlt(row: Pick<BuchungRow, 'buchung'>): boolean {
  const { buchung } = row
  return !buchung.zahlungsdatum && buchung.zahlungsweg !== 'Entnahme' && !imStornoPaar(buchung)
}

/** Paid by bank as typed, but no bank line proves it yet. */
export function fehltBankzeile(row: Pick<BuchungRow, 'buchung' | 'bankzeilen'>): boolean {
  const { buchung } = row
  return Boolean(buchung.zahlungsdatum) && buchung.zahlungsweg === 'Bank' && row.bankzeilen.length === 0 && !imStornoPaar(buchung)
}

/**
 * Where a row counts when its Belegdatum lies in another period, in a few words from the server's data: „zählt im 1. Quartal
 * 2027“, without UVA „zählt im Jahr 2027“. None while the Belegdatum lies where it counts (`zaehlt.belegdatumWoanders`).
 */
export function zaehltWoanders(buchung: Pick<EchteBuchung, 'zaehlt'>): string | undefined {
  const zaehlt = buchung.zaehlt
  if (!zaehlt?.belegdatumWoanders) return undefined
  if (zaehlt.uvaBezeichnung) return `zählt im ${zaehlt.uvaBezeichnung}`
  return zaehlt.eaJahr !== null ? `zählt im Jahr ${zaehlt.eaJahr}` : undefined
}

/** What the list says about the Privatanteil: „40 % privat“, or just „Privatanteil“ when the positions differ. */
export function privatanteilText(positionen: readonly Pick<Position, 'privatanteilProzent'>[]): string | undefined {
  const prozente = new Set(positionen.map((position) => position.privatanteilProzent ?? 0))
  if (![...prozente].some((prozent) => prozent > 0)) return undefined
  const [einziger] = prozente
  return prozente.size === 1 && einziger !== undefined ? `${einziger.toLocaleString(locale)} % privat` : 'Privatanteil'
}

function herkunftKurz(herkunft: string): string | undefined {
  return Object.hasOwn(buchungHerkunft, herkunft) ? buchungHerkunft[herkunft as keyof typeof buchungHerkunft].kurz : undefined
}

function signedBetraege(art: BuchungArt, positionen: readonly Position[]): Betraege {
  const sum = summeBuchung({ positionen })
  return { netto: signed(art, sum.netto), ust: signed(art, sum.ust), brutto: signed(art, sum.brutto) }
}

function kategorieNamen(buchung: EchteBuchung, positionen: readonly Position[]): string[] {
  return [...new Set(positionen.map((position) => buchung.kategorieNamen[position.kategorieId] || 'Ohne Kategorie'))]
}

/** One row per Buchung of the year, with the names the list shows and searches. */
export function buildRows(views: readonly BuchungView[]): BuchungRow[] {
  return views.map((view): BuchungRow => {
    const buchung = zuBuchung(view)
    const partnerName = buchung.partnerName || 'Unbekannter Partner'
    const namen = kategorieNamen(buchung, buchung.positionen)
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
      bankzeilen: view.bankzeilen,
      herkunft: herkunftKurz(view.herkunft),
      positionen: buchung.positionen,
      partnerName,
      kategorien: namen,
      betraege: signedBetraege(buchung.art, buchung.positionen),
      haystack,
    }
  })
}

/**
 * A row that may count the same business case as another one, as the server found the pair (docs/DOPPELTE.md). The mark
 * leads to the pair on the page „Mögliche Doppelte“, found there by the Buchung that stays.
 */
export interface DoppeltHinweis {
  /** The Buchung the server recommends to keep: the address of the pair (`?paar=`). */
  paar: string
  /** The other Buchung of the pair, named in the hint. */
  andere: { belegnummer: string; belegdatum: IsoDate }
  staerke: GeschaeftsfallStaerke
}

/** The hint for both Buchungen of every pair of the server. */
export function doppeltHinweise(paare: readonly DoppeltesPaar[]): Map<string, DoppeltHinweis> {
  const hinweise = new Map<string, DoppeltHinweis>()
  for (const { bleibt, entfaellt, staerke } of paare) {
    hinweise.set(bleibt.id, { paar: bleibt.id, andere: entfaellt, staerke })
    hinweise.set(entfaellt.id, { paar: bleibt.id, andere: bleibt, staerke })
  }
  return hinweise
}

export type FilterKey = keyof BuchungenSuche

export interface FilterContext {
  /** The chosen quarter of the year, resolved from the address; none for the whole year. */
  zeitraum: Meldezeitraum | undefined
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
    // The period a Buchung counts in: a caught-up Ausgabe counts in the later period, not under its own date.
    if (applies('zeitraum') && zeitraum && !inZeitraum(buchung.periodenTag, zeitraum.von, zeitraum.bis)) return []
    if (applies('art') && filter.art && buchung.art !== filter.art) return []
    if (applies('status') && filter.status && buchung.status !== filter.status) return []
    if (applies('partner') && filter.partner && buchung.partnerId !== filter.partner) return []
    if (applies('ohneBeleg') && filter.ohneBeleg && !fehltBeleg(buchung)) return []
    if (applies('unbezahlt') && filter.unbezahlt && !istUnbezahlt(row)) return []
    if (applies('ohneBankzeile') && filter.ohneBankzeile && !fehltBankzeile(row)) return []
    if (needle && !row.haystack.includes(needle)) return []

    if (applies('kategorie') && filter.kategorie) {
      const positionen = buchung.positionen.filter((position) => position.kategorieId === filter.kategorie)
      if (positionen.length === 0) return []
      if (positionen.length === buchung.positionen.length) return [row]
      return [{ ...row, positionen, kategorien: kategorieNamen(buchung, positionen), betraege: signedBetraege(buchung.art, positionen) }]
    }
    return [row]
  })
}

/**
 * The items behind a sum of the list: `betragVon` says what a shown position adds, or undefined
 * when it does not belong to that sum. The sum shown is the sum of exactly these items.
 */
export function postenDerZeilen(rows: readonly BuchungRow[], betragVon: (buchung: EchteBuchung, position: Position) => number | undefined): Einzelposten[] {
  return rows
    .flatMap((row) =>
      row.positionen.flatMap((position) => {
        const betrag = betragVon(row.buchung, position)
        return betrag === undefined
          ? []
          : [
              {
                buchungId: row.buchung.id,
                positionId: position.id,
                datum: row.buchung.stichtag,
                belegnummer: row.buchung.belegnummer,
                partnerName: row.partnerName,
                bezeichnung: position.bezeichnung,
                betrag,
              },
            ]
      }),
    )
    .sort((a, b) => a.datum.localeCompare(b.datum) || collator.compare(a.belegnummer, b.belegnummer))
}

/** The usual order of the list: by date, oldest first, as the server hands the rows out. */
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
  return (
    a.buchung.stichtag.localeCompare(b.buchung.stichtag) ||
    collator.compare(a.buchung.belegnummer, b.buchung.belegnummer) ||
    Number(Boolean(a.buchung.stornoVonId)) - Number(Boolean(b.buchung.stornoVonId))
  )
}

/** By size, whether income or expense: when checking, one looks for the large amounts. */
export function nachBetrag(key: keyof Betraege): (a: BuchungRow, b: BuchungRow) => number {
  return (a, b) => Math.abs(a.betraege[key]) - Math.abs(b.betraege[key])
}
