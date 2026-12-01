import { z } from 'zod'
import type { RechnungEingabe, RechnungPositionEingabe, RechnungView } from '../api/rechnungen.ts'
import { parseAmount } from '../ui/format.ts'

// What the forms of an invoice hold, and how it becomes what the server takes. Lines that are still
// completely empty are not sent; `index` keeps track of which line of the form each line sent is, so
// that the server's answer (amounts, findings, field errors) comes back to the right line.

export interface PositionWerte {
  /** The case of a commission line; '' for a free line. */
  fallId: string
  bezeichnung: string
  /** As typed: „1“, „2,5“; empty counts as 1. */
  menge: string
  einheit: string
  einzelpreis: number | null
  /** '' leaves it to the server: KU for a Kleinunternehmer, otherwise 20 %. */
  steuerschluessel: string
  /** '' takes the default Kategorie of the settings. */
  kategorieId: string
}

export interface EntwurfWerte {
  geschaeftspartnerId: string
  leistungVon: string
  leistungBis: string
  betreff: string
  text: string
  positionen: PositionWerte[]
}

const text = (max: number, name: string) => z.string().max(max, `Bitte höchstens ${max} Zeichen für ${name}.`)

export const positionSchema = z.object({
  fallId: z.string(),
  bezeichnung: text(200, 'die Bezeichnung'),
  menge: z.string().refine((menge) => {
    if (menge.trim() === '') return true
    const zahl = parseAmount(menge)
    return zahl !== null && zahl !== 0 && Math.round(zahl * 1000) === zahl * 1000
  }, 'Bitte eine Menge ungleich 0 mit höchstens drei Nachkommastellen angeben, meist 1.'),
  einheit: text(20, 'die Einheit'),
  einzelpreis: z.number().nullable(),
  steuerschluessel: z.string(),
  kategorieId: z.string(),
})

export const entwurfSchema = z
  .object({
    geschaeftspartnerId: z.string(),
    leistungVon: z.string(),
    leistungBis: z.string(),
    betreff: text(200, 'den Betreff'),
    text: text(2000, 'den Text'),
    positionen: z.array(positionSchema).max(100, 'Eine Rechnung hat höchstens 100 Positionen.'),
  })
  .refine((werte) => !werte.leistungVon || !werte.leistungBis || werte.leistungVon <= werte.leistungBis, {
    path: ['leistungBis'],
    message: 'Das Ende des Leistungszeitraums liegt vor seinem Beginn.',
  })

export const leerePosition = (): PositionWerte => ({
  fallId: '',
  bezeichnung: '',
  menge: '1',
  einheit: '',
  einzelpreis: null,
  steuerschluessel: '',
  kategorieId: '',
})

export const fallPosition = (fallId: string): PositionWerte => ({
  ...leerePosition(),
  fallId,
  menge: '',
})

/** The quantity typed, or 1; null while it is no number (the form says so at the field). */
export const mengeVon = (menge: string): number | null => (menge.trim() === '' ? 1 : parseAmount(menge))

/** A free line nobody has typed into yet. */
export const istLeer = (position: PositionWerte) => !position.fallId && !position.bezeichnung.trim() && position.einzelpreis === null

const oderNull = (wert: string) => (wert.trim() === '' ? null : wert.trim())

export function positionEingabe(position: PositionWerte): RechnungPositionEingabe {
  return position.fallId
    ? {
        bezeichnung: oderNull(position.bezeichnung),
        menge: null,
        einheit: null,
        einzelpreis: null,
        steuerschluessel: oderNull(position.steuerschluessel),
        kategorieId: oderNull(position.kategorieId),
        vermittlungsfallId: position.fallId,
      }
    : {
        bezeichnung: oderNull(position.bezeichnung),
        menge: mengeVon(position.menge),
        einheit: oderNull(position.einheit),
        einzelpreis: position.einzelpreis,
        steuerschluessel: oderNull(position.steuerschluessel),
        kategorieId: oderNull(position.kategorieId),
        vermittlungsfallId: null,
      }
}

/** What the server takes, and for each line sent the line of the form it came from. */
export function zuEingabe(werte: EntwurfWerte): {
  eingabe: RechnungEingabe
  index: number[]
} {
  const index: number[] = []
  const positionen: RechnungPositionEingabe[] = []
  werte.positionen.forEach((position, stelle) => {
    if (istLeer(position)) return
    index.push(stelle)
    positionen.push(positionEingabe(position))
  })
  return {
    eingabe: {
      geschaeftspartnerId: oderNull(werte.geschaeftspartnerId),
      leistungVon: oderNull(werte.leistungVon),
      leistungBis: oderNull(werte.leistungBis),
      betreff: oderNull(werte.betreff),
      text: oderNull(werte.text),
      positionen,
    },
    index,
  }
}

export function werteAus(rechnung: RechnungView | null, standardKategorieId: string | null = null): EntwurfWerte {
  if (!rechnung)
    return {
      geschaeftspartnerId: '',
      leistungVon: '',
      leistungBis: '',
      betreff: '',
      text: '',
      positionen: [leerePosition()],
    }
  return {
    geschaeftspartnerId: rechnung.empfaenger.geschaeftspartnerId ?? '',
    leistungVon: rechnung.leistungVon ?? '',
    leistungBis: rechnung.leistungBis ?? '',
    betreff: rechnung.betreff ?? '',
    text: rechnung.text ?? '',
    positionen:
      rechnung.positionen.length === 0
        ? [leerePosition()]
        : rechnung.positionen.map((position) => ({
            fallId: position.vermittlungsfallId ?? '',
            bezeichnung: position.bezeichnung ?? '',
            menge: position.vermittlungsfallId ? '' : String(position.menge).replace('.', ','),
            einheit: position.einheit ?? '',
            einzelpreis: position.vermittlungsfallId ? null : position.einzelpreis,
            // The defaults stay empty, so that they follow the Steuerprofil (KU, else 20 %).
            steuerschluessel: position.steuerschluessel === 'KU' || position.steuerschluessel === 'USt20' ? '' : (position.steuerschluessel ?? ''),
            kategorieId: position.kategorieId === standardKategorieId ? '' : (position.kategorieId ?? ''),
          })),
  }
}

/**
 * A field of the server (`positionen.2.einzelpreis`, `leistungBis`) as the field of the form, with
 * the line of the form instead of the line sent. Fields the form does not have give undefined.
 */
export function formFeld(feld: string, index: readonly number[]): string | undefined {
  const zeile = /^positionen\.(\d+)\.(\w+)$/.exec(feld)
  if (zeile) {
    const stelle = index[Number(zeile[1])]
    if (stelle === undefined) return undefined
    const name = zeile[2] === 'vermittlungsfallId' ? 'bezeichnung' : zeile[2]
    return ['bezeichnung', 'menge', 'einheit', 'einzelpreis', 'steuerschluessel', 'kategorieId'].includes(name ?? '')
      ? `positionen.${stelle}.${name}`
      : undefined
  }
  return ['geschaeftspartnerId', 'leistungVon', 'leistungBis', 'betreff', 'text', 'positionen'].includes(feld) ? feld : undefined
}

/** The line of the form a field of the server belongs to, for „Position 2: …“. */
export function zeileVon(feld: string, index: readonly number[]): number | undefined {
  const zeile = /^positionen\.(\d+)\./.exec(feld)
  return zeile ? index[Number(zeile[1])] : undefined
}
