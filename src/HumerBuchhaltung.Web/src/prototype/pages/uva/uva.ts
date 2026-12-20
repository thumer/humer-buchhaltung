import type { UvaBuchungAbweichung, UvaErgebnis, UvaKennzahl, UvaPosten, UvaZeitraum } from '../../../api/uva.ts'
import { formatAmount, formatDate, formatEuro } from '../../../ui/format.ts'
import type { Einzelposten } from '../../model.ts'

// Small rules of the UVA screen. None of them calculates a figure: every amount comes from the
// server's rule set; here it is only chosen, compared with zero or formatted.

/**
 * The period shown when the address names none: the oldest one that has begun and is not yet
 * reported (an overdue one before the running one), otherwise the latest that has begun. With
 * Q1 to Q3 reported, on 30.11.2026 that is the running Q4: the next UVA to be done.
 */
export function standardZeitraum(zeitraeume: readonly UvaZeitraum[]): UvaZeitraum | undefined {
  const begonnen = zeitraeume.filter((zeitraum) => zeitraum.lage !== 'Kommend')
  // A period before the books of the application was filed outside; it is never the next one to do.
  return begonnen.find((zeitraum) => zeitraum.status === 'Offen' && !zeitraum.vorDerAnwendung) ?? begonnen.at(-1) ?? zeitraeume[0]
}

/** "Q3" or "Jul": the short label of a period in the row of periods on a phone. */
export function kurzLabel(zeitraum: UvaZeitraum): string {
  return zeitraum.art === 'Quartal' ? `Q${zeitraum.nummer}` : zeitraum.bezeichnung.slice(0, 3)
}

/** "3. Quartal" or "Juli": the label in the row of periods. */
export function langLabel(zeitraum: UvaZeitraum): string {
  return zeitraum.art === 'Quartal' ? `${zeitraum.nummer}. Quartal` : zeitraum.bezeichnung.replace(/ \d{4}$/, '')
}

/** "Quartal" or "Monat", for sentences about the chosen period. */
export function zeitraumWort(zeitraum: UvaZeitraum): string {
  return zeitraum.art === 'Quartal' ? 'Quartal' : 'Monat'
}

/** The items of the server in the shape the item dialog shows; choosing one opens its Buchung. */
export function alsEinzelposten(posten: readonly UvaPosten[]): Einzelposten[] {
  return posten.map((entry) => ({
    buchungId: entry.buchungId,
    positionId: String(entry.positionNr),
    datum: entry.datum,
    belegnummer: entry.belegnummer,
    partnerName: entry.partnerName,
    // Only older data: an Ausgabe caught up under the former rule keeps its own date and says where it comes from.
    bezeichnung: entry.nachgeholtAus ? `${entry.bezeichnung} · nachgeholt aus ${entry.nachgeholtAus}` : entry.bezeichnung,
    betrag: entry.betrag,
  }))
}

/** How many Buchungen the items belong to: several positions of one Buchung count once. */
export function anzahlBuchungen(posten: readonly UvaPosten[]): number {
  return new Set(posten.map((entry) => entry.buchungId)).size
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

/** „Guthaben 101,00 €“, „Zahllast 52,00 €“ or „nichts zu zahlen“. */
export function ergebnisText(ergebnis: UvaErgebnis): string {
  return ergebnis.betrag === 0 ? 'nichts zu zahlen' : `${ergebnis.art} ${formatEuro(ergebnis.betrag)}`
}

/**
 * Which way a difference of Kennzahl 095 goes, in words: „2,40 € zugunsten der Firma“. The difference is the server's,
 * by the books minus as reported (positive: more to pay or less credit); here it is only compared with zero.
 */
export function unterschiedText(differenz: number): string {
  if (differenz === 0) return 'kein Unterschied'
  return `${formatEuro(Math.abs(differenz))} ${differenz < 0 ? 'zugunsten der Firma' : 'zugunsten des Finanzamts'}`
}

/** Why a Buchung makes the books differ from the report, in words. */
export function abweichungsgrundText(abweichung: UvaBuchungAbweichung): string {
  switch (abweichung.grund) {
    case 'NichtGemeldet':
      return 'nach der Meldung dazugekommen'
    case 'Geaendert':
      return 'seit der Meldung geändert'
    case 'Verschoben':
      return abweichung.jetztIn ? `zählt jetzt im ${abweichung.jetztIn}` : 'zählt jetzt in keinem Zeitraum'
  }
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

/** Whole days from one ISO day to another; negative when `bis` lies before `von`. */
function tageZwischen(von: string, bis: string): number {
  return Math.round((Date.parse(`${bis}T00:00:00Z`) - Date.parse(`${von}T00:00:00Z`)) / 86_400_000)
}

/** "fällig am 15.02.2027 · noch 77 Tage"; `warnen` when the day is today or has passed. */
export function faelligkeit(faelligAm: string, heute: string): { text: string; warnen: boolean } {
  const tage = tageZwischen(heute, faelligAm)
  const am = `fällig am ${formatDate(faelligAm)}`
  if (tage > 1) return { text: `${am} · noch ${tage} Tage`, warnen: false }
  if (tage === 1) return { text: `${am} · morgen`, warnen: true }
  if (tage === 0) return { text: `${am} · heute`, warnen: true }
  return { text: `${am} · seit ${tage === -1 ? 'gestern' : `${-tage} Tagen`} überfällig`, warnen: true }
}
