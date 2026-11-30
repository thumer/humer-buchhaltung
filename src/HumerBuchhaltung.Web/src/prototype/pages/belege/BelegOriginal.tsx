import type { ReactNode, Ref } from 'react'
import type { Beleg } from '../../../api/belege.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegAnzeige } from '../../../belege/BelegAnzeige.tsx'

/**
 * The original, as large as the column allows. „Vergrößern“ draws a photo wider than the column, to
 * read small print; the enlarged picture scrolls (also with the arrow keys once it has the focus)
 * and stays enlarged for the next Beleg, because the page keeps `gross`.
 */
export function BelegOriginal({
  beleg,
  gross,
  onGrossChange,
  aktionen,
  headingRef,
}: {
  beleg: Beleg
  gross: boolean
  onGrossChange: (gross: boolean) => void
  /** More actions in the row above the document. */
  aktionen?: ReactNode
  headingRef?: Ref<HTMLHeadingElement>
}) {
  const mandantId = useMandantId()
  return (
    <section aria-labelledby={`${beleg.id}-original`} className="grid gap-3">
      <h3 id={`${beleg.id}-original`} ref={headingRef} tabIndex={-1} className="scroll-mt-32 text-lg">
        Original
      </h3>
      <BelegAnzeige key={beleg.id} mandantId={mandantId} beleg={beleg} zoom={gross} onZoomChange={onGrossChange} aktionen={aktionen} />
    </section>
  )
}
