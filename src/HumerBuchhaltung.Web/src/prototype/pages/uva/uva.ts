import { formatAmount, formatDate } from '../../../ui/format.ts'
import { inZeitraum, offeneVorgaenge, stichtag, tageBis } from '../../calc.ts'
import type { Beleg, Eingangsvorgang, Einzelposten, IsoDate, Meldezeitraum, UvaKennzahl } from '../../model.ts'

// Small rules of the UVA screen. None of them calculates a figure: every amount comes from
// uvaQuery (calc.uvaAuswertung); here it is only chosen, compared with zero or formatted.

/** Where a period stands in time: not begun, running (today falls into it) or over. */
export type Lage = 'kommend' | 'laufend' | 'abgeschlossen'

export function lageVon(zeitraum: Meldezeitraum, heute: IsoDate): Lage {
  if (heute < zeitraum.von) return 'kommend'
  if (heute <= zeitraum.bis) return 'laufend'
  return 'abgeschlossen'
}

/**
 * The period shown when the address names none: the oldest one that has begun and is not yet
 * reported (an overdue one before the running one), otherwise the latest that has begun. On
 * 29.11.2026, with Q1 to Q3 reported, that is the running Q4: the next UVA to be done.
 */
export function standardZeitraum(zeitraeume: readonly Meldezeitraum[], heute: IsoDate): Meldezeitraum | undefined {
  const begonnen = zeitraeume.filter((zeitraum) => zeitraum.von <= heute)
  return begonnen.find((zeitraum) => zeitraum.status === 'Offen') ?? begonnen.at(-1) ?? zeitraeume[0]
}

/** Open Eingangsvorgänge whose date falls into the period: they do not count yet. */
export function vorgaengeImZeitraum(eingang: readonly Eingangsvorgang[], zeitraum: Meldezeitraum): Eingangsvorgang[] {
  return offeneVorgaenge(eingang).filter((vorgang) => inZeitraum(stichtag(vorgang.vorschlag), zeitraum.von, zeitraum.bis))
}

/** Belege waiting for the Belegprüfung whose date falls into the period: they do not count yet. */
export function belegeImZeitraum(belege: readonly Beleg[], zeitraum: Meldezeitraum): Beleg[] {
  return belege.filter((beleg) => {
    const datum = beleg.vorschlag ? stichtag(beleg.vorschlag) : (beleg.leistungsdatum ?? beleg.datum)
    return inZeitraum(datum, zeitraum.von, zeitraum.bis)
  })
}

export function postenImZeitraum(posten: readonly Einzelposten[], zeitraum: Meldezeitraum): Einzelposten[] {
  return posten.filter((entry) => inZeitraum(entry.datum, zeitraum.von, zeitraum.bis))
}

/**
 * Whether a figure is typed into FinanzOnline. Empty fields stay empty on the form, so a zero
 * is not typed; only 095, the result, is always filled in.
 */
export function zumEintragen(kennzahl: UvaKennzahl): boolean {
  return kennzahl.nummer === '095' || kennzahl.betrag !== 0 || (kennzahl.steuer ?? 0) !== 0
}

/**
 * Identifies what was ticked as typed. The amounts are part of it: should a figure change
 * after it was ticked, the tick no longer applies and the row has to be typed again.
 */
export function eintragKey(kennzahl: UvaKennzahl): string {
  return `${kennzahl.nummer}|${kennzahl.betrag}|${kennzahl.steuer ?? ''}`
}

/** The amount as it is pasted into a FinanzOnline field: "-1234,56", without thousands dots. */
export function fuerFinanzOnline(betrag: number): string {
  return formatAmount(betrag).replaceAll('.', '').replace('−', '-')
}

/**
 * Puts text on the clipboard. Where the browser refuses the clipboard interface (an embedded
 * window, missing permission), the older way over a selected text field is tried; the focus
 * goes back where it was. Returns whether it worked.
 */
export async function inZwischenablage(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text)
    return true
  } catch {
    const fokus = document.activeElement instanceof HTMLElement ? document.activeElement : null
    const feld = document.createElement('textarea')
    feld.value = text
    feld.setAttribute('readonly', '')
    feld.style.position = 'fixed'
    feld.style.opacity = '0'
    document.body.append(feld)
    feld.select()
    try {
      return document.execCommand('copy')
    } catch {
      return false
    } finally {
      feld.remove()
      fokus?.focus()
    }
  }
}

/** "fällig am 15.02.2027 · noch 78 Tage"; `warnen` when the day is today or has passed. */
export function faelligkeit(zeitraum: Meldezeitraum, heute: IsoDate): { text: string; warnen: boolean } {
  const tage = tageBis(zeitraum.faelligAm, heute)
  const am = `fällig am ${formatDate(zeitraum.faelligAm)}`
  if (tage > 1) return { text: `${am} · noch ${tage} Tage`, warnen: false }
  if (tage === 1) return { text: `${am} · morgen`, warnen: true }
  if (tage === 0) return { text: `${am} · heute`, warnen: true }
  return { text: `${am} · seit ${tage === -1 ? 'gestern' : `${-tage} Tagen`} überfällig`, warnen: true }
}

/** "1 Vorgang", "6 Vorgänge". */
export function anzahl(count: number, singular: string, plural: string): string {
  return `${count} ${count === 1 ? singular : plural}`
}
