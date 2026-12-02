import type { KartenStand, NachrichtArt, VerweisArt } from '../api/assistent.ts'
import type { Zahlungsweg } from '../api/buchungen.ts'

// The words of the Assistent page: example questions for an empty thread, what a cited Vorgang is, and where a card
// stands. Nothing here decides anything; the server says what is possible.

/** Questions to start with, for an empty thread; each answers from the data of the Mandant. */
export const beispielFragen = [
  'Wie viel Vorsteuer hatten wir im 3. Quartal?',
  'Welche Buchungen haben keinen Beleg?',
  'Was ist gerade zu tun?',
  'Wie hoch ist der Gewinn laut Einnahmen-Ausgaben-Rechnung?',
] as const

/** The one calm explanation of what the Assistent is and where the data go. */
export const hinweisDaten =
  'Der Assistent beantwortet Fragen zu den Daten dieses Mandanten; allgemeine Steuerfragen nur aus den hinterlegten Unterlagen, mit Quelle und Jahr. Deine Frage und die Daten, die er dafür liest, gehen an ein Sprachmodell in Microsoft Azure in der EU. Er ändert nichts selbst: Vorschläge stehen als Karte da, die jemand übernimmt oder verwirft.'

export const verweisArten: Record<VerweisArt, string> = {
  Buchung: 'Buchung',
  Vorschlag: 'Vorschlag im Eingang',
  Beleg: 'Beleg',
  Uva: 'UVA',
  Wirtschaftsgut: 'Anlage',
  Rechnung: 'Rechnung',
  Vermittlungsfall: 'Vermittlungsfall',
  EinnahmenAusgaben: 'Einnahmen-Ausgaben-Rechnung',
  Fahrten: 'Fahrtenliste',
  Eigenverbrauch: 'Eigenverbrauch',
  Geschaeftspartner: 'Geschäftspartner',
  Kategorie: 'Kategorie',
  Unterlage: 'Stelle einer Unterlage',
  EigeneUnterlage: 'Stelle einer eigenen Unterlage',
}

export const zahlungswege: Record<Zahlungsweg, string> = {
  Bank: 'Bank',
  Bar: 'Bar',
  PrivatAusgelegt: 'Privat ausgelegt',
  Entnahme: 'Entnahme',
}

export const kartenStaende: Record<KartenStand, string> = {
  Offen: 'Offen',
  Uebernommen: 'Übernommen',
  Verworfen: 'Verworfen',
  NichtMehrMoeglich: 'Nicht mehr möglich',
}

/** The kind of a message that is no answer, as the thread names it. */
export const nachrichtArten: Partial<Record<NachrichtArt, string>> = {
  Fehler: 'Keine Antwort',
  Limit: 'Monatslimit erreicht',
}

/**
 * The text of an answer in parts: plain text and the marks („[V3]“) that stand for a cited Vorgang. A mark without a
 * Vorgang stays text; the server has removed those already.
 */
export function teileAus(text: string): { text: string; ref?: string }[] {
  const teile: { text: string; ref?: string }[] = []
  let rest = 0
  for (const treffer of text.matchAll(/\[(V\d{1,4})\]/g)) {
    if (treffer.index > rest) teile.push({ text: text.slice(rest, treffer.index) })
    teile.push({ text: treffer[0], ref: treffer[1] })
    rest = treffer.index + treffer[0].length
  }

  if (rest < text.length) teile.push({ text: text.slice(rest) })
  return teile
}
