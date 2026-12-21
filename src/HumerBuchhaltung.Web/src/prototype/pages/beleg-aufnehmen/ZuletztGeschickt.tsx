import { useQuery } from '@tanstack/react-query'
import { FileText, RotateCcw, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { belegDateiUrl, belegeQuery, type Beleg } from '../../../api/belege.ts'
import { belegErkennungQuery, belegerkennungStatusQuery, useWirdGelesen } from '../../../api/belegerkennung.ts'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegAnzeige } from '../../../belege/BelegAnzeige.tsx'
import { BelegErkennenKompakt, erkennungsStand } from '../../../belege/BelegErkennenKompakt.tsx'
import { BelegLoeschen } from '../../../belege/BelegLoeschen.tsx'
import { belegHerkunft, belegName, herkunftSatz, istBild, zustandSatz } from '../../../belege/belegTexte.ts'
import { BelegZustandBadge } from '../../../belege/BelegZustandBadge.tsx'
import { useBelegVerwerfen } from '../../../belege/useBelegVerwerfen.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog } from '../../../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { RowButton, RowList, RowTitle, Section } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'

/** How many of the Belege sent last the page lists. */
const anzahlZuletzt = 5

/**
 * The newest Belege of the Mandant, newest first, each with where it stands – also with the
 * recognition (nicht gelesen, gelesen – Vorschlag im Eingang, gelesen – Angaben fehlen, gebucht,
 * verworfen). Choosing one shows it with „Erkennen“ where that makes sense; one sent by mistake can
 * be discarded there (with „Rückgängig“) or deleted for good (after a confirmation, no way back).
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
            <Zeile key={beleg.id} mandantId={mandantId} beleg={beleg} onOpen={() => setOffen(beleg.id)} />
          ))}
        </RowList>
      )}
      {gewaehlt ? <BelegDialog mandantId={mandantId} beleg={gewaehlt} onClose={() => setOffen(undefined)} /> : null}
    </Section>
  )
}

function Zeile({ mandantId, beleg, onOpen }: { mandantId: string; beleg: Beleg; onOpen: () => void }) {
  const status = useQuery(belegerkennungStatusQuery(mandantId))
  const ergebnis = useQuery({ ...belegErkennungQuery(mandantId, beleg.id), enabled: status.data?.verfuegbar === true })
  const liest = useWirdGelesen(mandantId, beleg.id)
  const stand = status.data?.verfuegbar ? erkennungsStand(beleg, ergebnis.data, liest) : zustandSatz(beleg)

  return (
    <RowButton onClick={onOpen}>
      <span className="flex min-w-0 flex-1 items-center gap-3">
        <Vorschaubild mandantId={mandantId} beleg={beleg} />
        {/* A Beleg from the mailbox says which mail it came with; the line wraps under the name on a phone. */}
        <RowTitle title={belegName(beleg)} sub={`${beleg.postfach ? herkunftSatz(beleg) : formatDate(beleg.eingegangenAm)} · ${stand}`} />
      </span>
      <BelegZustandBadge beleg={beleg} />
    </RowButton>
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
  const toast = useToast()

  return (
    <Dialog title={belegName(beleg)} description={`${belegHerkunft(beleg)} · ${zustandSatz(beleg)}`} size="xl" onClose={onClose}>
      <div className="grid gap-5">
        <BelegErkennenKompakt mandantId={mandantId} beleg={beleg} />
        <BelegAnzeige
          mandantId={mandantId}
          beleg={beleg}
          hoehe="h-[min(60dvh,50rem)]"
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
        <BelegLoeschen
          mandantId={mandantId}
          beleg={beleg}
          disabled={beschaeftigt}
          className="justify-self-start"
          onGeloescht={(geloescht) => {
            onClose()
            toast({ text: `„${belegName(geloescht)}“ ist endgültig gelöscht.` })
          }}
        />
      </div>
    </Dialog>
  )
}
