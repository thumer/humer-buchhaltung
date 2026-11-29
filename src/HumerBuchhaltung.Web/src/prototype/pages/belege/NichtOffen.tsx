import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { ReactNode, Ref } from 'react'
import { ApiError } from '../../../api/client.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Loading } from '../../../ui/Feedback.tsx'
import { belegStatus } from '../../calc.ts'
import { belegQuery, eingangQuery } from '../../queries.ts'

/**
 * The address names a Beleg that does not wait in the pile (any more): booked, in the Eingang,
 * rejected there, or unknown. Says which, and offers the way to it or back to the pile.
 */
export function NichtOffen({
  belegId,
  offen,
  headingRef,
  onZumStapel,
}: {
  belegId: string
  /** How many Belege wait in the pile. */
  offen: number
  headingRef: Ref<HTMLHeadingElement>
  onZumStapel: () => void
}) {
  const mandantId = useMandantId()
  const beleg = useQuery({ ...belegQuery(mandantId, belegId), retry: false })
  const eingang = useQuery(eingangQuery(mandantId))

  if (beleg.isPending || (beleg.data && eingang.isPending)) return <Loading className="mt-8">Beleg wird gesucht …</Loading>

  const unbekannt = beleg.error instanceof ApiError && beleg.error.status === 404
  const status = beleg.data && eingang.data ? belegStatus(beleg.data, eingang.data) : undefined

  let titel = 'Beleg lässt sich nicht laden'
  let satz = 'Bitte die Seite neu laden.'
  let weg: ReactNode = null
  if (unbekannt) {
    titel = 'Beleg nicht gefunden'
    satz = 'Diesen Beleg gibt es nicht (mehr). Vielleicht stammt der Link aus der Zeit vor dem Zurücksetzen der Daten.'
  } else if (status === 'Gebucht' && beleg.data?.buchungId) {
    titel = 'Schon gebucht'
    satz = 'Dieser Beleg gehört bereits zu einer Buchung; Änderungen daran macht man dort.'
    weg = (
      <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: beleg.data.buchungId }}>
        Zur Buchung
      </Link>
    )
  } else if (status === 'ImEingang') {
    titel = 'Wartet im Eingang'
    satz = 'Dieser Beleg ist schon als Vorgang im Eingang vorbereitet und wird dort bestätigt.'
    weg = (
      <Link to="/m/$mandantId/eingang" params={{ mandantId }}>
        Zum Eingang
      </Link>
    )
  } else if (status === 'Verworfen') {
    titel = 'Im Eingang abgelehnt'
    satz = 'Der Vorgang zu diesem Beleg wurde im Eingang abgelehnt; gebucht wird er deshalb nicht.'
  }

  return (
    <section aria-labelledby="beleg-nicht-offen" className="mt-8 grid justify-items-start gap-3 rounded-card border border-line bg-surface px-5 py-6 sm:px-6">
      <h2 id="beleg-nicht-offen" ref={headingRef} tabIndex={-1}>
        {titel}
      </h2>
      <p className="max-w-prose text-ink-muted">{satz}</p>
      <div className="mt-2 flex flex-wrap items-center gap-x-6 gap-y-3">
        {weg}
        <Button variant={weg ? 'secondary' : 'primary'} onClick={onZumStapel}>
          {offen === 0 ? 'Zur Belegprüfung' : offen === 1 ? 'Zum wartenden Beleg' : `Zu den ${offen} wartenden Belegen`}
        </Button>
      </div>
    </section>
  )
}
