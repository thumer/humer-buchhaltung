import type { Frist, NaechsterSchritt, OffenePunkte } from '../../../api/offenePunkte.ts'
import { formatCount, formatDate, formatEuro } from '../../../ui/format.ts'
import type { Ziel } from './ziele.ts'

// Puts the next step the server chose into plain words, with the action that leads there. Which step
// comes first (Eingang, Belege, a close deadline, missing Buchungen, Buchungen without Beleg) is decided
// on the server (NaechsterSchrittRegel), where it is tested; here it is only said.

export interface Schritt {
  art: NaechsterSchritt
  titel: string
  text: string
  aktion?: { label: string; ziel: Ziel }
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
  if (tage < 0) return `ist seit ${formatCount(-tage, 'Tag', 'Tagen')} überfällig`
  if (tage === 0) return 'ist heute fällig'
  if (tage === 1) return 'ist morgen fällig'
  return `ist in ${tage} Tagen fällig`
}

/** Where a deadline leads: a UVA deadline to the UVA of its period, in the year of that period. */
export function fristZiel(frist: Frist): Ziel | undefined {
  return frist.art === 'Uva' && frist.zeitraum ? { seite: 'uva', zeitraum: frist.zeitraum, jahr: frist.jahr } : undefined
}

export function naechsterSchritt(punkte: OffenePunkte): Schritt {
  const frist = punkte.fristen[0]

  switch (punkte.naechsterSchritt) {
    case 'Eingang': {
      const { anzahl, aeltester } = punkte.eingang
      return {
        art: 'Eingang',
        titel: `${formatCount(anzahl, 'Vorgang wartet', 'Vorgänge warten')} im Eingang`,
        text:
          'Gutschriften, Rechnungen und Abbuchungen sind schon als Buchung vorbereitet – ansehen und bestätigen genügt.' +
          (aeltester ? ` Der älteste ist vom ${formatDate(aeltester)}.` : ''),
        aktion: { label: 'Eingang öffnen', ziel: { seite: 'eingang' } },
      }
    }

    case 'Belege': {
      const { anzahl, aeltester } = punkte.belege
      return {
        art: 'Belege',
        titel: `${formatCount(anzahl, 'Beleg wartet', 'Belege warten')} auf die Prüfung`,
        text:
          'Hochgeladene Belege, die noch zu keiner Buchung gehören: ansehen, prüfen und buchen.' +
          (aeltester && anzahl > 1 ? ` Der älteste kam am ${formatDate(aeltester)}.` : ''),
        aktion: { label: 'Belege prüfen', ziel: { seite: 'belege' } },
      }
    }

    case 'Frist': {
      const ziel = frist ? fristZiel(frist) : undefined
      if (frist && ziel) {
        const wovon = frist.zeitraum?.includes('Q') ? 'des Quartals' : 'des Monats'
        return {
          art: 'Frist',
          titel: `Die ${frist.titel} ${fristSatz(frist.tageBis)}`,
          text: `Die Umsatzsteuervoranmeldung (UVA) meldet dem Finanzamt die Umsatzsteuer ${wovon}. Fällig am ${formatDate(frist.faelligAm)}.`,
          aktion: { label: 'UVA öffnen', ziel },
        }
      }
      break
    }

    case 'Fehlend': {
      const [ersteFehlende, ...weitereFehlende] = punkte.fehlend
      if (ersteFehlende) {
        return {
          art: 'Fehlend',
          titel: `${ersteFehlende.bezeichnung} für ${ersteFehlende.zeitraum} fehlt`,
          text:
            'Diese Buchung kommt sonst regelmäßig. Aus der Vorlage ist sie mit wenigen Angaben erfasst.' +
            (weitereFehlende.length > 0 ? ` Dazu ${weitereFehlende.length === 1 ? 'fehlt noch eine weitere' : `fehlen noch ${weitereFehlende.length} weitere`}.` : ''),
          aktion: {
            label: 'Buchung erfassen',
            ziel: { seite: 'vorlage', vorlageId: ersteFehlende.vorlageId, leistungsdatum: ersteFehlende.leistungsdatum },
          },
        }
      }
      break
    }

    case 'OhneBeleg': {
      const { anzahl, summe } = punkte.ohneBeleg
      return {
        art: 'OhneBeleg',
        titel: `${formatCount(anzahl, 'Buchung hat', 'Buchungen haben')} noch keinen Beleg`,
        text: `Zusammen ${formatEuro(summe)} brutto. Kommt der Beleg nach, lässt er sich in der Belegprüfung zuordnen.`,
        aktion: { label: 'Buchungen ohne Beleg', ziel: { seite: 'ohneBeleg' } },
      }
    }

    case 'Erledigt':
      break
  }

  return {
    art: 'Erledigt',
    titel: 'Alles erledigt',
    text: frist ? `Nichts wartet. Als Nächstes steht die ${frist.titel} an, fällig am ${formatDate(frist.faelligAm)}.` : 'Nichts wartet, und keine Frist steht an.',
  }
}
