import type { TexterkennungProblem, UnterlageArt, UnterlageView } from '../api/unterlagen.ts'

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
  if (unterlage.texterkennung === 'Wartet') {
    return {
      text: 'Text wird erkannt',
      tone: 'warning',
      erklaerung: 'Der Text des Scans wird gelesen; das kann einige Minuten dauern. Danach wird sie für die Suche vorbereitet.',
    }
  }
  if (unterlage.texterkennung === 'Fehlgeschlagen') {
    const grund = texterkennungGruende[unterlage.texterkennungProblem ?? 'NichtErreichbar']
    return {
      text: 'Texterkennung fehlgeschlagen',
      tone: 'danger',
      erklaerung: `Der Text des Scans ließ sich nicht lesen: ${grund.satz} Sie wird nicht durchsucht.${grund.nochmals ? ' „Neu vorbereiten“ versucht es noch einmal.' : ''}`,
    }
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

/** Why the text of a scan could not be read, and whether trying again can help. */
const texterkennungGruende: Record<TexterkennungProblem, { satz: string; nochmals: boolean }> = {
  NichtEingerichtet: { satz: 'Das Lesen gescannter Seiten ist derzeit nicht eingerichtet.', nochmals: true },
  Abgelehnt: { satz: 'Der Dienst hat die Anfrage abgelehnt; die Verwaltung muss die Einrichtung prüfen.', nochmals: true },
  ZuGross: { satz: 'Der Dienst hat die Datei nicht angenommen (zu groß oder nicht lesbar).', nochmals: false },
  NichtErreichbar: { satz: 'Der Dienst war nicht erreichbar.', nochmals: true },
  ZeitUeberschritten: { satz: 'Das Lesen hat zu lange gedauert.', nochmals: true },
  ZuVieleSeiten: { satz: 'Der Scan hat mehr Seiten, als auf einmal gelesen werden; bitte in Teilen hochladen.', nochmals: false },
  LimitErreicht: { satz: 'Die Seiten der Texterkennung für diesen Monat sind verbraucht.', nochmals: true },
  KeinText: { satz: 'Auf den Seiten wurde kein Text gefunden.', nochmals: false },
  ZuUmfangreich: { satz: 'Der erkannte Text ist zu umfangreich; bitte in Teilen hochladen.', nochmals: false },
}

/** The note on a Unterlage whose text was read from a scan. */
export const hinweisErkannt = 'Text automatisch erkannt, bitte am Original prüfen.'

/** When the preparation takes longer than a page asks again. */
export const hinweisDauertLaenger =
  'Die Vorbereitung dauert länger. Bis dahin wird nach Wörtern gesucht; bitte die Seite später wieder ansehen. Hängt sie fest, startet „Neu vorbereiten“ sie noch einmal.'

/** When reading a scan takes longer than a page asks again. */
export const hinweisErkennungDauertLaenger =
  'Das Lesen des Scans dauert länger. Bitte die Seite später wieder ansehen. Hängt es fest, startet „Neu vorbereiten“ es noch einmal.'

/** The note in the upload dialog: what becomes of a scan. */
export const hinweisScan = 'Auch ein Scan geht: Sein Text wird automatisch gelesen, das kann einige Minuten dauern.'

/** The note in the upload dialog: the name of the file stays visible. */
export const hinweisDateiname = 'Der Dateiname wird mit der Unterlage gespeichert und ist für alle sichtbar, die sie lesen dürfen.'

/** The note for whoever deposits Unterlagen: what belongs here, and whose texts they are. */
export const hinweisAblage =
  'Bei Steuerfragen stützt sich der Assistent zuerst auf diese Unterlagen und nennt Quelle und Jahr. Findet er keine passende Stelle, antwortet er aus allgemeinem Wissen und kennzeichnet das. Bitte nur Unterlagen hinterlegen, die frei verfügbar sind oder für die eine Nutzung erlaubt ist, und immer angeben, von wem sie stammen.'
