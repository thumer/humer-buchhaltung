import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { belegeQuery, useRestoreBeleg } from '../../../api/belege.ts'
import { errorText } from '../../../api/queries.ts'
import { BelegLoeschen } from '../../../belege/BelegLoeschen.tsx'
import { belegName } from '../../../belege/belegTexte.ts'
import { TextButton } from '../../../ui/Button.tsx'
import { Disclosure } from '../../../ui/Disclosure.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { useToast } from '../../../ui/Toast.tsx'

/** The most discarded Belege listed here; older ones stay reachable by their address. */
const anzahl = 50

/**
 * The discarded Belege, closed by default: each can be shown, taken back into the pile, or deleted
 * for good (one at a time, each with its own confirmation – a „delete all“ would be one irreversible
 * click for many documents, which is not calm enough for this).
 */
export function VerworfeneBelege({ mandantId, onAnsehen }: { mandantId: string; onAnsehen: (belegId: string) => void }) {
  const verworfen = useQuery(belegeQuery(mandantId, 'Verworfen', anzahl))
  const restore = useRestoreBeleg(mandantId)
  const toast = useToast()
  const [offen, setOffen] = useState(false)
  const liste = verworfen.data ?? []
  if (liste.length === 0) return null

  return (
    <section aria-label="Verworfene Belege" className="mt-10 border-t border-line pt-6">
      <Disclosure
        label={`Verworfene Belege (${liste.length}${liste.length === anzahl ? '+' : ''})`}
        summary="Aufbewahrt, nicht gebucht. Wiederherstellen oder endgültig löschen."
        open={offen}
        onOpenChange={setOffen}
      >
        {restore.error ? <Notice kind="error">{errorText(restore.error)}</Notice> : null}
        <ul className="grid gap-3">
          {liste.map((beleg) => (
            <li key={beleg.id} className="grid gap-1 rounded-card border border-line px-4 py-3">
              <span className="font-medium [overflow-wrap:anywhere]">{belegName(beleg)}</span>
              <span className="text-sm text-ink-muted">
                Eingegangen am {formatDate(beleg.eingegangenAm)}
                {beleg.verworfenAm ? `, verworfen am ${formatDate(beleg.verworfenAm)}` : ''}
              </span>
              <span className="mt-1 flex flex-wrap gap-x-5 gap-y-2">
                <TextButton onClick={() => onAnsehen(beleg.id)}>Ansehen</TextButton>
                <TextButton
                  disabled={restore.isPending}
                  onClick={() => restore.mutate(beleg.id, { onSuccess: () => toast({ text: `„${belegName(beleg)}“ wartet wieder in der Belegprüfung.` }) })}
                >
                  Wiederherstellen
                </TextButton>
                <BelegLoeschen mandantId={mandantId} beleg={beleg} onGeloescht={(geloescht) => toast({ text: `„${belegName(geloescht)}“ ist endgültig gelöscht.` })} />
              </span>
            </li>
          ))}
        </ul>
      </Disclosure>
    </section>
  )
}
