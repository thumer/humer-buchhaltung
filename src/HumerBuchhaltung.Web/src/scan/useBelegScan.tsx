// The way any screen obtains a scanned Beleg as a PDF file. This module is small on purpose:
// the scanner itself (camera, detection, worker, PDF) loads only when it is opened.

import { useRouteContext } from '@tanstack/react-router'
import { lazy, Suspense, useCallback, useRef, useState } from 'react'
import { Loading } from '../ui/Feedback.tsx'
import { FullScreen } from '../ui/FullScreen.tsx'
import { scanDraftKey } from './draftStore.ts'

/** What a scan hands over: one PDF with all pages, ready for `uploadBeleg`. */
export interface ScannedBeleg {
  /** application/pdf, named „Scan-JJJJ-MM-TT-hhmm.pdf“ after the time of the first page. */
  file: File
  pages: number
  /** For `uploadBeleg(…, { herkunft })`: „Foto“ when a camera took a page, otherwise „Upload“. */
  herkunft: 'Foto' | 'Upload'
}

export interface ScanDialogProps {
  title?: string
  /** Keeps pages scanned but not yet taken over on this device; see `useScanDraftKey`. */
  draftKey?: string | null
  onDone: (result: ScannedBeleg) => void
  onCancel: () => void
}

const ScanDialog = lazy(() => import('./ScanDialog.tsx').then((module) => ({ default: module.ScanDialog })))

/** Starts loading the scanner ahead, for example when a screen that offers it opens. */
export const preloadBelegScan = () => void import('./ScanDialog.tsx')

/**
 * The key under which a screen keeps its unfinished scan on this device: per person, Mandant and
 * screen, so that nobody else signing in here sees it.
 */
export function useScanDraftKey(mandantId: string, purpose: string): string {
  const { user } = useRouteContext({ from: '__root__' })
  return scanDraftKey(user.id, mandantId, purpose)
}

/**
 * Opens the scanner over the whole screen and resolves with the scanned PDF, or with null when
 * the person closes it. The camera opens at once; „Übernehmen“ hands the PDF over. Render
 * `scanner` once in the screen.
 *
 * ```tsx
 * const draftKey = useScanDraftKey(mandantId, 'buchung')
 * const { scanBeleg, scanner } = useBelegScan({ draftKey })
 * async function scannen() {
 *   const scan = await scanBeleg()
 *   if (scan) upload.mutate({ file: scan.file, herkunft: scan.herkunft, buchungId })
 * }
 * return <>{…}<Button onClick={() => void scannen()}>Beleg scannen</Button>{scanner}</>
 * ```
 */
export function useBelegScan({ title, draftKey = null }: { title?: string; draftKey?: string | null } = {}) {
  const [open, setOpen] = useState(false)
  const resolver = useRef<((result: ScannedBeleg | null) => void) | null>(null)

  const finish = useCallback((result: ScannedBeleg | null) => {
    resolver.current?.(result)
    resolver.current = null
    setOpen(false)
  }, [])

  const scanBeleg = useCallback(() => {
    resolver.current?.(null)
    setOpen(true)
    return new Promise<ScannedBeleg | null>((resolve) => {
      resolver.current = resolve
    })
  }, [])

  const scanner = open ? (
    <Suspense
      fallback={
        <FullScreen title={title ?? 'Beleg scannen'} description="Der Scanner wird geladen." onClose={() => finish(null)}>
          <Loading className="p-6">Der Scanner wird geladen …</Loading>
        </FullScreen>
      }
    >
      <ScanDialog title={title} draftKey={draftKey} onDone={(result) => finish(result)} onCancel={() => finish(null)} />
    </Suspense>
  ) : null

  return { scanBeleg, scanner, isOpen: open }
}
