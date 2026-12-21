import { useNavigate } from '@tanstack/react-router'
import { useMandantId } from '../../../app/mandantContext.ts'
import { jahreswechselAnker } from '../../../auswertung/texte.ts'

/** Where a number or the next step on the start page leads. The year stays as chosen unless a target names its own. */
export type Ziel =
  | { seite: 'eingang' }
  | { seite: 'belege' }
  | { seite: 'ohneBeleg' }
  /** The Buchungsliste of a quarter ("2026-Q4"). */
  | { seite: 'buchungen'; zeitraum: string }
  /** A Buchung from a Vorlage; for a missing period with its last day as Leistungsdatum. */
  | { seite: 'vorlage'; vorlageId: string; leistungsdatum?: string }
  /** The UVA of a period, in the year it belongs to (a deadline can lie in the year before the chosen one). */
  | { seite: 'uva'; zeitraum: string; jahr: number }
  | { seite: 'belegAufnehmen' }
  /** The Vermittlungsfälle; with `abrechnen` „Abrechnen“ opens with the orders waiting for their invoice ticked. */
  | { seite: 'vermittlung'; abrechnen?: boolean }
  /** One invoice or draft, on the page of the invoices. */
  | { seite: 'rechnung'; rechnungId: string }
  /**
   * The invoices. With stand the list shows only those of that state: open and overdue ones of every year (a December
   * invoice is still overdue in January), drafts whatever their year; without it the invoices of the chosen year.
   */
  | { seite: 'rechnungen'; stand?: 'offen' | 'ueberfaellig' | 'entwurf' }
  /** The bank lines still to clear. */
  | { seite: 'bank' }
  /** The pairs of Buchungen that likely count one business case twice. */
  | { seite: 'doppelte' }
  /** The payments around the turn of the year nobody decided about, on the Einnahmen-Ausgaben-Rechnung of the chosen year. */
  | { seite: 'jahreswechsel' }
  /** The Arbeitnehmerveranlagung of a year (usually the year before the chosen one). */
  | { seite: 'veranlagung'; jahr: number }
  /** The Lohnzettel of a year. */
  | { seite: 'lohnzettel'; jahr: number }

/** Returns the function that opens a Ziel, through the typed routes and search parameters. */
export function useGeheZu(): (ziel: Ziel) => void {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const params = { mandantId }

  return (ziel) => {
    switch (ziel.seite) {
      case 'eingang':
        void navigate({ to: '/m/$mandantId/eingang', params })
        return
      case 'belege':
        void navigate({ to: '/m/$mandantId/belege', params })
        return
      case 'ohneBeleg':
        void navigate({ to: '/m/$mandantId/buchungen', params, search: { ohneBeleg: true } })
        return
      case 'buchungen':
        void navigate({ to: '/m/$mandantId/buchungen', params, search: { zeitraum: ziel.zeitraum } })
        return
      case 'vorlage':
        void navigate({ to: '/m/$mandantId/buchungen/neu', params, search: { vorlage: ziel.vorlageId, leistungsdatum: ziel.leistungsdatum } })
        return
      case 'uva':
        void navigate({ to: '/m/$mandantId/uva', params, search: { zeitraum: ziel.zeitraum, jahr: ziel.jahr } })
        return
      case 'belegAufnehmen':
        void navigate({ to: '/m/$mandantId/beleg-aufnehmen', params })
        return
      case 'vermittlung':
        void navigate({ to: '/m/$mandantId/vermittlungsfaelle', params, search: ziel.abrechnen ? { abrechnen: true } : {} })
        return
      case 'rechnung':
        void navigate({ to: '/m/$mandantId/rechnungen/$rechnungId', params: { mandantId, rechnungId: ziel.rechnungId } })
        return
      case 'rechnungen':
        void navigate({ to: '/m/$mandantId/rechnungen', params, search: ziel.stand ? { stand: ziel.stand } : {} })
        return
      case 'bank':
        void navigate({ to: '/m/$mandantId/bank', params })
        return
      case 'doppelte':
        void navigate({ to: '/m/$mandantId/buchungen/doppelte', params })
        return
      case 'jahreswechsel':
        void navigate({ to: '/m/$mandantId/einnahmen-ausgaben', params, hash: jahreswechselAnker })
        return
      case 'veranlagung':
        void navigate({ to: '/m/$mandantId/veranlagung', params, search: { jahr: ziel.jahr } })
        return
      case 'lohnzettel':
        void navigate({ to: '/m/$mandantId/lohnzettel', params, search: { jahr: ziel.jahr } })
        return
    }
  }
}
