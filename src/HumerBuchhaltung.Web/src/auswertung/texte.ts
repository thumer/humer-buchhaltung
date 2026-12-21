import type { EaPosten, NichtZugeordnetGrund, PostenHinweis, Vorsteuerabzug } from '../api/einnahmenAusgaben.ts'
import { formatDate } from '../ui/format.ts'

// The sentences of the Einnahmen-Ausgaben-Rechnung for what the server reports as codes: why an
// item counts nowhere, and what about an item a person should look at.

/** The address of the section „Zahlungen um den Jahreswechsel“, for „Was ist zu tun?“ and the hint in the Buchung form. */
export const jahreswechselAnker = 'jahreswechsel'

/** Why a Position counts in no line, and what to do about it. */
export function grundText(grund: NichtZugeordnetGrund, posten: EaPosten, jahr: number): string {
  const kategorie = posten.kategorie ? `„${posten.kategorie}“` : 'dieser Posten'
  switch (grund) {
    case 'KeineZeile':
      return posten.seite === 'Ausgabe'
        ? `Die Kategorie ${kategorie} hat für ${jahr} keine Zeile. In den Stammdaten der Kategorie eine Zeile für ${jahr} wählen. Ist es die Anschaffung einer Anlage, im Anlagenverzeichnis ein Wirtschaftsgut mit dieser Buchung erfassen – dann wird sie abgeschrieben.`
        : `Die Kategorie ${kategorie} hat für ${jahr} keine Zeile. In den Stammdaten der Kategorie eine Zeile für ${jahr} wählen.`
    case 'ZeileNichtImRegelwerk':
      return `Die Zeile der Kategorie ${kategorie} gibt es in den Regeln für ${jahr} nicht. In den Stammdaten der Kategorie eine Zeile für ${jahr} wählen.`
    case 'ZeilePasstNichtZurArt':
      return `Die Zeile der Kategorie ${kategorie} gehört zur anderen Seite: ${posten.seite === 'Einnahme' ? 'eine Einnahme in einer Zeile der Ausgaben' : 'eine Ausgabe in einer Zeile der Einnahmen'}. Die Zeile der Kategorie richtigstellen.`
    case 'NichtAnsetzbar':
      return `Die Kategorie ${kategorie} wird in diesen Büchern nicht angesetzt. Die Buchung prüfen und eine passende Kategorie wählen.`
  }
}

/** A sentence per hint on an item. */
export function hinweisText(hinweis: PostenHinweis, posten: EaPosten, jahr: number): string {
  switch (hinweis) {
    case 'FuenfzehnTageRegel':
      return `Bezahlt am ${posten.datum ? formatDate(posten.datum) : '–'} und trotzdem ${jahr}: regelmäßig wiederkehrend und innerhalb von 15 Tagen um den Jahreswechsel bezahlt, zählt es im Jahr, zu dem es gehört.`
    case 'AnschaffungAlsAusgabe':
      return 'Diese Buchung ist die Anschaffung eines Wirtschaftsguts. Als Ausgabe gebucht, zählen die Kosten doppelt – hier und über die Abschreibung. Bitte die Kategorie prüfen.'
    case 'UeberGwgGrenze':
      return 'Mehr als die Grenze für geringwertige Wirtschaftsgüter. Wird es länger als ein Jahr genutzt, gehört es ins Anlagenverzeichnis und wird abgeschrieben. Bitte prüfen.'
    case 'AnschaffungskostenWeichenAb':
      return 'Die Anschaffungskosten im Anlagenverzeichnis weichen vom gebuchten Betrag ab. Bitte beide vergleichen.'
    case 'ErloesNichtGebucht':
      return 'Mit einem Erlös ausgeschieden, aber keine Buchung des Erlöses ist verknüpft. Steht der Erlös bei den Einnahmen?'
    case 'OhneVorsteuerabzug':
      return 'Mit Umsatzsteuer (brutto) angesetzt: Als Kleinunternehmer wird keine Vorsteuer abgezogen, die Umsatzsteuer ist Teil der Ausgabe.'
  }
}

/**
 * How the amounts of the statement are meant, by what the server says about the Vorsteuer of the year: net for a business
 * that deducts it, gross Ausgaben for a Kleinunternehmer, or each by the day of payment when the profile changed.
 */
export function ausgabenBasis(vorsteuerabzug: Vorsteuerabzug): { lead: string; spalte: string; begriff: { term: string; text: string } } {
  switch (vorsteuerabzug) {
    case 'Nein':
      return {
        lead: 'Nach dem Tag der Zahlung (Zufluss-Abfluss). Als Kleinunternehmer zählen Ausgaben mit der Umsatzsteuer (brutto), weil keine Vorsteuer abgezogen wird. Jede Summe zeigt die Posten dahinter.',
        spalte: 'Betrag',
        begriff: {
          term: 'Brutto',
          text: 'Mit Umsatzsteuer. Ein Kleinunternehmer verrechnet keine Umsatzsteuer und zieht keine Vorsteuer ab; deshalb zählt bei Ausgaben der ganze bezahlte Betrag.',
        },
      }
    case 'Teilweise':
      return {
        lead: 'Nach dem Tag der Zahlung (Zufluss-Abfluss). Ausgaben, die als Kleinunternehmer bezahlt wurden, zählen mit der Umsatzsteuer (brutto), weil dafür keine Vorsteuer abgezogen wird; die übrigen ohne Umsatzsteuer (netto). Jede Summe zeigt die Posten dahinter.',
        spalte: 'Betrag',
        begriff: {
          term: 'Netto und brutto',
          text: 'Netto heißt ohne Umsatzsteuer, brutto mit. Wer Vorsteuer abzieht, rechnet netto; als Kleinunternehmer zählt bei Ausgaben der ganze bezahlte Betrag, weil keine Vorsteuer abgezogen wird.',
        },
      }
    case 'Ja':
      return {
        lead: 'Netto, also ohne Umsatzsteuer, und nach dem Tag der Zahlung (Zufluss-Abfluss). Jede Summe zeigt die Posten dahinter.',
        spalte: 'Netto',
        begriff: {
          term: 'Netto',
          text: 'Ohne Umsatzsteuer. Die Umsatzsteuer geht über die UVA an das Finanzamt oder kommt von dort zurück; sie ist weder Einnahme noch Ausgabe.',
        },
      }
  }
}

/** Ein Posten, 2 Posten. */
export const postenAnzahl = (anzahl: number) => (anzahl === 1 ? '1 Posten' : `${anzahl} Posten`)
