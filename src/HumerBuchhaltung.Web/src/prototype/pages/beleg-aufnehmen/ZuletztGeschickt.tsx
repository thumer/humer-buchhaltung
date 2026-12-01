import { useQuery } from '@tanstack/react-query'
import { FileText, RotateCcw, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { belegDateiUrl, belegeQuery, type Beleg } from '../../../api/belege.ts'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegAnzeige } from '../../../belege/BelegAnzeige.tsx'
import { belegHerkunft, belegName, istBild, zustandSatz } from '../../../belege/belegTexte.ts'
import { BelegZustandBadge } from '../../../belege/BelegZustandBadge.tsx'
import { useBelegVerwerfen } from '../../../belege/useBelegVerwerfen.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog } from '../../../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { RowButton, RowList, RowTitle, Section } from '../../../ui/Layout.tsx'

/** How many of the Belege sent last the page lists. */
const anzahlZuletzt = 5

/**
 * The Belege sent last, newest first, each with where it stands. Choosing one shows it; one that
 * was sent by mistake can be discarded there, with „Rückgängig“ in the message.
 */
export function ZuletztGeschickt() {
  const mandantId = useMandantId()
  const belege = useQuery(belegeQuery(mandantId, 'Alle', anzahlZuletzt))
  const [offen, setOffen] = useState<string>()
  const gewaehlt = belege.data?.find((beleg) => beleg.id === offen)

  return (
    <Section title="Zuletzt geschickt">
      {belege.isPending ? (
        <Loading />
      ) : belege.error ? (
        <Notice kind="error">{errorText(belege.error)}</Notice>
      ) : belege.data.length === 0 ? (
        <EmptyState title="Noch nichts geschickt">Aufgenommene Belege erscheinen hier, mit dem Stand ihrer Prüfung.</EmptyState>
      ) : (
        <RowList>
          {belege.data.map((beleg) => (
            <RowButton key={beleg.id} onClick={() => setOffen(beleg.id)}>
              <span className="flex min-w-0 flex-1 items-center gap-3">
                <Vorschaubild mandantId={mandantId} beleg={beleg} />
                <RowTitle title={belegName(beleg)} sub={`${formatDate(beleg.eingegangenAm)} · ${zustandSatz(beleg)}`} />
              </span>
              <BelegZustandBadge zustand={beleg.zustand} />
            </RowButton>
          ))}
        </RowList>
      )}
      {gewaehlt ? <BelegDialog mandantId={mandantId} beleg={gewaehlt} onClose={() => setOffen(undefined)} /> : null}
    </Section>
  )
}

function Vorschaubild({ mandantId, beleg }: { mandantId: string; beleg: Beleg }) {
  if (istBild(beleg)) {
    return <img src={belegDateiUrl(mandantId, beleg.id)} alt="" loading="lazy" className="size-12 shrink-0 rounded-control border border-line bg-sunken object-cover" />
  }
  return (
    <span aria-hidden="true" className="grid size-12 shrink-0 place-items-center rounded-control bg-sunken text-ink-muted">
      <FileText className="size-5" />
    </span>
  )
}

function BelegDialog({ mandantId, beleg, onClose }: { mandantId: string; beleg: Beleg; onClose: () => void }) {
  const { verwerfen, zuruecknehmen, beschaeftigt } = useBelegVerwerfen(mandantId)

  return (
    <Dialog title={belegName(beleg)} description={`${belegHerkunft(beleg)} · ${zustandSatz(beleg)}`} size="xl" onClose={onClose}>
      <BelegAnzeige
        mandantId={mandantId}
        beleg={beleg}
        hoehe="h-[min(70dvh,50rem)]"
        aktionen={
          beleg.zustand === 'Offen' ? (
            <Button size="sm" variant="ghost" disabled={beschaeftigt} onClick={() => void verwerfen(beleg)}>
              <Trash2 aria-hidden="true" className="size-4" />
              Doch nicht buchen – verwerfen
            </Button>
          ) : beleg.zustand === 'Verworfen' ? (
            <Button size="sm" variant="ghost" disabled={beschaeftigt} onClick={() => void zuruecknehmen(beleg)}>
              <RotateCcw aria-hidden="true" className="size-4" />
              Wiederherstellen
            </Button>
          ) : null
        }
      />
    </Dialog>
  )
}
