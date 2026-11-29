import { afaImJahr, jahrVon, sumEuro, type AfaZeile } from '../../calc.ts'
import type { WirtschaftsgutMitPlan } from '../../model.ts'

// The asset register of one year, derived from the plans calc.afaPlan made: which Wirtschaftsgüter
// belong on the sheet of the year, where each stands, and the sums of the foot. Every amount comes
// from calc.ts (afaImJahr, sumEuro); nothing here does arithmetic on money of its own.

/** Where a Wirtschaftsgut stands in the chosen year. */
export type Verlauf = 'laufend' | 'endet' | 'abgeschrieben'

export interface RegisterZeile extends AfaZeile {
  wirtschaftsgut: WirtschaftsgutMitPlan
  /** Year of the first depreciation: the year it was put into operation. */
  startJahr: number
  /** Year of the last depreciation, after which the book value is zero. */
  endJahr: number
  verlauf: Verlauf
}

export function startJahrVon(wirtschaftsgut: WirtschaftsgutMitPlan): number {
  return jahrVon(wirtschaftsgut.inbetriebnahme)
}

export function endJahrVon(wirtschaftsgut: WirtschaftsgutMitPlan): number {
  return wirtschaftsgut.plan.at(-1)?.jahr ?? startJahrVon(wirtschaftsgut)
}

/**
 * Whether the first year counts only half (Halbjahresregel). Read from the plan calc.afaPlan made:
 * it runs one year longer than the useful life exactly then, so the rule lives in one place only.
 */
export function halbesErstesJahr(wirtschaftsgut: WirtschaftsgutMitPlan): boolean {
  return wirtschaftsgut.plan.length > wirtschaftsgut.nutzungsdauerJahre
}

export function verlaufIm(wirtschaftsgut: WirtschaftsgutMitPlan, jahr: number): Verlauf {
  const ende = endJahrVon(wirtschaftsgut)
  return jahr > ende ? 'abgeschrieben' : jahr === ende ? 'endet' : 'laufend'
}

/**
 * The lines of the sheet for `jahr`: every Wirtschaftsgut in operation by then, also the fully
 * depreciated ones. Those still depreciating first, in the order they were put into operation.
 */
export function registerFuer(wirtschaftsgueter: readonly WirtschaftsgutMitPlan[], jahr: number): RegisterZeile[] {
  return wirtschaftsgueter
    .filter((wirtschaftsgut) => startJahrVon(wirtschaftsgut) <= jahr)
    .map((wirtschaftsgut) => ({
      ...afaImJahr(wirtschaftsgut, wirtschaftsgut.plan, jahr),
      wirtschaftsgut,
      startJahr: startJahrVon(wirtschaftsgut),
      endJahr: endJahrVon(wirtschaftsgut),
      verlauf: verlaufIm(wirtschaftsgut, jahr),
    }))
    .sort(
      (a, b) =>
        Number(a.verlauf === 'abgeschrieben') - Number(b.verlauf === 'abgeschrieben') ||
        a.wirtschaftsgut.inbetriebnahme.localeCompare(b.wirtschaftsgut.inbetriebnahme) ||
        a.wirtschaftsgut.bezeichnung.localeCompare(b.wirtschaftsgut.bezeichnung, 'de-AT'),
    )
}

export interface RegisterSummen {
  anschaffungskosten: number
  buchwertBeginn: number
  zugang: number
  afa: number
  buchwertEnde: number
}

export function summenVon(zeilen: readonly RegisterZeile[]): RegisterSummen {
  return {
    anschaffungskosten: sumEuro(zeilen.map((zeile) => zeile.wirtschaftsgut.anschaffungskosten)),
    buchwertBeginn: sumEuro(zeilen.map((zeile) => zeile.buchwertBeginn)),
    zugang: sumEuro(zeilen.map((zeile) => zeile.zugang)),
    afa: sumEuro(zeilen.map((zeile) => zeile.afa)),
    buchwertEnde: sumEuro(zeilen.map((zeile) => zeile.buchwertEnde)),
  }
}

/** Wirtschaftsgüter whose depreciation ends in `jahr` or the year after: what changes soon. */
export function endetBald(zeilen: readonly RegisterZeile[], jahr: number): RegisterZeile[] {
  return zeilen.filter((zeile) => zeile.endJahr === jahr || zeile.endJahr === jahr + 1)
}
