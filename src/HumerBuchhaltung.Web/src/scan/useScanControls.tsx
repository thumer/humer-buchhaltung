import { useEffect, useRef, useState, type ChangeEvent } from 'react'
import { useToast } from '../ui/Toast.tsx'
import { liveCameraSupported, type CameraState } from './camera.ts'
import { CameraView, type LiveStats } from './components/CameraView.tsx'
import { CornerEditor } from './components/CornerEditor.tsx'
import { insetQuad, type Quad } from './geometry.ts'
import { MAX_PAGES } from './pageList.ts'
import type { Analysis, CaptureOrigin, ScanPage, ScanPages } from './pages.ts'
import { FOUND_THRESHOLD } from './settings.ts'

type Editing = { kind: 'new'; analysis: Analysis } | { kind: 'page'; id: string }

/** Why the live camera is not used, in words for the person. */
export type CameraProblem = 'denied' | 'notfound' | 'unsupported' | 'insecure' | 'error'

export const cameraProblemTexts: Record<CameraProblem, string> = {
  denied: 'Der Zugriff auf die Kamera wurde nicht erlaubt.',
  notfound: 'An diesem Gerät wurde keine Kamera gefunden.',
  unsupported: 'Dieser Browser bietet die Kamera in der Seite nicht an.',
  insecure: 'Die Kamera gibt es nur über eine sichere Verbindung (https).',
  error: 'Die Kamera ließ sich nicht starten.',
}

/**
 * Whether this is a computer without a camera, known before asking. Only for devices with a
 * mouse: a phone may list its cameras only after permission was given, and must never lose the
 * live camera because of an empty list.
 */
async function desktopWithoutCamera(): Promise<boolean> {
  if (window.matchMedia('(pointer: coarse)').matches || typeof navigator.mediaDevices?.enumerateDevices !== 'function') return false
  try {
    const devices = await navigator.mediaDevices.enumerateDevices()
    return !devices.some((device) => device.kind === 'videoinput')
  } catch {
    return false
  }
}

/**
 * How a screen takes pages into a scan: the live camera in the page, or where that is not
 * available the phone's camera app (a computer opens the file choice); taking one page again;
 * adjusting corners. Returns the actions, the state for messages and technical details, and
 * `overlays`, which the screen renders once (camera, corner view, the hidden camera-app input).
 */
