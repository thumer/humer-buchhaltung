import type { Buchung, Einzelposten, IsoDate, Meldezeitraum } from './model.ts'

// Small helpers the work screens share: adding up amounts the server sent, dates and periods for
// filters. No tax is calculated here; that is the Fachkern's job (AGENTS.md: "Steuerbeträge rechnet
// der Fachkern"), and the screens show what the API answers.
//
// Money: euros with two decimals come in and go out (as the API sends them); in between
// everything is whole cents, so that sums carry no binary rest (AGENTS.md "Geld und Rundung").

// --- Money --------------------------------------------------------------------------------------

/** Commercial rounding: half away from zero, also for the negative amounts of a Storno. */
function roundHalfAwayFromZero(value: number): number {
  return Math.sign(value) * Math.round(Math.abs(value))
}

/** 12.34 → 1234. Removes the binary rest a euro amount may carry. */
export function toCents(euro: number): number {
  return roundHalfAwayFromZero(euro * 100)
}

function toEuro(cents: number): number {
  return cents / 100
}

/** Sum of euro amounts, added as cents. */
export function sumEuro(values: readonly number[]): number {
  return toEuro(values.reduce((total, value) => total + toCents(value), 0))
}

export interface Betraege {
  netto: number
  ust: number
  brutto: number
}

/** Sums of all positions of a Buchung, booked or only entered, added as cents. */
export function summeBuchung(buchung: { positionen: readonly Betraege[] }): Betraege {
  const positionen = buchung.positionen
  return {
    netto: sumEuro(positionen.map((entry) => entry.netto)),
    ust: sumEuro(positionen.map((entry) => entry.ust)),
    brutto: sumEuro(positionen.map((entry) => entry.brutto)),
  }
}

/** Whether a Buchung still lacks its Beleg. A Storno needs none: it refers to the original's. */
export function fehltBeleg(buchung: Pick<Buchung, 'belegId' | 'stornoVonId'>): boolean {
  return !buchung.belegId && !buchung.stornoVonId
}

/** The day of the service, otherwise the date of the Beleg. */
export function stichtag(buchung: Pick<Buchung, 'leistungsdatum' | 'belegdatum'>): IsoDate {
  return buchung.leistungsdatum ?? buchung.belegdatum
}

export function summeEinzelposten(posten: readonly Einzelposten[]): number {
  return sumEuro(posten.map((entry) => entry.betrag))
}

// --- Periods ------------------------------------------------------------------------------------

/** 15th of the second month after the end of the period: Q1 → 15.05., Q4 → 15.02. of the next year. */
export function uvaFaelligkeit(bis: IsoDate): IsoDate {
  const [year, month] = parts(bis)
  const due = new Date(Date.UTC(year, month - 1 + 2, 15))
  return due.toISOString().slice(0, 10)
}

function quartalVon(date: IsoDate): 1 | 2 | 3 | 4 {
  return (Math.floor((parts(date)[1] - 1) / 3) + 1) as 1 | 2 | 3 | 4
}

export function meldezeitraumIdVon(date: IsoDate): string {
  return `${jahrVon(date)}-Q${quartalVon(date)}`
}

/** The four quarters of a year, before anything was reported. */
export function meldezeitraeumeDesJahres(jahr: number): Meldezeitraum[] {
  return ([1, 2, 3, 4] as const).map((quartal) => {
    const von = isoDay(jahr, quartal * 3 - 2, 1)
    const bis = lastDayOfMonth(jahr, quartal * 3)
    return { id: `${jahr}-Q${quartal}`, jahr, quartal, bezeichnung: `${quartal}. Quartal ${jahr}`, von, bis, status: 'Offen', faelligAm: uvaFaelligkeit(bis) }
  })
}

// --- Dates --------------------------------------------------------------------------------------

export function jahrVon(date: IsoDate): number {
  return parts(date)[0]
}

export function inZeitraum(date: IsoDate, von: IsoDate, bis: IsoDate): boolean {
  return date >= von && date <= bis
}

function parts(date: IsoDate): [number, number, number] {
  const [year = NaN, month = NaN, day = NaN] = date.split('-').map(Number)
  return [year, month, day]
}

function isoDay(year: number, month: number, day: number): IsoDate {
  return `${year}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`
}

function lastDayOfMonth(year: number, month: number): IsoDate {
  return isoDay(year, month, new Date(Date.UTC(year, month, 0)).getUTCDate())
}
