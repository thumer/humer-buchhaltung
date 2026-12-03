import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useState, type ReactNode, type Ref } from 'react'
import { belegQuery, useRestoreBeleg } from '../../../api/belege.ts'
import { ApiError } from '../../../api/client.ts'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegLoeschen } from '../../../belege/BelegLoeschen.tsx'
import { belegName, lohnzettelName, zustandSatz } from '../../../belege/belegTexte.ts'
import { Button } from '../../../ui/Button.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { useToast } from '../../../ui/Toast.tsx'

/**
 * The address names a Beleg that does not wait in the pile (any more): booked, discarded, or
 * unknown. Says which, and offers the way to it, back into the pile (or, for a discarded one,
 * deleting it for good after a confirmation), or back to the pile.
 */
export function NichtOffen({
  belegId,
  offen,
  headingRef,
  onZumStapel,
  onWiederhergestellt,
}: {
  belegId: string
  /** How many Belege wait in the pile. */
  offen: number
  headingRef: Ref<HTMLHeadingElement>
  onZumStapel: () => void
  /** A discarded Beleg was taken back; it waits in the pile again. */
  onWiederhergestellt: () => void
}) {
  const mandantId = useMandantId()
  const beleg = useQuery({ ...belegQuery(mandantId, belegId), retry: false })
  const restore = useRestoreBeleg(mandantId)
  const toast = useToast()
  const [fehler, setFehler] = useState<string | null>(null)

  if (beleg.isPending) return <Loading className="mt-8">Beleg wird gesucht …</Loading>

  const unbekannt = beleg.error instanceof ApiError && beleg.error.status === 404
  let titel = 'Beleg lässt sich nicht laden'
  let satz = 'Bitte die Seite neu laden.'
  let weg: ReactNode = null
  if (unbekannt) {
    titel = 'Beleg nicht gefunden'
    satz = 'Diesen Beleg gibt es in diesem Mandanten nicht.'
  } else if (beleg.data?.zustand === 'Zugeordnet' && beleg.data.buchungId) {
    titel = 'Schon gebucht'
    satz = 'Dieser Beleg gehört bereits zu einer Buchung; Änderungen daran macht man dort.'
    weg = (
      <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: beleg.data.buchungId }}>
        Zur Buchung
      </Link>
    )
  } else if (beleg.data?.zustand === 'Zugeordnet' && beleg.data.lohnzettel) {
    const lohnzettel = beleg.data.lohnzettel
    titel = 'Beim Lohnzettel'
    satz = `Dieser Beleg ist das PDF zum ${lohnzettelName(lohnzettel)} und wird nicht gebucht. Gehört er nicht dazu, ihn dort herausnehmen; dann wartet er wieder hier.`
    weg = (
      <Link to="/m/$mandantId/lohnzettel" params={{ mandantId }} search={{ jahr: lohnzettel.jahr }}>
        Zu den Lohnzetteln {lohnzettel.jahr}
      </Link>
    )
  } else if (beleg.data?.zustand === 'Verworfen') {
    titel = 'Verworfen'
    satz = `Dieser Beleg ${zustandSatz(beleg.data)} und wird nicht gebucht. Soll er doch gebucht werden, lässt er sich wiederherstellen.`
    const verworfen = beleg.data
    weg = (
      <>
        <Button
          disabled={restore.isPending}
          onClick={() => {
            setFehler(null)
            restore.mutateAsync(belegId).then(onWiederhergestellt, (error: unknown) => setFehler(errorText(error)))
          }}
        >
          {restore.isPending ? 'Wird wiederhergestellt …' : 'Wiederherstellen'}
        </Button>
        <BelegLoeschen
          mandantId={mandantId}
          beleg={verworfen}
          disabled={restore.isPending}
          onGeloescht={(geloescht) => {
            toast({ text: `„${belegName(geloescht)}“ ist endgültig gelöscht.` })
            onZumStapel()
          }}
        />
      </>
    )
  }

  return (
    <section aria-labelledby="beleg-nicht-offen" className="mt-8 grid justify-items-start gap-3 rounded-card border border-line bg-surface px-5 py-6 sm:px-6">
      <h2 id="beleg-nicht-offen" ref={headingRef} tabIndex={-1}>
        {titel}
      </h2>
      <p className="max-w-prose text-ink-muted">{satz}</p>
      {fehler ? <Notice kind="error">{fehler}</Notice> : null}
      <div className="mt-2 flex flex-wrap items-center gap-x-6 gap-y-3">
        {weg}
        <Button variant={weg ? 'secondary' : 'primary'} onClick={onZumStapel}>
          {offen === 0 ? 'Zur Belegprüfung' : offen === 1 ? 'Zum wartenden Beleg' : `Zu den ${offen} wartenden Belegen`}
        </Button>
      </div>
    </section>
  )
}
