import { Link } from '@tanstack/react-router'
import { ChevronLeft, ChevronRight } from 'lucide-react'
import type { Ref } from 'react'
import type { Beleg } from '../../../api/belege.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { belegHerkunft, belegName } from '../../../belege/belegTexte.ts'
import { Button } from '../../../ui/Button.tsx'
import { Kbd, keyShortcuts } from '../../../ui/Keyboard.tsx'
import { tastenWeiter, tastenZurueck, type Zuletzt } from './stapel.ts'

/**
 * Where one stands in the pile („2 von 5“), which Beleg it is, and the way to the next or the
 * previous one without booking. The heading takes the focus whenever a Beleg comes up.
 */
export function StapelKopf({
  beleg,
  nummer,
  anzahl,
  zuletzt,
  blaettern,
  beschaeftigt,
  headingRef,
  onBlaettern,
}: {
  beleg: Beleg
  /** Place in the pile from 1, counting what was done in this visit. */
  nummer: number
  anzahl: number
  zuletzt: Zuletzt | null
  /** Whether another Beleg waits to go to. */
  blaettern: boolean
  beschaeftigt: boolean
  headingRef: Ref<HTMLHeadingElement>
  onBlaettern: (schritt: 1 | -1) => void
}) {
  const mandantId = useMandantId()

  return (
    <div className="flex flex-wrap items-end justify-between gap-x-8 gap-y-4">
      <div className="min-w-0 flex-1 basis-72">
        <p className="text-sm text-ink-muted tabular-nums">
          Beleg {nummer} von {anzahl}
        </p>
        <h2 ref={headingRef} tabIndex={-1} className="mt-1 scroll-mt-24 [overflow-wrap:anywhere]">
          {belegName(beleg)}
        </h2>
        <p className="mt-1 text-ink-muted [overflow-wrap:anywhere]">{belegHerkunft(beleg)}</p>
        {zuletzt ? (
          <p role="status" className="mt-2 text-sm text-ink-muted">
            {zuletzt.text}{' '}
            {zuletzt.buchungId ? (
              <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: zuletzt.buchungId }}>
                Buchung ansehen
              </Link>
            ) : zuletzt.vorschlagId ? (
              <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: zuletzt.vorschlagId }}>
                Im Eingang prüfen
              </Link>
            ) : zuletzt.verschoben ? (
              <Link to="/m/$mandantId/belege" params={{ mandantId: zuletzt.verschoben.mandantId }} search={{ beleg: zuletzt.verschoben.belegId }}>
                Dort ansehen
              </Link>
            ) : null}
          </p>
        ) : null}
      </div>
      {blaettern ? (
        <div className="flex gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
          <Button disabled={beschaeftigt} aria-keyshortcuts={keyShortcuts(tastenZurueck)} onClick={() => onBlaettern(-1)}>
            <ChevronLeft aria-hidden="true" className="size-5" />
            Zurück
            <Kbd combo="k" className="text-ink-muted" />
          </Button>
          <Button disabled={beschaeftigt} aria-keyshortcuts={keyShortcuts(tastenWeiter)} onClick={() => onBlaettern(1)}>
            Überspringen
            <Kbd combo="j" className="text-ink-muted" />
            <ChevronRight aria-hidden="true" className="size-5" />
          </Button>
        </div>
      ) : null}
    </div>
  )
}
