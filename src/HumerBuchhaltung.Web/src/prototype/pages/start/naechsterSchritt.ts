import type { Frist, Kleinunternehmerstand, NaechsterSchritt, OffenePunkte } from '../../../api/offenePunkte.ts'
import type { VeranlagungOffen } from '../../../api/veranlagung.ts'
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

/**
 * What the counter of the Kleinunternehmer limit means, in words, from what the server reports: its level, what follows,
 * and its amounts. Nothing is calculated here.
 */
export function kleinunternehmerFolge(zaehler: Kleinunternehmerstand): string {
  const umsatz = `${formatEuro(zaehler.umsatz)} Umsatz ${zaehler.jahr}`
  switch (zaehler.folge) {
    case 'EndetSofort':
      return `${umsatz}, mehr als die Toleranz von ${formatEuro(zaehler.toleranzgrenze)}${zaehler.toleranzUeberschrittenAm ? ` (seit ${formatDate(zaehler.toleranzUeberschrittenAm)})` : ''}. Die Befreiung endet damit sofort: Ab dem Umsatz, der darüber liegt, gehört auf jede Rechnung Umsatzsteuer. Bitte gleich mit der Steuerberatung besprechen.`
    case 'EndetMitJahresende':
      return `${umsatz}, mehr als die Grenze von ${formatEuro(zaehler.umsatzgrenze)}, aber innerhalb der Toleranz bis ${formatEuro(zaehler.toleranzgrenze)}. Bis Jahresende bleibt die Befreiung; im nächsten Jahr gilt sie nicht mehr. Am besten mit der Steuerberatung besprechen.`
    case 'Keine':
      return zaehler.stufe === 'NaehertSich'
        ? `${umsatz} von ${formatEuro(zaehler.umsatzgrenze)}: Bis zur Grenze fehlen noch ${formatEuro(zaehler.bisZurGrenze)}.`
        : `${umsatz} von ${formatEuro(zaehler.umsatzgrenze)}.`
  }
}

/** What is open about the Arbeitnehmerveranlagung of the year before, and until when, in a sentence. */
export function veranlagungSatz(offen: VeranlagungOffen): string {
  const frist =
    offen.faelligAm && offen.tageBis !== null
      ? ` Frist: ${formatDate(offen.faelligAm)}${offen.tageBis <= 30 ? `; sie ${fristSatz(offen.tageBis)}` : ''}.`
      : ''
  return offen.art === 'LohnzettelFehlt'
    ? `Für die Arbeitnehmerveranlagung ${offen.jahr} sind Ausgaben erfasst, aber noch kein Lohnzettel. Die Lohnzettel stehen in FinanzOnline im Steuerakt des Jahres.${frist}`
    : `Die Ausfüllhilfe zeigt, was in welche Kennzahl der L 1 gehört; eingereicht wird in FinanzOnline.${frist}`
}

