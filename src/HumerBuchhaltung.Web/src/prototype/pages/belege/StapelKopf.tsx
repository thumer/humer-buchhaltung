import { Link } from '@tanstack/react-router'
import { ChevronLeft, ChevronRight } from 'lucide-react'
import type { Ref } from 'react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Kbd, keyShortcuts } from '../../../ui/Keyboard.tsx'
import { belegArtText } from '../../components/BelegPreview.tsx'
import type { Beleg } from '../../model.ts'
import { tastenWeiter, tastenZurueck, type Zuletzt } from './stapel.ts'

/** „Rechnung RE-2026-0275 vom 30.10.2026“; a number that already names the kind („Kassenbon 4411-2111“) is not doubled. */
function beschreibung(beleg: Beleg): string {
  const art = belegArtText(beleg)
  const nummer = beleg.nummer.trim()
  const was = nummer === '' ? art : nummer.toLocaleLowerCase('de-AT').startsWith(art.toLocaleLowerCase('de-AT')) ? nummer : `${art} ${nummer}`
  return `${was} vom ${formatDate(beleg.datum)}`
}

/**
 * Where one stands in the pile („2 von 5“), which Beleg it is, and the way to the next or the
 * previous one without booking. The heading takes the focus whenever a Beleg comes up.
 */
export function StapelKopf({
  beleg,
  name,
  nummer,
  anzahl,
  zuletzt,
  blaettern,
  beschaeftigt,
  headingRef,
  onBlaettern,
}: {
  beleg: Beleg
  name: string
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
          {name}
        </h2>
        <p className="mt-1 text-ink-muted">{beschreibung(beleg)}</p>
        {zuletzt ? (
          <p role="status" className="mt-2 text-sm text-ink-muted">
            {zuletzt.text}{' '}
            {zuletzt.buchungId ? (
              <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: zuletzt.buchungId }}>
                Buchung ansehen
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
