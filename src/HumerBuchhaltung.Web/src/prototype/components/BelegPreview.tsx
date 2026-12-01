import { FileText } from 'lucide-react'
import { cx } from '../../ui/cx.ts'
import { formatBytes } from '../../ui/format.ts'
import type { BelegDatei } from '../model.ts'

/**
 * A file taken or chosen in this browser: a picture as the picture, a PDF as a card with its name
 * and the way to open it in a new tab. A PDF is not embedded: the Content-Security-Policy keeps
 * documents from blob: addresses out of frames, rightly so.
 */
export function BelegDateiPreview({ datei, className }: { datei: BelegDatei; className?: string }) {
  if (datei.medientyp.startsWith('image/')) {
    return (
      <figure className={className}>
        <img src={datei.url} alt={`Beleg ${datei.name}`} className="max-h-[80dvh] w-full rounded-card border border-line bg-sunken object-contain" />
      </figure>
    )
  }
  return (
    <div className={cx('flex items-center gap-3 rounded-card border border-line bg-surface px-4 py-4', className)}>
      <FileText aria-hidden="true" className="size-8 shrink-0 text-accent" />
      <span className="grid min-w-0">
        <span className="truncate font-semibold">{datei.name}</span>
        <span className="text-sm text-ink-muted tabular-nums">
          PDF · {formatBytes(datei.groesse)} ·{' '}
          <a href={datei.url} target="_blank" rel="noopener">
            in neuem Tab öffnen
          </a>
        </span>
      </span>
    </div>
  )
}
