import type { Pflichtangabe, RechnungPositionView, RechnungView } from '../api/rechnungen.ts'
import { formatCount, formatDate, formatEuro, formatNumber } from '../ui/format.ts'

// Words for the invoices, in one place: the state of an invoice, what a line is about, and where a
// finding of the check before issuing is fixed.

/** The filter of the list; each state an invoice can be in, as a person would ask for it. */
export type Stand = 'alle' | 'entwurf' | 'offen' | 'ueberfaellig' | 'bezahlt' | 'storniert'

export const standOptionen: readonly { value: Stand; label: string }[] = [
  { value: 'alle', label: 'Alle' },
  { value: 'entwurf', label: 'Entwürfe' },
  { value: 'offen', label: 'Offen' },
  { value: 'ueberfaellig', label: 'Überfällig' },
  { value: 'bezahlt', label: 'Bezahlt' },
  { value: 'storniert', label: 'Storniert und Stornorechnungen' },
]

/** The filter from the address: anything unknown counts as „alle“. */
export function validateRechnungenSuche(search: Record<string, unknown>): {
  stand?: Stand
} {
  const stand = search['stand']
  return {
    stand: standOptionen.some((option) => option.value === stand && stand !== 'alle') ? (stand as Stand) : undefined,
  }
}

/** An open invoice: issued, not paid, not cancelled. A Stornorechnung is never „open“. */
export const istOffen = (rechnung: RechnungView) => rechnung.art === 'Rechnung' && rechnung.status === 'Ausgestellt'

export const istUeberfaellig = (rechnung: RechnungView) => istOffen(rechnung) && (rechnung.ueberfaelligTage ?? 0) > 0

export function passtZu(rechnung: RechnungView, stand: Stand): boolean {
  switch (stand) {
    case 'alle':
      return true
    case 'entwurf':
      return rechnung.status === 'Entwurf'
    case 'offen':
      return istOffen(rechnung)
    case 'ueberfaellig':
      return istUeberfaellig(rechnung)
    case 'bezahlt':
      return rechnung.art === 'Rechnung' && rechnung.status === 'Bezahlt'
    case 'storniert':
      return rechnung.status === 'Storniert' || rechnung.art === 'Stornorechnung'
  }
}

export type StandTon = 'neutral' | 'accent' | 'warning' | 'danger'

/** The state in a few words, with the day that matters: „Überfällig seit 12 Tagen“, „Bezahlt am 03.11.2026“. */
export function standText(rechnung: RechnungView): {
  text: string
  ton: StandTon
} {
  if (rechnung.status === 'Entwurf') return { text: 'Entwurf', ton: 'neutral' }
  if (rechnung.art === 'Stornorechnung') {
    const zu = rechnung.stornoVon?.nummer ? ` zu ${rechnung.stornoVon.nummer}` : ''
    if (rechnung.zahlungUebertragenAuf)
      return { text: `Stornorechnung${zu}, Zahlung auf ${rechnung.zahlungUebertragenAuf.nummer ?? 'die Korrektur'} übertragen`, ton: 'neutral' }
    return rechnung.status === 'Bezahlt' && rechnung.bezahltAm
      ? {
          text: `Stornorechnung${zu}, zurückgezahlt am ${formatDate(rechnung.bezahltAm)}`,
          ton: 'neutral',
        }
      : { text: `Stornorechnung${zu}`, ton: 'neutral' }
  }
  if (rechnung.status === 'Storniert')
    return {
      text: rechnung.storniertDurch?.nummer ? `Storniert durch ${rechnung.storniertDurch.nummer}` : 'Storniert',
      ton: 'neutral',
    }
  if (rechnung.status === 'Bezahlt')
    return {
      text: rechnung.zahlungUebertragenVon
        ? `Bezahlt, Zahlung von ${rechnung.zahlungUebertragenVon.nummer ?? 'der stornierten Rechnung'} übertragen`
        : rechnung.bezahltAm
          ? `Bezahlt am ${formatDate(rechnung.bezahltAm)}`
          : 'Bezahlt',
      ton: 'accent',
    }
  const tage = rechnung.ueberfaelligTage ?? 0
  if (tage > 0)
    return {
      text: `Überfällig seit ${formatCount(tage, 'Tag', 'Tagen')}`,
      ton: 'danger',
    }
  return {
    text: rechnung.faelligAm ? `Offen, fällig am ${formatDate(rechnung.faelligAm)}` : 'Offen',
    ton: 'warning',
  }
}