/** Where the open Veranlagung leads: to the Lohnzettel while they are missing, else to the Ausfüllhilfe, in its year. */
export function veranlagungAktion(offen: VeranlagungOffen): { label: string; ziel: Ziel } {
  return offen.art === 'LohnzettelFehlt'
    ? { label: 'Lohnzettel erfassen', ziel: { seite: 'lohnzettel', jahr: offen.jahr } }
    : { label: 'Veranlagung öffnen', ziel: { seite: 'veranlagung', jahr: offen.jahr } }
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
          'Hochgeladene oder per E-Mail gekommene Belege, die noch zu keiner Buchung gehören: ansehen, prüfen und buchen.' +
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

    case 'Kleinunternehmer': {
      const zaehler = punkte.kleinunternehmer
      if (zaehler) {
        return {
          art: 'Kleinunternehmer',
          titel: `Die Kleinunternehmergrenze ${zaehler.jahr} ist überschritten`,
          text: kleinunternehmerFolge(zaehler),
          aktion: { label: 'Rechnungen öffnen', ziel: { seite: 'rechnungen' } },
        }
      }
      break
    }

    case 'Sozialversicherung': {
      const gsvg = punkte.gsvg
      if (gsvg?.stufe && gsvg.hinweis) {
        return {
          art: 'Sozialversicherung',
          titel:
            gsvg.stufe === 'Ueberschritten'
              ? `Die Grenze der Ausnahme von der Pflichtversicherung ${gsvg.jahr} ist überschritten`
              : `Die Grenze der Ausnahme von der Pflichtversicherung ${gsvg.jahr} rückt näher`,
          text: gsvg.hinweis,
          aktion: { label: 'Rechnungen öffnen', ziel: { seite: 'rechnungen' } },
        }
      }
      break
    }

    case 'Ueberfaellig': {
      const { ueberfaellig, summeUeberfaellig, aelteste } = punkte.rechnungen
      if (aelteste) {
        const seit = formatCount(aelteste.ueberfaelligTage, 'Tag', 'Tagen')
        return ueberfaellig === 1
          ? {
              art: 'Ueberfaellig',
              titel: `${aelteste.nummer ? `Rechnung ${aelteste.nummer}` : '1 Rechnung'} ist seit ${seit} fällig`,
              text: `Fällig war sie am ${formatDate(aelteste.faelligAm)}. Ist das Geld schon da, bei der Rechnung „bezahlt“ bestätigen; sonst hilft eine freundliche Zahlungserinnerung.`,
              aktion: { label: 'Rechnung öffnen', ziel: { seite: 'rechnung', rechnungId: aelteste.id } },
            }
          : {
              art: 'Ueberfaellig',
              titel: `${ueberfaellig} Rechnungen sind überfällig`,
              text: `Zusammen ${formatEuro(summeUeberfaellig)}; die älteste ist seit ${seit} fällig. Ist das Geld schon da, bei der Rechnung „bezahlt“ bestätigen; sonst hilft eine freundliche Zahlungserinnerung.`,
              aktion: { label: 'Überfällige Rechnungen', ziel: { seite: 'rechnungen', stand: 'ueberfaellig' } },
            }
      }
      break
    }

    case 'Abrechnen': {
      const { anzahl, provision, auftraggeber } = punkte.abrechnen
      return {
        art: 'Abrechnen',
        titel: `${formatCount(anzahl, 'Auftrag wartet', 'Aufträge warten')} auf die Rechnung – ${formatEuro(provision)} Provision`,
        text:
          'Der Endkunde hat beim Anlagenbauer bestellt, die Provision ist verdient. „Abrechnen“ macht daraus einen Rechnungsentwurf an den Auftraggeber' +
          (auftraggeber > 1 ? `, je Auftraggeber einen (es sind ${auftraggeber}).` : '.'),
        aktion: { label: 'Abrechnen', ziel: { seite: 'vermittlung', abrechnen: true } },
      }
    }

    case 'Entwurf': {
      const { anzahl, einzigerId } = punkte.entwuerfe
      return {
        art: 'Entwurf',
        titel: `${formatCount(anzahl, 'Rechnungsentwurf wartet', 'Rechnungsentwürfe warten')} aufs Ausstellen`,
        text: 'Ein Entwurf ist noch keine Rechnung: Erst beim Ausstellen bekommt er seine Nummer, wird gebucht und lässt sich als PDF verschicken.',
        aktion: einzigerId
          ? { label: 'Entwurf öffnen', ziel: { seite: 'rechnung', rechnungId: einzigerId } }
          : { label: 'Entwürfe öffnen', ziel: { seite: 'rechnungen', stand: 'entwurf' } },
      }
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

    case 'Veranlagung': {
      const offen = punkte.veranlagung
      if (offen) {
        return {
          art: 'Veranlagung',
          titel: offen.titel,
          text: veranlagungSatz(offen),
          aktion: veranlagungAktion(offen),
        }
      }
      break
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
