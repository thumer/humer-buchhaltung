import { ScanLine } from 'lucide-react'
import type { ReactNode } from 'react'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import type { ScanControls } from '../useScanControls.tsx'
import { CameraFallbackNotice } from './ScanOverview.tsx'

/**
 * Before the first page: what „Scannen“ will do on this device, the button itself, and below it
 * whatever quiet alternative the screen offers (`children`).
 */
export function ScanStart({ controls, busy, children }: { controls: ScanControls; busy?: boolean; children?: ReactNode }) {
  return (
    <section aria-label="Scannen" className="grid gap-4 rounded-card border border-line bg-surface px-5 py-6 sm:px-7">
      <div className="flex items-start gap-4">
        <span aria-hidden="true" className="grid size-11 shrink-0 place-items-center rounded-full bg-accent-soft text-accent">
          <ScanLine className="size-6" />
        </span>
        <p className="text-ink-muted">
          {controls.liveAvailable
            ? 'Den Beleg flach und gut beleuchtet hinlegen. Die Kamera findet die Kanten von selbst und nimmt auf, sobald das Bild ruhig ist; die nächste Seite gleich danach. Gerade gezogen, zugeschnitten und als PDF abgelegt wird am Ende.'
            : 'Den Beleg flach und gut beleuchtet hinlegen und fotografieren. Die Kanten werden im Foto gesucht, die Seite gerade gezogen und zugeschnitten; mehrere Seiten werden ein PDF.'}
        </p>
      </div>
      <CameraFallbackNotice controls={controls} />
      {controls.photoError ? <Notice kind="error">{controls.photoError}</Notice> : null}
      {controls.analysing ? <Loading>Kanten werden gesucht …</Loading> : null}
      <Button variant="primary" className="min-h-13 text-lg max-sm:w-full sm:justify-self-start sm:px-8" onClick={controls.startScan} disabled={busy}>
        <ScanLine aria-hidden="true" className="size-6" />
        Scannen
      </Button>
      {children}
    </section>
  )
}