/** Whether the confirmed payment can be taken back, in the server's words (`zahlungRuecknahme`). */
export function ruecknahmeText(rechnung: RechnungView): string {
  const uebertragen = rechnung.zahlungUebertragenVon
    ? ` Die Zahlung wurde von ${rechnung.zahlungUebertragenVon.nummer ?? 'der stornierten Rechnung'} übertragen; es ist kein Geld geflossen.`
    : ''
  switch (rechnung.zahlungRuecknahme) {
    case 'BisZurBerichtigung':
      return `Falsch bestätigt? Die Zahlung ist als Nachtrag für ${rechnung.nachtragIn ?? 'einen gemeldeten Zeitraum'} erfasst und lässt sich zurücknehmen, bis dessen Berichtigung gemeldet ist.${uebertragen}`
    case 'Gemeldet':
      return `Die Zahlung lässt sich nicht mehr zurücknehmen: Ihr Zeitraum ist gemeldet. War sie falsch, bitte mit der Steuerberatung klären.${uebertragen}`
    case 'Festgeschrieben':
      return `Die Zahlung lässt sich nicht mehr zurücknehmen: Das Jahr ist festgeschrieben.${uebertragen}`
    default:
      return `Falsch bestätigt? Die Zahlung lässt sich zurücknehmen, solange ihr Zeitraum nicht gemeldet ist.${uebertragen}`
  }
}

/** „Rechnung 2026-003“, „Stornorechnung 2026-005“, „Entwurf“. */
export function rechnungTitel(rechnung: Pick<RechnungView, 'art' | 'status' | 'nummer'>): string {
  if (rechnung.status === 'Entwurf') return 'Entwurf'
  return `${rechnung.art === 'Stornorechnung' ? 'Stornorechnung' : 'Rechnung'} ${rechnung.nummer ?? ''}`.trim()
}

/**
 * What a line is about, for lists: a commission line by its project and order number – the end
 * customer is a third person and stays on the invoice itself – any other line by its text.
 */
export function positionKurz(position: RechnungPositionView | undefined): string {
  if (!position) return ''
  if (position.vermittlungsfallId) {
    const projekt = position.vermittlungsfallBezeichnung ?? 'Vermittlungsprovision'
    return position.auftragsnummer ? `${projekt}, Auftrag ${position.auftragsnummer}` : projekt
  }
  return position.bezeichnung ?? ''
}

/** What the invoice is about, in the list: the first line, and how many more there are. */
export function inhaltKurz(rechnung: RechnungView): string {
  const erste = positionKurz(rechnung.positionen[0])
  const weitere = rechnung.positionen.length - 1
  return weitere > 0 ? `${erste} und ${formatCount(weitere, 'weitere Position', 'weitere Positionen')}` : erste
}

/**
 * How the commission of a case line comes about. The equation „Auftragssumme 20.000,00 € × 3 % = 600,00 €“ only when
 * the server says the amount is the calculated one; an amount set by hand says so instead. While the server does not
 * say it (older answers), the facts stand side by side without an equation – nothing is compared here.
 */
