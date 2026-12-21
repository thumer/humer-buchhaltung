import type { Beleg, BelegHerkunft, BelegUploadResult, BelegZustand } from '../api/belege.ts'
import { formatDate } from '../ui/format.ts'

/** What a person calls the file: its name when uploading, otherwise its kind and day. */
export function belegName(beleg: Pick<Beleg, 'fileName' | 'mediaType' | 'eingegangenAm'>): string {
  return beleg.fileName ?? `${belegArt(beleg)} vom ${formatDate(beleg.eingegangenAm)}`
}

/** „PDF“ or „Foto“: what kind of document the file is, as a person says it. */
export function belegArt(beleg: Pick<Beleg, 'mediaType'>): string {
  return beleg.mediaType === 'application/pdf' ? 'PDF' : 'Foto'
}

export const istBild = (beleg: Pick<Beleg, 'mediaType'>) => beleg.mediaType.startsWith('image/')

const herkunftTexte: Record<BelegHerkunft, string> = {
  Manuell: 'von Hand erfasst',
  Email: 'per E-Mail',
  Bank: 'von der Bank',
  Upload: 'hochgeladen',
  Foto: 'mit dem Handy fotografiert',
  Erzeugt: 'von der Anwendung erstellt',
}

/**
 * Kind and origin in one line: „PDF · hochgeladen am 05.11.2026“. A Beleg fetched from the mailbox names its mail:
 * „PDF · per E-Mail am 18.12.2026 von rechnung@beispiel.example – Rechnung 2026-117“.
 */
export function belegHerkunft(beleg: Pick<Beleg, 'mediaType' | 'herkunft' | 'eingegangenAm' | 'postfach'>): string {
  return `${belegArt(beleg)} · ${herkunftSatz(beleg)}`
}

/**
 * Only the origin: „hochgeladen am 05.11.2026“, or for a Beleg from the mailbox „per E-Mail am 18.12.2026 von
 * rechnung@beispiel.example – Rechnung 2026-117“ (sender and subject only where the mail had them), from a shared folder
 * with „· vom Postfach zugeordnet“ or „· von Hand zugeordnet“.
 */
export function herkunftSatz(beleg: Pick<Beleg, 'herkunft' | 'eingegangenAm' | 'postfach'>): string {
  const mail = beleg.herkunft === 'Email' ? beleg.postfach : null
  if (!mail) return `${herkunftTexte[beleg.herkunft]} am ${formatDate(beleg.eingegangenAm)}`
  return (
    `per E-Mail am ${formatDate(mail.empfangenAm)}` +
    (mail.absender ? ` von ${mail.absender}` : '') +
    (mail.betreff ? ` – ${mail.betreff}` : '') +
    (mail.zuordnung === 'Modell' ? ' · vom Postfach zugeordnet' : mail.zuordnung === 'Person' ? ' · von Hand zugeordnet' : '')
  )
}

/** The state as the badge says it, and its tone: warning for what waits, accent for what is done. */
export const zustandAnzeige: Record<BelegZustand, { label: string; tone: 'warning' | 'accent' | 'neutral' }> = {
  Offen: { label: 'Zu prüfen', tone: 'warning' },
  Zugeordnet: { label: 'Gebucht', tone: 'accent' },
  Verworfen: { label: 'Verworfen', tone: 'neutral' },
}

/** „Lohnzettel 2025, Muster Software GmbH“: the Lohnzettel a Beleg is the PDF of. */
export const lohnzettelName = (lohnzettel: NonNullable<Beleg['lohnzettel']>) => `Lohnzettel ${lohnzettel.jahr}, ${lohnzettel.bezugsauszahlendeStelle}`

/** The state as the badge says it for this Beleg: the PDF of a Lohnzettel is not booked, but zugeordnet there. */
export function zustandAnzeigeVon(beleg: Pick<Beleg, 'zustand' | 'lohnzettel'>): { label: string; tone: 'warning' | 'accent' | 'neutral' } {
  return beleg.zustand === 'Zugeordnet' && beleg.lohnzettel ? { label: 'Beim Lohnzettel', tone: 'accent' } : zustandAnzeige[beleg.zustand]
}

/** Where a Beleg stands, as part of a sentence: „wartet auf die Prüfung“. */
export function zustandSatz(beleg: Pick<Beleg, 'zustand' | 'verworfenAm' | 'lohnzettel'>): string {
  switch (beleg.zustand) {
    case 'Offen':
      return 'wartet auf die Prüfung'
    case 'Zugeordnet':
      return beleg.lohnzettel ? `gehört zum ${lohnzettelName(beleg.lohnzettel)}` : 'gehört zu einer Buchung'
    case 'Verworfen':
      return beleg.verworfenAm ? `wurde am ${formatDate(beleg.verworfenAm)} verworfen` : 'wurde verworfen'
  }
}

/**
 * The answer to an upload in plain words. For the same file sent again it says that nothing new
 * was stored, since when the file is there and where it stands, so that nobody sends it a third time.
 */
export function uploadSatz(result: BelegUploadResult): string {
  const beleg = result.beleg
  if (!result.duplicate) return `„${belegName(beleg)}“ ist gespeichert und ${zustandSatz(beleg)}.`
  const seit = `Diese Datei ist schon seit ${formatDate(beleg.eingegangenAm)} gespeichert`
  switch (beleg.zustand) {
    case 'Offen':
      return `${seit} und wartet auf die Prüfung. Es wurde nichts doppelt abgelegt.`
    case 'Zugeordnet':
      return beleg.lohnzettel
        ? `${seit} und gehört bereits zum ${lohnzettelName(beleg.lohnzettel)}. Es wurde nichts doppelt abgelegt.`
        : `${seit} und gehört bereits zu einer Buchung. Es wurde nichts doppelt abgelegt.`
    case 'Verworfen':
      return `${seit}, wurde aber verworfen. Es wurde nichts doppelt abgelegt; soll sie doch gebucht werden, in der Belegprüfung wiederherstellen.`
  }
}
