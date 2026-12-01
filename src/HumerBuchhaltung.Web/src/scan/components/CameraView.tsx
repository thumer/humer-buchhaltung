import { Flashlight, FlashlightOff } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { cx } from '../../ui/cx.ts'
import { FullScreen } from '../../ui/FullScreen.tsx'
import { createAutoCapture, fingerprint } from '../autoCapture.ts'
import { useCamera, type CameraState } from '../camera.ts'
import { MAX_PAGES } from '../pageList.ts'
import { FOUND_THRESHOLD } from '../settings.ts'
import { createScanEngine } from '../engine.ts'
import { scaleQuad, type Quad, type Size } from '../geometry.ts'
import { fitWithin, grabFrame, readPixels } from '../image.ts'

/** Size of the copy of each camera frame that detection looks at while the camera runs. */
const PREVIEW_SIDE = 480

export interface LiveStats {
  /** Mean time of one detection on the preview copy. */
  detectMs: number
  /** Detections per second actually reached. */
  rate: number
}

/**
 * The camera over the whole screen, like a scanning app: the outline of the sheet is drawn on
 * the live picture; once it stands still for a moment the picture is taken by itself (can be
 * switched off), or by the round button. The camera keeps running for the next page until
 * „Fertig“. Closing the view or leaving the page stops the camera.
 */
