import type { VermittlungsfallStatus, VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { formatCount, formatDate } from '../ui/format.ts'

// The words of the Vermittlungsfälle: states, their dates, and the few sums the list shows. Sums only add what the
// server sent per case; every commission itself comes from the server.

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

/** The order came through, and neither an invoice nor a draft has it yet: it waits for „Abrechnen“. */
export const wartetAufRechnung = (fall: VermittlungsfallView) => fall.status === 'AuftragErteilt' && fall.entwuerfe.length === 0 && fall.provision !== null

/** What the state of a case refers to, with its day: the order, the invoice or credit note, or a draft. */
export function standText(fall: VermittlungsfallView): string {
  switch (fall.status) {
    case 'Beraten':
      return 'Noch kein Auftrag'
    case 'AuftragErteilt':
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

/** The commissions of the cases added up, as the server calculated each; cases without one count nothing. */
export const summeProvision = (faelle: readonly VermittlungsfallView[]) => faelle.reduce((summe, fall) => summe + (fall.provision ?? 0), 0)

/** Project, end customer and place, Auftraggeber and order number: what the search looks through, on this device only. */
export function passtZurSuche(fall: VermittlungsfallView, suche: string): boolean {
  const begriff = suche.trim().toLocaleLowerCase('de-AT')
  if (begriff === '') return true
  return [fall.bezeichnung, fall.endkunde, fall.endkundeOrt, fall.auftraggeberName, fall.auftragsnummer]
    .filter((text): text is string => Boolean(text))
    .some((text) => text.toLocaleLowerCase('de-AT').includes(begriff))
}

/** The address of an invoice; its page belongs to the invoices. */
export const rechnungPfad = (mandantId: string, rechnungId: string) => `/m/${mandantId}/rechnungen/${rechnungId}`
