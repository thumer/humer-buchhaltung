/**
 * How far an upload is, as a bar with the percentage beside it. The building blocks have no
 * progress bar yet; this one uses their tokens only.
 */
export function Fortschritt({ anteil, label }: { anteil: number; label: string }) {
  const prozent = Math.round(Math.min(1, Math.max(0, anteil)) * 100)
  return (
    <div className="flex items-center gap-3">
      <div role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={prozent} className="h-2 flex-1 overflow-hidden rounded-full bg-sunken">
        <div className="h-full rounded-full bg-accent transition-[width] duration-200 motion-reduce:transition-none" style={{ width: `${prozent}%` }} />
      </div>
      <span className="w-11 shrink-0 text-right text-sm text-ink-muted tabular-nums">{prozent} %</span>
    </div>
  )
}
