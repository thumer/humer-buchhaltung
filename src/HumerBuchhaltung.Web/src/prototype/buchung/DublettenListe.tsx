import { Link } from '@tanstack/react-router'
import type { DuplicateHint } from '../../api/belege.ts'
import { formatDate, formatEuro } from '../../ui/format.ts'
import type { PrototypStammdaten } from '../model.ts'

/** Why the rule takes a hint for the same business case, in its own words; an older answer only knows two reasons. */
export function hinweisGrund(hinweis: DuplicateHint): string {
  if (hinweis.gruende && hinweis.gruende.length > 0) return hinweis.gruende.map((grund) => grund.text).join(', ')
  return hinweis.reasons.includes('SamePartnerAndBelegnummer') ? 'gleicher Partner, gleiche Belegnummer' : 'gleicher Betrag am selben Tag'
}

/** Whether a hint is as sure as a stop: saving would ask about it. */
export const stopptBeimSpeichern = (hinweis: DuplicateHint) =>
  hinweis.staerke === 'Wahrscheinlich' || hinweis.staerke === 'Sicher' || (hinweis.staerke === undefined && hinweis.reasons.includes('SamePartnerAndBelegnummer'))

/**
 * Existing Buchungen that may stand for the same business case, a hint while typing: each a link that opens it in a new tab,
 * so that what was typed so far stays, with why it looks alike and whether it has its Beleg and its bank line.
 */
export function DublettenListe({ mandantId, hinweise, stammdaten }: { mandantId: string; hinweise: readonly DuplicateHint[]; stammdaten: PrototypStammdaten }) {
  return (
    <ul className="grid gap-1.5">
      {hinweise.map((hinweis) => {
        const partner = hinweis.partnerName ?? stammdaten.partner.find((entry) => entry.id === hinweis.geschaeftspartnerId)?.name ?? 'Unbekannter Partner'
        const stand =
          hinweis.hatBeleg === undefined
            ? ''
            : `; ${hinweis.hatBeleg ? 'hat Beleg' : 'kein Beleg'}, ${hinweis.hatBankzeile ? 'Bankzeile' : hinweis.zahlungsdatum ? `bezahlt am ${formatDate(hinweis.zahlungsdatum)}` : 'unbezahlt'}`
        return (
          <li key={hinweis.buchungId} className="[overflow-wrap:anywhere]">
            {hinweis.status === 'Vorschlag' ? (
              <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: hinweis.buchungId }} target="_blank" rel="noopener">
                Vorschlag {partner}, {hinweis.belegnummer} vom {formatDate(hinweis.belegdatum)}, {formatEuro(hinweis.brutto)}
              </Link>
            ) : (
              <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: hinweis.buchungId }} target="_blank" rel="noopener">
                {hinweis.art} {partner}, {hinweis.belegnummer} vom {formatDate(hinweis.belegdatum)}, {formatEuro(hinweis.brutto)}
              </Link>
            )}
            <span className="text-sm text-ink-muted">
              {' '}
              – {hinweisGrund(hinweis)}
              {stand} (öffnet in neuem Tab)
            </span>
          </li>
        )
      })}
    </ul>
  )
}
