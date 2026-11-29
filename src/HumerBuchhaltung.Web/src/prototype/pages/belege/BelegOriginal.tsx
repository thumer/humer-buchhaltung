import { ZoomIn, ZoomOut } from 'lucide-react'
import type { Ref } from 'react'
import { Button } from '../../../ui/Button.tsx'
import { formatDate } from '../../../ui/format.ts'
import { BelegPreview } from '../../components/BelegPreview.tsx'
import type { Beleg, Herkunft } from '../../model.ts'

const quellTexte: Record<Herkunft, string> = {
  Manuell: 'Von Hand erfasst',
  Email: 'Per E-Mail gekommen',
  Bank: 'Von der Bank gekommen',
  Upload: 'Hochgeladen',
  Foto: 'Mit dem Handy fotografiert',
}

/**
 * The original, as large as the column allows. „Vergrößern“ draws it wider than the column, to
 * read small print; the enlarged sheet then scrolls sideways (also with the arrow keys once it
 * has the focus) and stays enlarged for the next Beleg.
 */
export function BelegOriginal({
  beleg,
  gross,
  onGrossChange,
  headingRef,
}: {
  beleg: Beleg
  gross: boolean
  onGrossChange: (gross: boolean) => void
  headingRef?: Ref<HTMLHeadingElement>
}) {
  const ZoomIcon = gross ? ZoomOut : ZoomIn
  return (
    <section aria-labelledby={`${beleg.id}-original`} className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
        <div className="min-w-0">
          <h3 id={`${beleg.id}-original`} ref={headingRef} tabIndex={-1} className="scroll-mt-32 text-lg">
            Original
          </h3>
          <p className="text-sm text-ink-muted">
            {quellTexte[beleg.quelle]} am {formatDate(beleg.eingegangenAm)}
          </p>
        </div>
        <Button size="sm" variant="ghost" aria-pressed={gross} onClick={() => onGrossChange(!gross)}>
          <ZoomIcon aria-hidden="true" className="size-4" />
          {gross ? 'Verkleinern' : 'Vergrößern'}
        </Button>
      </div>
      {gross ? (
        // Focusable, so that the arrow keys move the enlarged sheet without a mouse.
        <div role="region" aria-label="Original, vergrößert" tabIndex={0} className="overflow-x-auto rounded-card pb-2">
          <div className="w-[165%]">
            <BelegPreview beleg={beleg} />
          </div>
        </div>
      ) : (
        <BelegPreview beleg={beleg} />
      )}
    </section>
  )
}
