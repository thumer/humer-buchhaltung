import { Link } from '@tanstack/react-router'
import type { DuplicateHint } from '../../api/belege.ts'
import { formatDate, formatEuro } from '../../ui/format.ts'
import type { PrototypStammdaten } from '../model.ts'

/**
 * Existing Buchungen that may stand for the same Beleg, each a link that opens it in a new tab, so
 * that what was typed so far stays. Says per Buchung why it looks alike.
 */
export function DublettenListe({ mandantId, hinweise, stammdaten }: { mandantId: string; hinweise: readonly DuplicateHint[]; stammdaten: PrototypStammdaten }) {
  return (
    <ul className="grid gap-1.5">
      {hinweise.map((hinweis) => {
        const partner = stammdaten.partner.find((entry) => entry.id === hinweis.geschaeftspartnerId)?.name ?? 'Unbekannter Partner'
        const grund = hinweis.reasons.includes('SamePartnerAndBelegnummer') ? 'gleicher Partner, gleiche Belegnummer' : 'gleicher Betrag am selben Tag'
        return (
          <li key={hinweis.buchungId} className="[overflow-wrap:anywhere]">
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: hinweis.buchungId }} target="_blank" rel="noopener">
              {hinweis.art} {partner}, {hinweis.belegnummer} vom {formatDate(hinweis.belegdatum)}, {formatEuro(hinweis.brutto)}
            </Link>
            <span className="text-sm text-ink-muted"> – {grund} (öffnet in neuem Tab)</span>
          </li>
        )
      })}
    </ul>
  )
}
