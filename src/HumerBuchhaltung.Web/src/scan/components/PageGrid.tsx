import { ChevronLeft, ChevronRight, RotateCw, Trash2 } from 'lucide-react'
import { Button } from '../../ui/Button.tsx'
import { Badge } from '../../ui/Feedback.tsx'
import { FOUND_THRESHOLD } from '../settings.ts'
import type { ScanPage } from '../pages.ts'

/**
 * The scanned pages as small pictures in their order. A tap on a picture opens its corners;
 * below each picture: turn, move forward or back, remove (with „Rückgängig“ in the message).
 */
export function PageGrid({
  pages,
  onOpen,
  onRotate,
  onMove,
  onRemove,
}: {
  pages: readonly ScanPage[]
  onOpen: (page: ScanPage) => void
  onRotate: (page: ScanPage) => void
  onMove: (page: ScanPage, delta: -1 | 1) => void
  onRemove: (page: ScanPage, number: number) => void
}) {
  return (
    <ol className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-4">
      {pages.map((page, index) => {
        const number = index + 1
        const turned = page.rotation === 90 || page.rotation === 270
        const uncertain = page.status === 'ready' && (!page.detected || page.confidence < FOUND_THRESHOLD)
        return (
          <li key={page.id} className="grid min-w-0 content-start gap-2 rounded-card border border-line bg-surface p-2">
            <button
              type="button"
              onClick={() => onOpen(page)}
              aria-label={`Seite ${number}: Ecken anpassen`}
              className="relative grid aspect-[3/4] w-full place-items-center overflow-hidden rounded-control bg-sunken"
            >
              {page.result ? (
                // Turned a quarter, the 3:4 box would stick out; three quarters of its size fit.
                <img
                  src={page.result.url}
                  alt=""
                  className="absolute inset-0 size-full object-contain p-1.5 transition-transform motion-reduce:transition-none"
                  style={{ transform: `rotate(${page.rotation}deg)${turned ? ' scale(0.75)' : ''}` }}
                />
              ) : null}
              {page.status === 'processing' && !page.result ? <span className="text-sm text-ink-muted">Wird entzerrt …</span> : null}
              {page.status === 'failed' ? <span className="px-2 text-sm text-danger">Fehlgeschlagen</span> : null}
            </button>
            <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
              <span className="font-semibold tabular-nums">Seite {number}</span>
              {page.status === 'processing' && page.result ? <Badge>Wird erneuert</Badge> : null}
              {uncertain ? <Badge tone="warning">Ecken prüfen</Badge> : null}
            </div>
            <div className="grid grid-cols-4 gap-1">
              <Button size="sm" variant="ghost" className="min-w-0 px-0!" aria-label={`Seite ${number} drehen`} onClick={() => onRotate(page)}>
                <RotateCw aria-hidden="true" className="size-4" />
              </Button>
              <Button size="sm" variant="ghost" className="min-w-0 px-0!" aria-label={`Seite ${number} nach vorne`} disabled={index === 0} onClick={() => onMove(page, -1)}>
                <ChevronLeft aria-hidden="true" className="size-4" />
              </Button>
              <Button
                size="sm"
                variant="ghost"
                className="min-w-0 px-0!"
                aria-label={`Seite ${number} nach hinten`}
                disabled={index === pages.length - 1}
                onClick={() => onMove(page, 1)}
              >
                <ChevronRight aria-hidden="true" className="size-4" />
              </Button>
              <Button size="sm" variant="ghost" className="min-w-0 px-0! text-danger" aria-label={`Seite ${number} entfernen`} onClick={() => onRemove(page, number)}>
                <Trash2 aria-hidden="true" className="size-4" />
              </Button>
            </div>
          </li>
        )
      })}
    </ol>
  )
}
