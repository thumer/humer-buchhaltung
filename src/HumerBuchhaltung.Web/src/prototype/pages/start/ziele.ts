import { useNavigate } from '@tanstack/react-router'
import { useMandantId } from '../../../app/mandantContext.ts'
import type { IsoDate } from '../../model.ts'

/** Where a number or the next step on the start page leads. The year stays as chosen. */
export type Ziel =
  | { seite: 'eingang' }
  | { seite: 'belege' }
  | { seite: 'ohneBeleg' }
  /** A Buchung from a Vorlage; for a missing period with its last day as Leistungsdatum. */
  | { seite: 'vorlage'; vorlageId: string; leistungsdatum?: IsoDate }
  | { seite: 'uva'; zeitraum: string }
  | { seite: 'belegAufnehmen' }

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
      case 'vorlage':
        void navigate({ to: '/m/$mandantId/buchungen/neu', params, search: { vorlage: ziel.vorlageId, leistungsdatum: ziel.leistungsdatum } })
        return
      case 'uva':
        void navigate({ to: '/m/$mandantId/uva', params, search: { zeitraum: ziel.zeitraum } })
        return
      case 'belegAufnehmen':
        void navigate({ to: '/m/$mandantId/beleg-aufnehmen', params })
        return
    }
  }
}
