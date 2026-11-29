import { useNavigate } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Badge, Notice } from '../../../ui/Feedback.tsx'
import { RowButton, RowList, RowTitle, Section } from '../../../ui/Layout.tsx'
import type { Einzelposten } from '../../model.ts'
import { anzahl } from './uva.ts'

/**
 * What belongs to the period but does not count yet (waiting in the Eingang or the
 * Belegprüfung), and Buchungen that count but lack their Beleg. Shown so that nobody reports
 * too early; each row leads to where it is dealt with.
 */
export function NochOffen({
  gemeldet,
  vorgaenge,
  belege,
  ohneBeleg,
  fehler,
  onOhneBeleg,
}: {
  gemeldet: boolean
  vorgaenge: number
  belege: number
  ohneBeleg: readonly Einzelposten[]
  /** Something could not be loaded: then nobody may rely on "nothing is waiting". */
  fehler: boolean
  onOhneBeleg: () => void
}) {
  const mandantId = useMandantId()
  const navigate = useNavigate()

  if (fehler) {
    return (
      <Notice kind="warning" className="mt-8">
        Ob im Eingang oder in der Belegprüfung noch etwas für dieses Quartal wartet, ließ sich nicht laden. Bitte dort nachsehen, bevor gemeldet wird.
      </Notice>
    )
  }
  if (vorgaenge === 0 && belege === 0 && ohneBeleg.length === 0) return null

  const lead = gemeldet
    ? 'Ins gemeldete Quartal lässt sich nichts mehr buchen. Was hier noch wartet, ist entweder doppelt oder wird als Korrektur im laufenden Quartal erfasst.'
    : 'Was im Eingang oder in der Belegprüfung wartet, zählt noch nicht mit. Erst wenn es gebucht ist, stimmen die Werte unten.'

  const nichtDabei = gemeldet ? 'in den gemeldeten Werten nicht enthalten' : 'zählen noch nicht mit'
  const badge = gemeldet ? 'Nicht enthalten' : 'Zählt noch nicht'

  return (
    <Section title={gemeldet ? 'Noch offen zu diesem Quartal' : 'Vor dem Melden erledigen'} lead={lead}>
      <RowList>
        {vorgaenge > 0 ? (
          <Zeile
            onClick={() => void navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })}
            title={`${anzahl(vorgaenge, 'Vorgang', 'Vorgänge')} im Eingang`}
            sub={`Mit Datum in diesem Quartal, noch nicht bestätigt – ${nichtDabei}.`}
            badge={badge}
            tone="warning"
            text="Zum Eingang"
          />
        ) : null}
        {belege > 0 ? (
          <Zeile
            onClick={() => void navigate({ to: '/m/$mandantId/belege', params: { mandantId } })}
            title={`${anzahl(belege, 'Beleg', 'Belege')} zu prüfen`}
            sub={`Hochgeladen, aber noch nicht angesehen – ${nichtDabei}.`}
            badge={badge}
            tone="warning"
            text="Zur Belegprüfung"
          />
        ) : null}
        {ohneBeleg.length > 0 ? (
          <Zeile
            onClick={onOhneBeleg}
            title={`${anzahl(ohneBeleg.length, 'Buchung', 'Buchungen')} ohne Beleg`}
            sub="Zählen schon mit; die Rechnung dazu sollte noch nachgereicht werden."
            badge="Beleg fehlt"
            tone="neutral"
            text="Anzeigen"
          />
        ) : null}
      </RowList>
    </Section>
  )
}

function Zeile({
  onClick,
  title,
  sub,
  badge,
  tone,
  text,
}: {
  onClick: () => void
  title: string
  sub: string
  badge: string
  tone: 'warning' | 'neutral'
  text: string
}) {
  return (
    <RowButton onClick={onClick}>
      {/* Takes the free width, so that the badge stays on the line beside it while there is room. */}
      <span className="min-w-0 flex-[1_1_16rem]">
        <RowTitle title={title} sub={sub} />
      </span>
      <span className="ml-auto flex shrink-0 items-center gap-2 text-ink-muted">
        <Badge tone={tone}>{badge}</Badge>
        <span className="max-sm:sr-only">{text}</span>
        <ChevronRight aria-hidden="true" className="size-5" />
      </span>
    </RowButton>
  )
}