export function CameraView({
  title = 'Scannen',
  full = false,
  pageCount,
  lastThumbnail,
  onCapture,
  onClose,
  onState,
  onStats,
}: {
  title?: string
  /** No further page fits into the scan: the shutter rests and the hint says why. */
  full?: boolean
  pageCount: number
  lastThumbnail: string | null
  /** A full-resolution frame (the receiver releases the canvas) and the outline seen in the preview. */
  onCapture: (frame: HTMLCanvasElement, preview: Quad | null, automatic: boolean) => void
  onClose: () => void
  onState: (state: CameraState) => void
  onStats: (stats: LiveStats) => void
}) {
  const { videoRef, attachVideo, state, setTorch } = useCamera(true)
  const [outline, setOutline] = useState<{ quad: Quad | null; frame: Size } | null>(null)
  const [progress, setProgress] = useState(0)
  const [waiting, setWaiting] = useState(false)
  const [automatic, setAutomatic] = useState(true)
  const [flash, setFlash] = useState(0)
  const automaticRef = useRef(automatic)
  const fullRef = useRef(full)
  const outlineRef = useRef<Quad | null>(null)
  const [autoCapture] = useState(createAutoCapture)
  const manualCapture = useRef<() => void>(() => undefined)
  const callbacks = useRef({ onCapture, onState, onStats })

  useEffect(() => {
    callbacks.current = { onCapture, onState, onStats }
  })

  useEffect(() => {
    automaticRef.current = automatic
    fullRef.current = full
  }, [automatic, full])

  useEffect(() => {
    callbacks.current.onState(state)
  }, [state])

  const live = state.status === 'live'

  useEffect(() => {
    if (!live) return
    const engine = createScanEngine()
    let stopped = false
    let timer: ReturnType<typeof setTimeout> | undefined
    let count = 0
    let total = 0
    let since = performance.now()

    const take = (quad: Quad | null, isAutomatic: boolean) => {
      const video = videoRef.current
      if (!video || video.videoWidth === 0) return
      callbacks.current.onCapture(grabFrame(video), quad, isAutomatic)
      setFlash((n) => n + 1)
    }
    manualCapture.current = () => {
      const video = videoRef.current
      if (!video || video.videoWidth === 0 || fullRef.current) return
      const small = readPixels(video, fitWithin({ width: video.videoWidth, height: video.videoHeight }, 64))
      autoCapture.captured(outlineRef.current, fingerprint(small))
      take(outlineRef.current, false)
    }

    const tick = async () => {
      const video = videoRef.current
      if (video && video.readyState >= 2 && video.videoWidth > 0) {
        const frame = { width: video.videoWidth, height: video.videoHeight }
        const size = fitWithin(frame, PREVIEW_SIDE)
        const pixels = readPixels(video, size)
        const print = fingerprint(pixels)
        try {
          const { result, ms } = await engine.detect(pixels, { searchSize: 360, refineSize: PREVIEW_SIDE })
          if (stopped) return
          const quad = result.quad && result.confidence >= FOUND_THRESHOLD ? scaleQuad(result.quad, frame.width / size.width) : null
          outlineRef.current = quad
          setOutline({ quad, frame })
          if (automaticRef.current && !fullRef.current) {
            const status = autoCapture.update(quad, frame, print, performance.now())
            setProgress(status.progress)
            setWaiting(status.waiting)
            if (status.fire) take(quad, true)
          } else {
            setProgress(0)
            setWaiting(false)
          }
          count++
          total += ms
          if (performance.now() - since > 1000) {
            callbacks.current.onStats({ detectMs: total / count, rate: (count * 1000) / (performance.now() - since) })
            count = 0
            total = 0
            since = performance.now()
          }
        } catch {
          if (stopped) return
        }
      }
      if (!stopped) timer = setTimeout(tick, 40)
    }
    void tick()
    return () => {
      stopped = true
      clearTimeout(timer)
      engine.dispose()
      manualCapture.current = () => undefined
    }
  }, [live, videoRef, autoCapture])

  const quad = outline?.quad ?? null
  const hint =
    state.status === 'starting'
      ? 'Kamera wird gestartet …'
      : state.status === 'failed'
        ? 'Die Kamera ist nicht verfügbar.'
        : full
          ? `Mehr als ${MAX_PAGES} Seiten passen nicht in einen Scan. Bitte „Fertig“ tippen und ablegen.`
          : waiting
          ? 'Aufgenommen. Nächste Seite hinlegen.'
          : !quad
            ? 'Beleg ganz ins Bild halten'
            : automatic
              ? progress > 0.3
                ? 'Ruhig halten …'
                : 'Beleg erkannt'
              : 'Beleg erkannt – auslösen'

  return (
    <FullScreen
      tone="camera"
      title={title}
      description="Kamerabild mit dem erkannten Umriss des Belegs. Der runde Knopf unten nimmt die Seite auf."
      onClose={onClose}
      headerEnd={
        <>
          {live && state.torch !== null ? (
            <button
              type="button"
              aria-pressed={state.torch}
              aria-label="Licht"
              onClick={() => void setTorch(!state.torch)}
              className="grid size-11 place-items-center rounded-control hover:bg-camera-ink/15 focus-visible:outline-camera-ink"
            >
              {state.torch ? <Flashlight aria-hidden="true" className="size-6" /> : <FlashlightOff aria-hidden="true" className="size-6" />}
            </button>
          ) : null}
          <button
            type="button"
            aria-pressed={automatic}
            onClick={() => setAutomatic((on) => !on)}
            className={cx(
              'min-h-11 rounded-full px-4 font-semibold focus-visible:outline-camera-ink',
              automatic ? 'bg-camera-ink text-camera' : 'border border-camera-ink/60 hover:bg-camera-ink/15',
            )}
          >
            Automatisch
          </button>
        </>
      }
      actions={
        <div className="mx-auto grid max-w-md grid-cols-[1fr_auto_1fr] items-center gap-4">
          <div className="justify-self-start">
            {lastThumbnail ? (
              <button
                type="button"
                onClick={onClose}
                aria-label={`${pageCount} ${pageCount === 1 ? 'Seite' : 'Seiten'} aufgenommen, zur Übersicht`}
                className="relative block size-14 overflow-hidden rounded-control border-2 border-camera-ink/80 focus-visible:outline-camera-ink"
              >
                <img src={lastThumbnail} alt="" className="size-full object-cover" />
                <span className="absolute right-0.5 bottom-0.5 rounded-full bg-camera px-1.5 text-xs font-semibold tabular-nums">{pageCount}</span>
              </button>
            ) : (
              <span className="text-sm text-camera-ink/75 tabular-nums">{pageCount > 0 ? `${pageCount} aufgenommen` : null}</span>
            )}
          </div>
          <button
            type="button"
            onClick={() => manualCapture.current()}
            disabled={!live || full}
            aria-label="Seite aufnehmen"
            className="relative grid size-20 place-items-center rounded-full focus-visible:outline-camera-ink disabled:opacity-40"
          >
            <svg viewBox="0 0 80 80" aria-hidden="true" className="absolute inset-0 size-full -rotate-90">
              <circle cx="40" cy="40" r="36" className="fill-none stroke-camera-ink/40" strokeWidth="4" />
              <circle
                cx="40"
                cy="40"
                r="36"
                className="fill-none stroke-camera-outline transition-[stroke-dashoffset] duration-100"
                strokeWidth="4"
                strokeDasharray={2 * Math.PI * 36}
                strokeDashoffset={2 * Math.PI * 36 * (1 - progress)}
              />
            </svg>
            <span className="size-15 rounded-full bg-camera-ink" />
          </button>
          <button
            type="button"
            onClick={onClose}
            className="min-h-11 justify-self-end rounded-control px-3 font-semibold hover:bg-camera-ink/15 focus-visible:outline-camera-ink"
          >
            Fertig
          </button>
        </div>
      }
    >
      <video ref={attachVideo} playsInline muted autoPlay className="absolute inset-0 size-full object-contain" />
      {outline ? (
        <svg
          viewBox={`0 0 ${outline.frame.width} ${outline.frame.height}`}
          preserveAspectRatio="xMidYMid meet"
          aria-hidden="true"
          className="pointer-events-none absolute inset-0 size-full"
        >
          {quad ? (
            <polygon
              points={quad.map((p) => `${p.x},${p.y}`).join(' ')}
              vectorEffect="non-scaling-stroke"
              strokeWidth={3}
              strokeLinejoin="round"
              className={cx('stroke-camera-outline', waiting ? 'fill-camera-outline/10' : 'fill-camera-outline/25')}
            />
          ) : null}
        </svg>
      ) : null}
      {flash > 0 ? <div key={flash} aria-hidden="true" className="pointer-events-none absolute inset-0 animate-[scan-flash_350ms_ease-out_forwards] bg-camera-ink motion-reduce:hidden" /> : null}
      <p role="status" className="absolute inset-x-0 bottom-3 mx-auto w-fit max-w-[90%] rounded-full bg-camera/70 px-4 py-2 text-center font-medium">
        {hint}
      </p>
    </FullScreen>
  )
}
