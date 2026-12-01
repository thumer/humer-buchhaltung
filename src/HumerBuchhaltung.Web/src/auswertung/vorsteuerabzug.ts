import { useQuery } from '@tanstack/react-query'
import { einnahmenAusgabenQuery, type Vorsteuerabzug } from '../api/einnahmenAusgaben.ts'

/**
 * How the Ausgaben of a year count, as the Einnahmen-Ausgaben-Rechnung of the server says: net, gross for a
 * Kleinunternehmer, or partly. Undefined while asked or for a year without rule set; texts then say both cases.
 */
export function useVorsteuerabzug(mandantId: string, jahr: number): Vorsteuerabzug | undefined {
  return useQuery({ ...einnahmenAusgabenQuery(mandantId, jahr), staleTime: 60_000, retry: false, select: (rechnung) => rechnung.vorsteuerabzug }).data
}

/** Label and hint of the cost of a Wirtschaftsgut: net only where the Vorsteuer is deducted. */
export function anschaffungskostenText(vorsteuerabzug: Vorsteuerabzug | undefined): { label: string; hint: string } {
  switch (vorsteuerabzug) {
    case 'Ja':
      return { label: 'Anschaffungskosten netto', hint: 'Ohne Umsatzsteuer, wenn die Vorsteuer abgezogen wurde.' }
    case 'Nein':
      return { label: 'Anschaffungskosten', hint: 'Mit Umsatzsteuer: Als Kleinunternehmer wird keine Vorsteuer abgezogen, sie gehört zu den Kosten.' }
    default:
      return { label: 'Anschaffungskosten', hint: 'Ohne Umsatzsteuer, wenn die Vorsteuer abgezogen wurde; als Kleinunternehmer mit Umsatzsteuer.' }
  }
}
