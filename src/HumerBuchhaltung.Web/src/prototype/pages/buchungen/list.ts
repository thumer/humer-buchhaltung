import type { BuchungBankzeile, BuchungView } from '../../../api/buchungen.ts'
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

/** Another row of the list, named where it matters: „wie RE-2026-0231 vom 24.09.2026“. */
export interface ZeilenVerweis {
  id: string
  belegnummer: string
  datum: IsoDate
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
  /** Other rows of the year that may be the same business case entered twice (`moeglichesDoppel`). */
  doppelt: ZeilenVerweis[]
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
  const rows = views.map((view): BuchungRow => {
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
      doppelt: [],
      haystack,
    }
  })

  const doppelt = moeglicheDoppel(rows.map(doppelKandidat))
  return rows.map((row) => {
    const andere = doppelt.get(row.buchung.id)
    return andere ? { ...row, doppelt: andere } : row
  })
}

// --- Possible duplicates ------------------------------------------------------------------------
// A hint in the browser, built only from what the server sent, until a check on the server
// replaces it: the same business case entered twice, once from the bank (paid, but no Beleg) and
// once from the Beleg (no bank line). Nothing is decided here; a person looks at the pair.

/** What the comparison looks at, as plain values (also easy to try out with invented rows). */
export interface DoppelKandidat {
  id: string
  art: BuchungArt
  partnerId: string
  belegnummer: string
  /** The day the list shows. */
  datum: IsoDate
  /** Gross amount of the whole Buchung; the sign does not matter. */
  brutto: number
  ohneBeleg: boolean
  ohneBankzeile: boolean
  /** Part of a Storno pair: original and Storno look alike on purpose and are never a duplicate. */
  storno: boolean
  /** Belegdatum, Zahlungsdatum and the days of the bank lines. */
  tage: readonly IsoDate[]
}

/** At most this many days between the two cases: a monthly or quarterly repeat is not a duplicate. */
const doppelTage = 45

/** „RE 0042“ and „RE0042“, „000815“ and „815“ are the same number; letters in any case. */
function belegnummerVergleich(value: string): string {
  return value.replace(/\s+/g, '').replace(/^0+/, '').toLocaleLowerCase(locale)
}

function tageAbstand(a: IsoDate, b: IsoDate): number {
  return Math.abs(Date.parse(a) - Date.parse(b)) / 86_400_000
}

/**
 * Whether two rows may be the same business case entered twice: same Art, the same gross amount
 * (sign aside), the same partner or the same Belegnummer (without blanks and leading zeros), dates
 * not more than `doppelTage` apart, and one lacks a Beleg while the other lacks a bank line.
 * Replaced later by a check on the server.
 */
export function moeglichesDoppel(a: DoppelKandidat, b: DoppelKandidat): boolean {
  if (a.id === b.id || a.art !== b.art || a.storno || b.storno) return false
  if (Math.round(Math.abs(a.brutto) * 100) !== Math.round(Math.abs(b.brutto) * 100)) return false
  const nummerA = belegnummerVergleich(a.belegnummer)
  const gleicheNummer = nummerA !== '' && nummerA === belegnummerVergleich(b.belegnummer)
  if (a.partnerId !== b.partnerId && !gleicheNummer) return false
  if (!a.tage.some((tagA) => b.tage.some((tagB) => tageAbstand(tagA, tagB) <= doppelTage))) return false
  return (a.ohneBeleg && b.ohneBankzeile) || (b.ohneBeleg && a.ohneBankzeile)
}

export function doppelKandidat(row: Pick<BuchungRow, 'buchung' | 'bankzeilen'>): DoppelKandidat {
  const { buchung } = row
  return {
    id: buchung.id,
    art: buchung.art,
    partnerId: buchung.partnerId,
    belegnummer: buchung.belegnummer,
    datum: buchung.stichtag,
    brutto: summeBuchung(buchung).brutto,
    ohneBeleg: fehltBeleg(buchung),
    ohneBankzeile: row.bankzeilen.length === 0,
    storno: imStornoPaar(buchung),
    tage: [buchung.belegdatum, buchung.zahlungsdatum, ...row.bankzeilen.map((zeile) => zeile.buchungsdatum)].filter((tag) => tag !== undefined),
  }
}

/** For every row that may be doubled, the other rows of the year it may double, nearest first. */
export function moeglicheDoppel(kandidaten: readonly DoppelKandidat[]): Map<string, ZeilenVerweis[]> {
  // Only rows with the same amount can match: compare within those groups.
  const nachBetrag = new Map<number, DoppelKandidat[]>()
  for (const kandidat of kandidaten) {
    const cents = Math.round(Math.abs(kandidat.brutto) * 100)
    nachBetrag.set(cents, [...(nachBetrag.get(cents) ?? []), kandidat])
  }
  const result = new Map<string, ZeilenVerweis[]>()
  for (const gruppe of nachBetrag.values()) {
    if (gruppe.length < 2) continue
    for (const a of gruppe) {
      const andere = gruppe
        .filter((b) => moeglichesDoppel(a, b))
        .sort((x, y) => tageAbstand(a.datum, x.datum) - tageAbstand(a.datum, y.datum))
        .map((b) => ({ id: b.id, belegnummer: b.belegnummer, datum: b.datum }))
      if (andere.length > 0) result.set(a.id, andere)
    }
  }
  return result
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
    if (applies('doppelt') && filter.doppelt && buchung.id !== filter.doppelt && !row.doppelt.some((other) => other.id === filter.doppelt)) return []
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
