import type { EaPosten, NichtZugeordnetGrund, PostenHinweis } from '../api/einnahmenAusgaben.ts'
import { formatDate } from '../ui/format.ts'

// The sentences of the Einnahmen-Ausgaben-Rechnung for what the server reports as codes: why an
// item counts nowhere, and what about an item a person should look at.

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
  }
}

/** Ein Posten, 2 Posten. */
export const postenAnzahl = (anzahl: number) => (anzahl === 1 ? '1 Posten' : `${anzahl} Posten`)