export function provisionRechnung(
  position: Pick<RechnungPositionView, 'auftragssumme' | 'provisionssatzProzent' | 'netto' | 'provisionUeberschrieben'>,
): string | null {
  if (position.auftragssumme === null || position.provisionssatzProzent === null) return null
  const summe = `Auftragssumme ${formatEuro(position.auftragssumme)}`
  const satz = `Satz ${formatNumber(position.provisionssatzProzent)} %`
  // A Stornorechnung takes the commission back with a minus; the order details are enough there.
  if (position.netto < 0) return `${summe} · ${satz}`
  if (position.provisionUeberschrieben === false) return `${summe} × ${formatNumber(position.provisionssatzProzent)} % = ${formatEuro(position.netto)}`
  if (position.provisionUeberschrieben === true) return `Provision ${formatEuro(position.netto)} (von Hand festgesetzt) · ${summe} · ${satz}`
  return `${summe} · ${satz} · Provision ${formatEuro(position.netto)}`
}

/** „11.11.2026 – 30.11.2026“ or a single day. */
export function zeitraum(von: string | null, bis: string | null): string {
  if (von && bis && von !== bis) return `${formatDate(von)} – ${formatDate(bis)}`
  if (bis) return formatDate(bis)
  if (von) return `ab ${formatDate(von)}`
  return 'nicht angegeben'
}

/** Where a finding is fixed: a place outside the invoice (Stammdaten), or a field of the form. */
export type Ziel =
  | {
      art: 'stammdaten'
      section: 'allgemein' | 'steuer' | 'partner' | 'rechnungen'
      label: string
    }
  | { art: 'feld'; feld: string; label: string }
  | { art: 'keins' }

export function zielVon(befund: Pflichtangabe): Ziel {
  switch (befund.code) {
    case 'KeinSteuerprofil':
    case 'KeinUnternehmer':
      return {
        art: 'stammdaten',
        section: 'steuer',
        label: 'Zum Steuerprofil',
      }
    case 'AusstellerName':
    case 'AusstellerAnschrift':
    case 'AusstellerUid':
      return {
        art: 'stammdaten',
        section: 'allgemein',
        label: 'Zu den Stammdaten des Mandanten',
      }
    case 'Bankkonto':
      return {
        art: 'stammdaten',
        section: 'rechnungen',
        label: 'Zu den Einstellungen der Rechnungen',
      }
    case 'EmpfaengerAnschrift':
    case 'EmpfaengerUid':
      return {
        art: 'stammdaten',
        section: 'partner',
        label: 'Zu den Geschäftspartnern',
      }
    case 'PositionKategorie':
      return { art: 'feld', feld: befund.field, label: 'Zur Position' }
    case 'KeinRegelwerk':
    case 'KleinunternehmerOhneRegel':
    case 'KleinunternehmerNaehertSich':
    case 'KleinunternehmerGrenzeUeberschritten':
    case 'KleinunternehmerToleranzUeberschritten':
    case 'KleinunternehmerVorjahr':
      return { art: 'keins' }
    default:
      return { art: 'feld', feld: befund.field, label: 'Zum Feld' }
  }
}

/** Today as ISO date in the local time zone. */
export function heute(): string {
  const jetzt = new Date()
  return `${jetzt.getFullYear()}-${String(jetzt.getMonth() + 1).padStart(2, '0')}-${String(jetzt.getDate()).padStart(2, '0')}`
}

/** An ISO date plus some days, for the due date proposed from the payment term. */
export function plusTage(iso: string, tage: number): string {
  const [jahr, monat, tag] = iso.split('-').map(Number)
  const datum = new Date(Date.UTC(jahr ?? 2000, (monat ?? 1) - 1, tag ?? 1))
  datum.setUTCDate(datum.getUTCDate() + tage)
  return datum.toISOString().slice(0, 10)
}

export const istDatum = (wert: string | null | undefined): wert is string => typeof wert === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(wert)

/** The Steuerschlüssel an invoice line can have under Regelbesteuerung. */
export const steuersaetze = [
  { value: 'USt20', label: '20 % Umsatzsteuer' },
  { value: 'USt10', label: '10 % Umsatzsteuer' },
] as const
