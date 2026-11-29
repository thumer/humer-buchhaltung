import { TextButton } from '../../ui/Button.tsx'
import { useResetDemoData } from '../queries.ts'

/**
 * Stands on every prototype page, so that nobody mistakes the fictitious data for real books.
 * Resetting brings back the starting data after a walk-through.
 */
export function PrototypeNotice() {
  const reset = useResetDemoData()

  return (
    <div className="no-print mb-6 flex flex-wrap items-center justify-between gap-x-4 gap-y-1 rounded-control border border-dashed border-line-strong px-3.5 py-2 text-sm text-ink-muted">
      <p>Entwurf mit erfundenen Daten – nichts wird gespeichert.</p>
      <TextButton onClick={() => reset.mutate()} disabled={reset.isPending}>
        {reset.isPending ? 'Wird zurückgesetzt …' : 'Daten zurücksetzen'}
      </TextButton>
    </div>
  )
}
