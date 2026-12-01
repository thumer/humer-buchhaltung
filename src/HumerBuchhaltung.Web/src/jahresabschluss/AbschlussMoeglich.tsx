import { useNavigate } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import { useMandantId } from '../app/mandantContext.ts'
import { RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'

/**
 * On the start page, after what is due: the year before can be closed now, nothing hinders any more. Quiet on purpose –
 * closing is never more urgent than a deadline.
 */
export function AbschlussMoeglich({ jahr }: { jahr: number }) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  return (
    <Section title="Jahresabschluss">
      <RowList>
        <RowButton onClick={() => void navigate({ to: '/m/$mandantId/abschluss', params: { mandantId }, search: { jahr } })}>
          <RowTitle title={`Jahr ${jahr} kann abgeschlossen werden`} sub="Nichts hindert mehr. Vorher die Jahresmappe herunterladen; dann lässt es sich mit einem Schritt abschließen." />
          <span className="flex shrink-0 items-center gap-1 font-semibold text-accent">
            Ansehen
            <ChevronRight aria-hidden="true" className="size-5" />
          </span>
        </RowButton>
      </RowList>
    </Section>
  )
}
