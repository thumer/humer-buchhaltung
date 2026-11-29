import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CircleCheck } from 'lucide-react'
import type { Ref } from 'react'
import { useJahr, useMandantId } from '../../../app/mandantContext.ts'
import { offenePunkteQuery } from '../../queries.ts'

/** What the Belegprüfung shows once the pile is worked off: calm, with the ways on. */
export function AllesGeprueft({ erledigt, headingRef }: { erledigt: number; headingRef: Ref<HTMLHeadingElement> }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { data: offen } = useQuery(offenePunkteQuery(mandantId, jahr))
  const eingang = offen?.eingang ?? 0

  return (
    <section aria-labelledby="belege-fertig" className="mt-8 grid justify-items-center gap-3 rounded-card border border-line bg-surface px-6 py-12 text-center">
      <CircleCheck aria-hidden="true" className="size-12 text-accent" strokeWidth={1.5} />
      <h2 id="belege-fertig" ref={headingRef} tabIndex={-1}>
        Alles geprüft
      </h2>
      <p className="max-w-prose text-ink-muted">
        {erledigt === 1 ? 'Eben erledigt: ein Beleg. ' : erledigt > 1 ? `Eben erledigt: ${erledigt} Belege. ` : ''}
        Kein Beleg wartet mehr auf die Prüfung. Was neu hochgeladen oder fotografiert wird und nicht schon im Eingang vorbereitet ist, erscheint wieder hier.
      </p>
      <ul className="mt-3 flex flex-wrap justify-center gap-x-6 gap-y-2">
        {eingang > 0 ? (
          <li>
            <Link to="/m/$mandantId/eingang" params={{ mandantId }}>
              {eingang === 1 ? '1 Vorgang wartet im Eingang' : `${eingang} Vorgänge warten im Eingang`}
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
