import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CircleCheck } from 'lucide-react'
import type { Ref } from 'react'
import { belegeQuery } from '../../../api/belege.ts'
import { useMandantId } from '../../../app/mandantContext.ts'

/** What the Eingang shows once nothing waits any more: calm, with the ways on. */
export function AllesErledigt({ headingRef }: { headingRef: Ref<HTMLHeadingElement> }) {
  const mandantId = useMandantId()
  const { data: offen } = useQuery(belegeQuery(mandantId, 'Offen'))
  const belege = offen?.length ?? 0

  return (
    <section aria-labelledby="eingang-fertig" className="mt-8 grid justify-items-center gap-3 rounded-card border border-line bg-surface px-6 py-12 text-center">
      <CircleCheck aria-hidden="true" className="size-12 text-accent" strokeWidth={1.5} />
      <h2 id="eingang-fertig" ref={headingRef} tabIndex={-1}>
        Alles erledigt
      </h2>
      <p className="max-w-prose text-ink-muted">
        Im Eingang wartet nichts mehr. Was eine Übernahme oder ein Import vorbereitet, steht hier wieder, bis es bestätigt oder abgelehnt ist.
      </p>
      <ul className="mt-3 flex flex-wrap justify-center gap-x-6 gap-y-2">
        {belege > 0 ? (
          <li>
            <Link to="/m/$mandantId/belege" params={{ mandantId }}>
              {belege === 1 ? '1 Beleg wartet auf die Prüfung' : `${belege} Belege warten auf die Prüfung`}
            </Link>
          </li>
        ) : null}
        <li>
          <Link to="/m/$mandantId/buchungen" params={{ mandantId }}>
            Zu den Buchungen
          </Link>
        </li>
        <li>
          <Link to="/m/$mandantId" params={{ mandantId }}>
            Zur Startseite
          </Link>
        </li>
      </ul>
    </section>
  )
}