export function useScanControls(scan: ScanPages) {
  const toast = useToast()
  const [cameraOpen, setCameraOpen] = useState(false)
  const [retakeId, setRetakeId] = useState<string | null>(null)
  const [camera, setCamera] = useState<CameraState | null>(null)
  const [liveStats, setLiveStats] = useState<LiveStats | null>(null)
  const [editing, setEditing] = useState<Editing | null>(null)
  const [analysing, setAnalysing] = useState(false)
  const [problem, setProblem] = useState<CameraProblem | null>(() =>
    liveCameraSupported() ? null : typeof window !== 'undefined' && !window.isSecureContext ? 'insecure' : 'unsupported',
  )
  const [photoError, setPhotoError] = useState<string | null>(null)
  const cameraAppInput = useRef<HTMLInputElement>(null)

  useEffect(() => {
    let cancelled = false
    if (problem === null)
      void desktopWithoutCamera().then((none) => {
        if (!cancelled && none) setProblem('notfound')
      })
    return () => {
      cancelled = true
    }
    // Asked once when the screen opens.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const liveAvailable = problem === null
  const pages = scan.pages
  const lastThumbnail = [...pages].reverse().find((page) => page.result)?.result?.url ?? null
  const editedPage = editing?.kind === 'page' ? pages.find((page) => page.id === editing.id) : undefined

  function tooMany() {
    toast({ text: `Mehr als ${MAX_PAGES} Seiten passen nicht in einen Scan. Bitte diesen ablegen und den Rest als eigenen Beleg scannen.` })
  }

  /** „Scannen“: must run directly from a tap, because the camera app may only open then. */
  function startScan() {
    setPhotoError(null)
    if (scan.full) {
      tooMany()
      return
    }
    setRetakeId(null)
    if (liveAvailable) setCameraOpen(true)
    else cameraAppInput.current?.click()
  }

  /** Takes one page again; the new picture takes its place. */
  function retake(page: ScanPage) {
    setEditing(null)
    setRetakeId(page.id)
    if (liveAvailable) setCameraOpen(true)
    else cameraAppInput.current?.click()
  }

  function onCameraState(state: CameraState) {
    setCamera(state)
    if (state.status === 'failed') {
      setCameraOpen(false)
      setProblem(state.reason === 'denied' ? 'denied' : state.reason === 'notfound' ? 'notfound' : state.reason === 'unsupported' ? 'unsupported' : 'error')
    }
  }

  function announceReplaced(result: { id: string; replaced: ScanPage | null } | null) {
    if (!result?.replaced) return
    const previous = result.replaced
    const number = scan.pages.findIndex((page) => page.id === previous.id) + 1
    toast({ text: number > 0 ? `Seite ${number} neu aufgenommen.` : 'Seite neu aufgenommen.', undo: () => scan.unreplace(result.id, previous) })
  }

  function onCapture(frame: HTMLCanvasElement, preview: Quad | null) {
    const replace = retakeId ?? undefined
    if (replace) {
      // One picture replaces one page; then back to the overview.
      setCameraOpen(false)
      setRetakeId(null)
    }
    scan
      .addFrame(frame, preview, { replace })
      .then((result) => {
        if (result === null) tooMany()
        else announceReplaced(result)
      })
      .catch(() => toast({ text: 'Die Aufnahme konnte nicht verarbeitet werden. Bitte noch einmal aufnehmen.' }))
  }

  /**
   * A photo from the camera app or a chosen image. With `review` (or when no edges were found)
   * the corner view opens; otherwise the page is added straight away, like a live capture.
   */
  async function takePhoto(file: File, origin: CaptureOrigin, { review = false }: { review?: boolean } = {}) {
    setPhotoError(null)
    setAnalysing(true)
    try {
      const analysis = await scan.analyseFile(file, origin)
      const replace = retakeId ?? undefined
      if (!review && analysis.detected && analysis.confidence >= FOUND_THRESHOLD) {
        const result = scan.add(analysis, analysis.detected, undefined, { replace })
        setRetakeId(null)
        if (result === null) tooMany()
        else announceReplaced(result)
      } else {
        setEditing({ kind: 'new', analysis })
      }
    } catch {
      setPhotoError('Dieses Foto kann der Browser nicht öffnen. Bitte ein Foto im Format JPEG oder PNG wählen.')
    } finally {
      setAnalysing(false)
    }
  }

  function onCameraAppFile(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0]
    // Otherwise choosing the same photo again would not be noticed.
    event.target.value = ''
    if (file) void takePhoto(file, 'camera-app')
  }

  const overlays = (
    <>
      {/* The phone's camera app, where the live camera is not available; a computer opens the file choice. */}
      <input
        ref={cameraAppInput}
        type="file"
        accept="image/jpeg,image/png,image/webp"
        capture="environment"
        tabIndex={-1}
        aria-hidden="true"
        className="sr-only"
        onChange={onCameraAppFile}
      />
      {cameraOpen ? (
        <CameraView
          title={retakeId ? `Seite ${pages.findIndex((page) => page.id === retakeId) + 1} neu aufnehmen` : 'Scannen'}
          full={!retakeId && scan.full}
          pageCount={pages.length}
          lastThumbnail={retakeId ? null : lastThumbnail}
          onCapture={onCapture}
          onClose={() => {
            setCameraOpen(false)
            setRetakeId(null)
          }}
          onState={onCameraState}
          onStats={setLiveStats}
        />
      ) : null}
      {editing?.kind === 'new' ? (
        <CornerEditor
          title="Ecken anpassen"
          source={editing.analysis.source}
          frame={editing.analysis.frame}
          initial={editing.analysis.detected ?? insetQuad(editing.analysis.frame)}
          detected={editing.analysis.detected}
          onApply={(quad) => {
            const result = scan.add(editing.analysis, quad, undefined, { replace: retakeId ?? undefined })
            setRetakeId(null)
            setEditing(null)
            if (result === null) tooMany()
            else announceReplaced(result)
          }}
          onClose={() => {
            setRetakeId(null)
            setEditing(null)
          }}
        />
      ) : null}
      {editedPage ? (
        <CornerEditor
          title={`Seite ${pages.indexOf(editedPage) + 1}: Ecken anpassen`}
          source={editedPage.source}
          frame={editedPage.frame}
          initial={editedPage.quad}
          detected={editedPage.detected}
          onApply={(quad) => {
            scan.adjust(editedPage.id, quad)
            setEditing(null)
          }}
          onRetake={() => retake(editedPage)}
          onClose={() => setEditing(null)}
        />
      ) : null}
    </>
  )

  return {
    liveAvailable,
    /** Why the live camera is not used; null while it is. */
    problem,
    photoError,
    analysing,
    camera,
    liveStats,
    /** Whether the camera view is open (also while taking a page again). */
    cameraOpen,
    startScan,
    retake,
    takePhoto,
    /** Opens the corner view for a photo analysed beforehand; „Übernehmen“ adds it as a page. */
    reviewAnalysis: (analysis: Analysis) => setEditing({ kind: 'new', analysis }),
    editPage: (page: ScanPage) => setEditing({ kind: 'page', id: page.id }),
    overlays,
  }
}

export type ScanControls = ReturnType<typeof useScanControls>
