import { useQuery } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import { pruefStandQuery } from '../api/pruefung.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Badge } from '../ui/Feedback.tsx'
import { formatCount } from '../ui/format.ts'
import { RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'

/** What the UVA shows of the Prüfung of a period before it is reported: how many hints are open, and the way there. */
export interface PruefungZeile {
  anzahl: number
  fehler: number
  onClick: () => void
}

/**
 * The open hints of a Voranmeldungszeitraum for the line „Prüfung: n Hinweise“ of the UVA; undefined while unknown, when
 * nothing is open, or when `aktiv` is false (a reported period).
 */
export function usePruefungZeile(jahr: number, kennung: string, aktiv: boolean): PruefungZeile | undefined {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const { data } = useQuery({ ...pruefStandQuery(mandantId, jahr, kennung), enabled: aktiv })
  if (!aktiv || !data || data.zahlen.offen === 0) return undefined
  return {
    anzahl: data.zahlen.offen,
    fehler: data.zahlen.fehler,
    onClick: () => void navigate({ to: '/m/$mandantId/pruefung', params: { mandantId }, search: { jahr, zeitraum: kennung } }),
  }
}

/**
 * On the start page, only when the Prüfung finds errors in the running period: one quiet row that leads there. Whatever else the
 * Prüfung says waits for its page.
 */
export function PruefungFehler({ jahr, kennung }: { jahr: number; kennung: string }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const { data } = useQuery(pruefStandQuery(mandantId, jahr, kennung))
  if (!data || data.zahlen.fehler === 0) return null
  return (
    <Section title="Prüfung">
      <RowList>
        <RowButton onClick={() => void navigate({ to: '/m/$mandantId/pruefung', params: { mandantId }, search: { jahr, zeitraum: kennung } })}>
          <RowTitle title={`${formatCount(data.zahlen.fehler, 'Fehler', 'Fehler')} in ${data.bezeichnung}`} sub="Vor dem Melden berichtigen: die festen Regeln haben etwas gefunden, das eine Zahl verändert." />
          <span className="ml-auto flex shrink-0 items-center gap-2 text-ink-muted">
            <Badge tone="danger">Fehler</Badge>
            <ChevronRight aria-hidden="true" className="size-5" />
          </span>
        </RowButton>
      </RowList>
    </Section>
  )
}
