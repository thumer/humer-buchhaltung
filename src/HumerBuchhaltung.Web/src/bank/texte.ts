import type {
  BankBuchungEntwurf,
  BankbewegungStand,
  BankFilter,
  Bankbewegung,
  BankregelMerkmal,
  BankVorschlag,
  BankVorschlagArt,
  BankzeileTeile,
  KeinGeschaeftsfallGrund,
} from '../api/bank.ts'
import type { BuchungEingabe, SteuerschluesselKey } from '../prototype/model.ts'
import { formatEuro } from '../ui/format.ts'

// Words and small helpers of the bank page. Nothing here matches lines or calculates an amount: proposals, counts and sums
// come from the server.

/** What the bank page keeps in its address: the account (an identifier) and the filter. Never a text of a line. */
export interface BankSuche {
  konto?: string
  filter?: Exclude<BankFilter, 'Offen'>
}

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

export function validateBankSuche(search: Record<string, unknown>): BankSuche {
  const konto = typeof search['konto'] === 'string' && guid.test(search['konto']) ? search['konto'] : undefined
  const filter = search['filter'] === 'Geklaert' || search['filter'] === 'Alle' ? search['filter'] : undefined
  return {
    ...(konto ? { konto } : {}),
    ...(filter ? { filter } : {}),
  }
}

/** „AT611904300234573201“ → „AT61 1904 3002 3457 3201“, as printed on statements. */
export function formatIban(iban: string): string {
  return iban
    .replace(/\s+/g, '')
    .toUpperCase()
    .replace(/(.{4})(?=.)/g, '$1 ')
}

export const standText: Record<BankbewegungStand, { label: string; tone: 'neutral' | 'accent' | 'warning' }> = {
  Offen: { label: 'ungeklärt', tone: 'warning' },
  Zugeordnet: { label: 'zugeordnet', tone: 'accent' },
  ImEingang: { label: 'im Eingang', tone: 'neutral' },
  KeinGeschaeftsfall: { label: 'kein Geschäftsfall', tone: 'neutral' },
}

export const grundText: Record<KeinGeschaeftsfallGrund, string> = {
  Privat: 'Privat',
  Umbuchung: 'Umbuchung',
  Rueckbuchung: 'Rückbuchung',
  Sonstiges: 'Sonstiges',
}

/** The reasons a person chooses; a Rückbuchung is paired with its line instead. */
export const grundWahl: readonly { value: Exclude<KeinGeschaeftsfallGrund, 'Rueckbuchung'>; title: string; description: string }[] = [
  { value: 'Privat', title: 'Privat', description: 'Privatentnahme oder Privateinlage: Geld vom oder auf ein privates Konto.' },
  { value: 'Umbuchung', title: 'Umbuchung', description: 'Zwischen zwei Konten dieses Mandanten; weder Einnahme noch Ausgabe.' },
  { value: 'Sonstiges', title: 'Sonstiges', description: 'Etwas anderes ohne Buchung. Bitte in der Notiz kurz sagen, was.' },
]

export const vorschlagTitel: Record<BankVorschlagArt, string> = {
  Zuordnung: 'Passende Buchung',
  Sammelzahlung: 'Sammelzahlung',
  Teilzahlung: 'Teilzahlung',
  Rueckbuchung: 'Rückbuchung',
  NeueBuchung: 'Neue Buchung',
  KeinGeschaeftsfall: 'Kein Geschäftsfall',
}

export const merkmalText: Record<BankregelMerkmal, string> = {
  GegenIban: 'IBAN',
  Gegenpartei: 'Name',
  Text: 'Text',
}

/** Whether the Buchungen of a proposal go both ways: a line that nets a credit and its invoice (`Saldo` on the server). */
export const gemischt = (vorschlag: Pick<BankVorschlag, 'posten'>) =>
  vorschlag.posten.some((posten) => posten.betrag > 0) && vorschlag.posten.some((posten) => posten.betrag < 0)

