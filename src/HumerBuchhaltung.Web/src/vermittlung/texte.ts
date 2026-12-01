import type { VermittlungsfallStatus, VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { formatCount, formatDate } from '../ui/format.ts'

// The words of the Vermittlungsfälle: states and what they refer to. Every amount comes from the server.

export const statusText: Record<VermittlungsfallStatus, string> = {
  Beraten: 'Beraten',
  AuftragErteilt: 'Auftrag erteilt',
  Abgerechnet: 'Abgerechnet',
  Bezahlt: 'Bezahlt',
}

export const statusTon: Record<VermittlungsfallStatus, 'neutral' | 'accent' | 'warning'> = {
  Beraten: 'neutral',
  AuftragErteilt: 'warning',
  Abgerechnet: 'accent',
  Bezahlt: 'neutral',
}

export const faelleAnzahl = (anzahl: number) => formatCount(anzahl, 'Fall', 'Fälle')

/** What the state of a case refers to, with its day: the order, the invoice or credit note, or a draft. */
export function standText(fall: VermittlungsfallView): string {
  switch (fall.status) {
    case 'Beraten':
      return 'Noch kein Auftrag'
    case 'AuftragErteilt':
      if (fall.gutschrift?.storniert) return `Gutschrift ${fall.gutschrift.belegnummer} storniert – wieder offen`
      if (fall.entwuerfe.length > 0) return 'Im Rechnungsentwurf'
      return fall.auftragsdatum ? `Auftrag vom ${formatDate(fall.auftragsdatum)}` : 'Wartet auf die Rechnung'
    case 'Abgerechnet':
    case 'Bezahlt':
      if (fall.rechnung) {
        return `Rechnung ${fall.rechnung.nummer ?? ''}${fall.rechnung.rechnungsdatum ? ` vom ${formatDate(fall.rechnung.rechnungsdatum)}` : ''}`.trim()
      }
      if (fall.gutschrift) {
        return fall.status === 'Bezahlt' && fall.gutschrift.zahlungsdatum
          ? `Gutschrift ${fall.gutschrift.belegnummer}, bezahlt am ${formatDate(fall.gutschrift.zahlungsdatum)}`
          : `Gutschrift ${fall.gutschrift.belegnummer} vom ${formatDate(fall.gutschrift.belegdatum)}`
      }
      return statusText[fall.status]
  }
}

/** Project, end customer and place, Auftraggeber and order number: what the search looks through, on this device only. */
export function passtZurSuche(fall: VermittlungsfallView, suche: string): boolean {
  const begriff = suche.trim().toLocaleLowerCase('de-AT')
  if (begriff === '') return true
  return [fall.bezeichnung, fall.endkunde, fall.endkundeOrt, fall.auftraggeberName, fall.auftragsnummer]
    .filter((text): text is string => Boolean(text))
    .some((text) => text.toLocaleLowerCase('de-AT').includes(begriff))
}
