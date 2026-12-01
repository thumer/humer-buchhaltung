import { Check } from 'lucide-react'
import { useEffect, useRef } from 'react'
import { Button } from '../ui/Button.tsx'
import { Loading } from '../ui/Feedback.tsx'
import { formatBytes, formatCount } from '../ui/format.ts'
import { FullScreen } from '../ui/FullScreen.tsx'
import { ScanOverview } from './components/ScanOverview.tsx'
import { ScanStart } from './components/ScanStart.tsx'
import { scanHerkunft, usePdf, useScanPages } from './pages.ts'
import type { ScanDialogProps } from './useBelegScan.tsx'
import { useLeaveWarning } from './useLeaveWarning.ts'
import { useScanControls } from './useScanControls.tsx'

/**
 * The scanner over the whole screen, for screens that need a scanned Beleg as a file (open it
 * through `useBelegScan`). The camera opens at once where it can; „Fertig“ leads to the pages,
 * „Übernehmen“ hands over the PDF. Closing keeps the pages on this device when a draft key is
 * given, so that the next opening continues; „Verwerfen“ discards them.
 */
export function ScanDialog({ title = 'Beleg scannen', draftKey = null, onDone, onCancel }: ScanDialogProps) {
  const scan = useScanPages({ draftKey })
  const pdf = usePdf(scan.pages, scan.createdAt)
  const controls = useScanControls(scan)
  const started = useRef(false)
  const hasPages = scan.pages.length > 0

  useLeaveWarning(hasPages && scan.persistence !== 'on')

  // Straight into the camera, once the pages of an earlier visit were looked for. Only the live
  // camera: the camera app may open only from a tap, which the start view offers.
  const { loading } = scan
  const { liveAvailable, startScan } = controls
  useEffect(() => {
    if (loading || started.current) return
    started.current = true
    if (!hasPages && liveAvailable) startScan()
  }, [loading, hasPages, liveAvailable, startScan])

  function takeOver() {
    if (!pdf) return
    onDone({ file: pdf.file, pages: pdf.pages, herkunft: scanHerkunft(scan.pages) })
    scan.clear()
  }

  return (
    <FullScreen
      title={title}
      description="Den Beleg mit der Kamera scannen; die Seiten werden gerade gezogen, zugeschnitten und zu einem PDF."
      onClose={onCancel}
      actions={
        hasPages ? (
          <div className="mx-auto flex max-w-3xl flex-wrap items-center justify-between gap-3">
            <p className="text-sm text-ink-muted tabular-nums" aria-live="polite">
              {pdf ? `PDF · ${formatCount(pdf.pages, 'Seite', 'Seiten')} · ${formatBytes(pdf.file.size)}` : 'Die Seiten werden noch entzerrt …'}
            </p>
            <Button variant="primary" disabled={!pdf} onClick={takeOver} className="max-sm:w-full">
              <Check aria-hidden="true" className="size-5" />
              Übernehmen
            </Button>
          </div>
        ) : undefined
      }
    >
      <div className="h-full overflow-y-auto px-4 pb-6 sm:px-6">
        <div className="mx-auto max-w-3xl">
          {scan.loading ? (
            <Loading className="mt-6" />
          ) : hasPages ? (
            <ScanOverview scan={scan} controls={controls} />
          ) : (
            <div className="mt-4">
              <ScanStart controls={controls} />
            </div>
          )}
        </div>
      </div>
      {controls.overlays}
    </FullScreen>
  )
}
