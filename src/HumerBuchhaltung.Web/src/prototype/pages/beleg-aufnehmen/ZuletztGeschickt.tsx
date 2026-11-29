import { useQuery } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { Camera, FileText } from 'lucide-react'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { EmptyState, Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Row, RowButton, RowList, RowTitle, Section } from '../../../ui/Layout.tsx'
import { StatusBadge } from '../../components/StatusBadge.tsx'
import type { BelegDatei, BelegStatus, EingangStatus, Eingangsvorgang } from '../../model.ts'
import { belegeQuery, eingangQuery } from '../../queries.ts'

/** How many of the photos sent last the page lists. */
const anzahlZuletzt = 5

// Seen from the person who sent the photo, the state of its Beleg says it best.
const belegStatus: Record<EingangStatus, BelegStatus> = { Offen: 'ImEingang', Bestaetigt: 'Gebucht', Abgelehnt: 'Verworfen' }
const statusSatz: Record<EingangStatus, string> = {
  Offen: 'wartet auf die Prüfung',
  Bestaetigt: 'geprüft und gebucht',
  Abgelehnt: 'bei der Prüfung verworfen',
}

/** The photos sent last, newest first, each with where it stands. */
export function ZuletztGeschickt() {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const eingang = useQuery(eingangQuery(mandantId))
  const { data: dateien } = useQuery({
    ...belegeQuery(mandantId),
    select: (belege) => new Map(belege.flatMap((beleg) => (beleg.datei ? [[beleg.id, beleg.datei] as const] : []))),
  })

  function oeffne(vorgang: Eingangsvorgang) {
    if (vorgang.status === 'Bestaetigt' && vorgang.buchungId) {
      void navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId: vorgang.buchungId } })
    } else {
      void navigate({ to: '/m/$mandantId/eingang', params: { mandantId }, search: { vorgang: vorgang.id } })
    }
  }

  return (
    <Section title="Zuletzt geschickt">
      {eingang.isPending ? (
        <Loading />
      ) : eingang.error ? (
        <Notice kind="error">{errorText(eingang.error)}</Notice>
      ) : (
        <Liste vorgaenge={geschicktNeuesteZuerst(eingang.data, dateien).slice(0, anzahlZuletzt)} dateien={dateien} onOpen={oeffne} />
      )}
    </Section>
  )
}

/**
 * Photos and files sent from the phone. The store lists the Eingang newest day first, and within
 * a day in the order things arrived; turning it round first and then sorting stably by day puts
 * the one sent last on top.
 */
function geschicktNeuesteZuerst(eingang: readonly Eingangsvorgang[], dateien: ReadonlyMap<string, BelegDatei> | undefined): Eingangsvorgang[] {
  return eingang
    .filter((vorgang) => vorgang.quelle === 'Foto' || (vorgang.belegId !== undefined && dateien?.has(vorgang.belegId)))
    .reverse()
    .sort((a, b) => b.eingegangenAm.localeCompare(a.eingegangenAm))
}

function Liste({
  vorgaenge,
  dateien,
  onOpen,
}: {
  vorgaenge: Eingangsvorgang[]
  dateien?: ReadonlyMap<string, BelegDatei>
  onOpen: (vorgang: Eingangsvorgang) => void
}) {
  if (vorgaenge.length === 0) {
    return <EmptyState title="Noch nichts geschickt">Aufgenommene Belege erscheinen hier, mit dem Stand ihrer Prüfung.</EmptyState>
  }

  return (
    <RowList>
      {vorgaenge.map((vorgang) => {
        const inhalt = (
          <>
            <span className="flex min-w-0 flex-1 items-center gap-3">
              <Vorschaubild datei={vorgang.belegId ? dateien?.get(vorgang.belegId) : undefined} />
              <RowTitle title={vorgang.titel} sub={`${formatDate(vorgang.eingegangenAm)} · ${statusSatz[vorgang.status]}`} />
            </span>
            <StatusBadge status={belegStatus[vorgang.status]} />
          </>
        )
        // A rejected photo has nothing left to open.
        return vorgang.status === 'Abgelehnt' ? (
          <Row key={vorgang.id}>{inhalt}</Row>
        ) : (
          <RowButton key={vorgang.id} onClick={() => onOpen(vorgang)}>
            {inhalt}
          </RowButton>
        )
      })}
    </RowList>
  )
}

function Vorschaubild({ datei }: { datei?: BelegDatei }) {
  if (datei?.medientyp.startsWith('image/')) return <img src={datei.url} alt="" className="size-12 shrink-0 rounded-control border border-line object-cover" />
  const Symbol = datei ? FileText : Camera
  return (
    <span aria-hidden="true" className="grid size-12 shrink-0 place-items-center rounded-control bg-sunken text-ink-muted">
      <Symbol className="size-5" />
    </span>
  )
}