/** The name of a proposal; a net of both directions is a „Verrechnung“, not a Sammelzahlung. */
export const vorschlagName = (vorschlag: Pick<BankVorschlag, 'art' | 'posten'>) => (gemischt(vorschlag) ? 'Verrechnung' : vorschlagTitel[vorschlag.art])

/** Whether a proposal assigns the line to Buchungen that exist. */
export const istZuordnung = (vorschlag: BankVorschlag) =>
  vorschlag.art === 'Zuordnung' || vorschlag.art === 'Sammelzahlung' || vorschlag.art === 'Teilzahlung'

/** The line in a few words: who and what for; the whole text when the bank gave no parts. */
export function kurzText(zeile: Pick<Bankbewegung, 'text' | 'teile'>): string {
  const { gegenpartei, verwendungszweck, zahlungsreferenz } = zeile.teile
  const kurz = [gegenpartei, verwendungszweck ?? zahlungsreferenz].filter((teil): teil is string => Boolean(teil?.trim())).join(' · ')
  return kurz || zeile.text
}

/** The labelled parts of a line that are there, in the order a statement shows them. */
export function teileListe(teile: BankzeileTeile): { label: string; wert: string }[] {
  const liste: [string, string | null][] = [
    ['Gegenpartei', teile.gegenpartei],
    ['IBAN', teile.gegenIban ? formatIban(teile.gegenIban) : null],
    ['BIC', teile.gegenBic],
    ['Zahlungsreferenz', teile.zahlungsreferenz],
    ['Verwendungszweck', teile.verwendungszweck],
    ['Auftraggeberreferenz', teile.auftraggeberreferenz],
    ['Mandat', teile.mandat],
    ['Creditor-ID', teile.creditorId],
    ['Vorspann', teile.vorspann],
  ]
  return liste.flatMap(([label, wert]) => (wert?.trim() ? [{ label, wert }] : []))
}

/** „+80,00 €“, „−17,14 €“: an amount of the account with its direction, as the server's sentences write it. */
export function mitVorzeichen(betrag: number): string {
  const ohne = formatEuro(Math.abs(betrag))
  return betrag > 0 ? `+${ohne}` : betrag < 0 ? `−${ohne}` : ohne
}

/** „Eingang“ or „Ausgang“ by the sign of the account. */
export const richtung = (betrag: number) => (betrag < 0 ? 'Ausgang' : 'Eingang')

/**
 * The Buchung the server prepared for a line, as the Buchung form starts from it. Missing values stay empty for the
 * person to fill in; paid on the line's day through the bank, which the server sets anyway.
 */
export function eingabeAusBank(entwurf: BankBuchungEntwurf | null, zeile: Pick<Bankbewegung, 'betrag' | 'buchungsdatum'>): BuchungEingabe {
  const positionen = entwurf?.positionen ?? []
  return {
    art: entwurf?.art ?? (zeile.betrag < 0 ? 'Ausgabe' : 'Einnahme'),
    partnerId: entwurf?.geschaeftspartnerId ?? '',
    belegnummer: entwurf?.belegnummer ?? '',
    belegdatum: entwurf?.belegdatum ?? zeile.buchungsdatum,
    leistungsdatum: entwurf?.leistungsdatum ?? undefined,
    zahlungsdatum: zeile.buchungsdatum,
    zahlungsweg: 'Bank',
    anlageId: entwurf?.technischeAnlageId ?? undefined,
    begruendung: entwurf?.begruendung ?? undefined,
    herkunft: 'Bank',
    positionen: (positionen.length > 0 ? positionen : [null]).map((position) => ({
      bezeichnung: position?.bezeichnung ?? '',
      kategorieId: position?.kategorieId ?? '',
      // The codes of the rule sets are those the form knows; an empty one is left for the person to pick.
      steuerschluessel: (position?.steuerschluessel ?? '') as SteuerschluesselKey,
      netto: position?.netto ?? 0,
      ust: position?.umsatzsteuer ?? 0,
      brutto: position?.brutto ?? Math.abs(zeile.betrag),
      privatanteilProzent: position?.privatanteilProzent ?? undefined,
    })),
  }
}
