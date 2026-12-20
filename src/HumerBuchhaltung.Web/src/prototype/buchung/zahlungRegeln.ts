import type { BuchungView } from '../../api/buchungen.ts'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'

// Small helpers for the payment and the Belege of an opened Buchung. They only add up and compare what the server sent;
// whether a bank line may really pay a Buchung, the server decides when it is asked to assign it.

const cent = (betrag: number) => Math.round(betrag * 100)

/** The gross amount of the Buchung: the sum of its positions as the server sent them. */
export function bruttoVon(buchung: Pick<BuchungView, 'positionen'>): number {
  return buchung.positionen.reduce((summe, position) => summe + cent(position.brutto), 0) / 100
}

/** The full amount as it shows on the account: an Einnahme comes in, an Ausgabe goes out (a credit note the other way). */
export function erwartetAmKonto(buchung: Pick<BuchungView, 'art' | 'positionen'>): number {
  const brutto = bruttoVon(buchung)
  return buchung.art === 'Einnahme' ? brutto : -brutto
}

/** What no bank line covers yet, with the sign of the account; 0 when the lines cover all of it. */
export function nochOhneBankzeile(buchung: Pick<BuchungView, 'art' | 'positionen' | 'bankzeilen'>): number {
  const gedeckt = buchung.bankzeilen.reduce((summe, zeile) => summe + cent(zeile.betrag), 0)
  return (cent(erwartetAmKonto(buchung)) - gedeckt) / 100
}

export const gleicherBetrag = (a: number, b: number) => cent(Math.abs(a)) === cent(Math.abs(b))

/**
 * Whether it makes sense to offer a bank line for the Buchung, by the same conditions the bank page names
 * (docs/BANKIMPORT.md): confirmed; paid through the bank already, or unpaid with a way of payment that can become the bank
 * – then neither a Storno nor cancelled nor reported. Paid in cash, from private money or by withdrawal: never. Whether an
 * invoice is still open and the line fits, the server checks when assigning.
 */
export function kannBankzeileBekommen(buchung: BuchungView): boolean {
  if (buchung.status === 'Vorschlag' || bruttoVon(buchung) === 0) return false
  const fehlt = nochOhneBankzeile(buchung)
  if (fehlt === 0 || Math.sign(fehlt) !== Math.sign(erwartetAmKonto(buchung))) return false
  if (buchung.zahlungsdatum) return buchung.zahlungsweg === 'Bank'
  return buchung.zahlungsweg !== 'Entnahme' && !buchung.stornoVonId && !buchung.storniertDurch && buchung.status === 'Geprueft'
}

/** „RE-0042 “ and „RE-42“ alike: without blanks and leading zeros, case ignored. */
export function vergleichsnummer(nummer: string | null | undefined): string {
  return (nummer ?? '').replace(/\s+/g, '').replace(/^0+/, '').toLocaleUpperCase('de-AT')
}

/** The server's sentences for a refused step: those of its fields, else its message. */
export function fehlerText(error: unknown): string {
  if (error instanceof ApiError) {
    const saetze = Object.values(error.fieldErrors).flat()
    if (saetze.length > 0) return saetze.join(' ')
  }
  return errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.')
}
