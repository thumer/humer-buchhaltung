import { formatDate, formatEuro } from '../../../ui/format.ts'
import { summeEinzelposten, tageBis } from '../../calc.ts'
import type { Frist, IsoDate, OffenePunkte } from '../../model.ts'
import type { Ziel } from './ziele.ts'

// Decides what the start page puts first: the one step that helps most right now, in plain words.
// Order: what is prepared and only needs a confirmation, then documents to review, then a UVA
// deadline that is close, then expected Buchungen that are missing, then Buchungen without Beleg.

/** A UVA deadline this close (in days) or overdue moves ahead of missing Buchungen. */
const fristBaldTage = 14

export type SchrittArt = 'eingang' | 'belege' | 'frist' | 'fehlend' | 'ohneBeleg' | 'erledigt'

export interface Schritt {
  art: SchrittArt
  titel: string
  text: string
  aktion?: { label: string; ziel: Ziel }
}

/** "1 Vorgang", "3 Vorgänge". */
export function anzahl(n: number, eins: string, mehrere: string): string {
  return `${n} ${n === 1 ? eins : mehrere}`
}

/** The deadline in a few words for a large figure: "in 78 Tagen", "morgen", "überfällig". */
export function fristKurz(tage: number): string {
  if (tage < 0) return 'überfällig'
  if (tage === 0) return 'heute'
  if (tage === 1) return 'morgen'
  return `in ${tage} Tagen`
}

/** The deadline in a sentence: "ist in 78 Tagen fällig", "ist seit 3 Tagen überfällig". */
function fristSatz(tage: number): string {
  if (tage < 0) return `ist seit ${anzahl(-tage, 'Tag', 'Tagen')} überfällig`
  if (tage === 0) return 'ist heute fällig'
  if (tage === 1) return 'ist morgen fällig'
  return `ist in ${tage} Tagen fällig`
}

/** Where a deadline leads: a UVA deadline to the UVA of its period, other deadlines nowhere yet. */
export function fristZiel(frist: Frist): Ziel | undefined {
  return frist.art === 'UVA' && frist.meldezeitraumId ? { seite: 'uva', zeitraum: frist.meldezeitraumId } : undefined
}

export function naechsterSchritt(punkte: OffenePunkte, heute: IsoDate, aeltesterImEingang?: IsoDate): Schritt {
  if (punkte.eingang > 0) {
    return {
      art: 'eingang',
      titel: `${anzahl(punkte.eingang, 'Vorgang wartet', 'Vorgänge warten')} im Eingang`,
      text:
        'Gutschriften, Rechnungen und Abbuchungen sind schon als Buchung vorbereitet – ansehen und bestätigen genügt.' +
        (aeltesterImEingang ? ` Der älteste ist vom ${formatDate(aeltesterImEingang)}.` : ''),
      aktion: { label: 'Eingang öffnen', ziel: { seite: 'eingang' } },
    }
  }

  if (punkte.belegeZuPruefen > 0) {
    return {
      art: 'belege',
      titel: `${anzahl(punkte.belegeZuPruefen, 'Beleg wartet', 'Belege warten')} auf die Prüfung`,
      text: 'Hochgeladene Belege, die noch zu keiner Buchung gehören. Die Felder sind schon ausgelesen; prüfen und buchen.',
      aktion: { label: 'Belege prüfen', ziel: { seite: 'belege' } },
    }
  }

  const frist = punkte.naechsteFrist
  const fristTage = frist ? tageBis(frist.faelligAm, heute) : undefined
  const fristNaechsterZiel = frist ? fristZiel(frist) : undefined
  if (frist && fristTage !== undefined && fristTage <= fristBaldTage && fristNaechsterZiel) {
    return {
      art: 'frist',
      titel: `Die ${frist.titel} ${fristSatz(fristTage)}`,
      text: `Die Umsatzsteuervoranmeldung (UVA) meldet dem Finanzamt die Umsatzsteuer des Quartals. Fällig am ${formatDate(frist.faelligAm)}.`,
      aktion: { label: 'UVA öffnen', ziel: fristNaechsterZiel },
    }
  }

  const [ersteFehlende, ...weitereFehlende] = punkte.fehlend
  if (ersteFehlende) {
    return {
      art: 'fehlend',
      titel: `${ersteFehlende.bezeichnung} für ${ersteFehlende.zeitraum} fehlt`,
      text:
        'Diese Buchung kommt sonst regelmäßig. Aus der Vorlage ist sie mit wenigen Angaben erfasst.' +
        (weitereFehlende.length > 0 ? ` Dazu ${weitereFehlende.length === 1 ? 'fehlt noch eine weitere' : `fehlen noch ${weitereFehlende.length} weitere`}.` : ''),
      aktion: { label: 'Buchung erfassen', ziel: { seite: 'vorlage', vorlageId: ersteFehlende.vorlageId } },
    }
  }

  if (punkte.ohneBeleg.length > 0) {
    // One Buchung can have several positions; count Buchungen, not positions.
    const buchungen = new Set(punkte.ohneBeleg.map((posten) => posten.buchungId)).size
    return {
      art: 'ohneBeleg',
      titel: `${anzahl(buchungen, 'Buchung hat', 'Buchungen haben')} noch keinen Beleg`,
      text: `Zusammen ${formatEuro(summeEinzelposten(punkte.ohneBeleg))}. Kommt der Beleg nach, lässt er sich in der Belegprüfung zuordnen.`,
      aktion: { label: 'Buchungen ohne Beleg', ziel: { seite: 'ohneBeleg' } },
    }
  }

  return {
    art: 'erledigt',
    titel: 'Alles erledigt',
    text: frist ? `Nichts wartet. Als Nächstes steht die ${frist.titel} an, fällig am ${formatDate(frist.faelligAm)}.` : 'Nichts wartet, und keine Frist steht an.',
  }
}
