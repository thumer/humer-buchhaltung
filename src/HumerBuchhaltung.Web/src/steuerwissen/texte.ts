import type { UnterlageArt, UnterlageView } from '../api/unterlagen.ts'

// The words of the Unterlagen pages. Nothing here decides anything; the server says what is searched.

export const unterlageArten: Record<UnterlageArt, string> = {
  Anleitung: 'Anleitung',
  Steuerbuch: 'Steuerbuch',
  Richtlinie: 'Richtlinie oder Erlass',
  Bescheid: 'Bescheid',
  Notiz: 'Notiz',
  Sonstiges: 'Sonstiges',
}

/** The kinds offered for a Unterlage of a Mandant and for a general one; a Bescheid belongs to a Mandant. */
export const artenAllgemein: UnterlageArt[] = ['Anleitung', 'Steuerbuch', 'Richtlinie', 'Sonstiges']
export const artenMandant: UnterlageArt[] = ['Notiz', 'Bescheid', 'Anleitung', 'Sonstiges']

/** „2026“ or „2025–2026“. */
export const jahreText = (unterlage: Pick<UnterlageView, 'jahrVon' | 'jahrBis'>) =>
  unterlage.jahrVon === unterlage.jahrBis ? String(unterlage.jahrVon) : `${unterlage.jahrVon}–${unterlage.jahrBis}`

/** Where a version stands for the search, in words and with a tone for its badge. */
export function suchstand(unterlage: UnterlageView): { text: string; tone: 'neutral' | 'accent' | 'warning' | 'danger'; erklaerung: string } {
  if (unterlage.ersetztDurchId) {
    return { text: 'Ersetzt', tone: 'neutral', erklaerung: 'Eine neuere Fassung ersetzt diese; sie bleibt lesbar und wird nicht mehr durchsucht.' }
  }
  if (!unterlage.aktiv) {
    return { text: 'Ausgeschaltet', tone: 'neutral', erklaerung: 'Ausgeschaltet; sie bleibt lesbar und wird nicht durchsucht.' }
  }
  switch (unterlage.vorbereitung) {
    case 'Wartet':
      return { text: 'Wird vorbereitet', tone: 'warning', erklaerung: 'Wird für die Suche vorbereitet; bis dahin wird sie nach Wörtern durchsucht.' }
    case 'Fehlgeschlagen':
      return {
        text: 'Vorbereitung fehlgeschlagen',
        tone: 'danger',
        erklaerung: 'Die Vorbereitung für die Suche nach Bedeutung ist fehlgeschlagen; sie wird nach Wörtern durchsucht. „Neu vorbereiten“ versucht es noch einmal.',
      }
    case 'Bereit':
      return unterlage.eingebettet
        ? { text: 'Bereit', tone: 'accent', erklaerung: 'Wird nach Bedeutung und nach Wörtern durchsucht.' }
        : { text: 'Bereit (nach Wörtern)', tone: 'accent', erklaerung: 'Wird nach Wörtern durchsucht; ohne Sprachmodell gibt es keine Suche nach Bedeutung.' }
  }
}

/** When the preparation takes longer than a page asks again. */
export const hinweisDauertLaenger =
  'Die Vorbereitung dauert länger. Bis dahin wird nach Wörtern gesucht; bitte die Seite später wieder ansehen. Hängt sie fest, startet „Neu vorbereiten“ sie noch einmal.'

/** The note in the upload dialog: the name of the file stays visible. */
export const hinweisDateiname = 'Der Dateiname wird mit der Unterlage gespeichert und ist für alle sichtbar, die sie lesen dürfen.'

/** The note for whoever deposits Unterlagen: what belongs here, and whose texts they are. */
export const hinweisAblage =
  'Der Assistent beantwortet allgemeine Steuerfragen nur aus diesen Unterlagen und nennt dabei Quelle und Jahr; was sie nicht abdecken, kann er nicht belegen. Bitte nur Unterlagen hinterlegen, die frei verfügbar sind oder für die eine Nutzung erlaubt ist, und immer angeben, von wem sie stammen.'
