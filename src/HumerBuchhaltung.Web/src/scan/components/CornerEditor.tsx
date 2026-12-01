import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { FullScreen } from '../../ui/FullScreen.tsx'
import { insetQuad, isConvex, type Point, type Quad, type Size } from '../geometry.ts'

const CORNER_NAMES = ['oben links', 'oben rechts', 'unten rechts', 'unten links'] as const

/** Reach of a corner for a thumb, in CSS pixels; the visible handle is smaller. */
const GRAB_RADIUS = 44
const HANDLE_RADIUS = 13
const LOUPE_SIZE = 132
const LOUPE_ZOOM = 3

/**
 * The photo with the four corners of the sheet, each draggable with finger or mouse, or
 * movable with the arrow keys after Tab (Shift for larger steps). While a corner moves, a
 * magnifier in the upper corner shows it enlarged, because the finger covers it.
 */
export function CornerEditor({
  title,
  source,
  frame,
  initial,
  detected,
  onApply,
  onRetake,
  onClose,
}: {
  title: string
  source: Blob
  /** Size of the working copy the corners refer to. */
  frame: Size
  initial: Quad
  detected: Quad | null
  onApply: (quad: Quad) => void
  /** Offers „Neu aufnehmen“: the page is taken again with the camera, in the same place. */
  onRetake?: () => void
  onClose: () => void
}) {
  const [quad, setQuad] = useState<Quad>(initial)
  const [image, setImage] = useState<HTMLImageElement | null>(null)
  const [failed, setFailed] = useState(false)
  const [area, setArea] = useState<Size | null>(null)
  const [active, setActive] = useState<number | null>(null)
  const [focused, setFocused] = useState<number | null>(null)
  const svgRef = useRef<SVGSVGElement>(null)
  const loupeRef = useRef<HTMLCanvasElement>(null)
  const drag = useRef<{ index: number; offset: Point } | null>(null)

  // The photo, decoded once; its address is given back when the view closes.
  useEffect(() => {
    const url = URL.createObjectURL(source)
    const element = new Image()
    let cancelled = false
    element.src = url
    element
      .decode()
      .then(() => !cancelled && setImage(element))
      .catch(() => !cancelled && setFailed(true))
    return () => {
      cancelled = true
      URL.revokeObjectURL(url)
    }
  }, [source])

  // A callback ref: the full-screen view mounts its content a moment after this component.
  const observeArea = useCallback((element: HTMLDivElement | null) => {
    if (!element) return
    const observer = new ResizeObserver(() => setArea({ width: element.clientWidth, height: element.clientHeight }))
    observer.observe(element)
    return () => observer.disconnect()
  }, [])

  // The photo as large as it fits; `scale` converts pixels of the working copy to CSS pixels.
  const scale = area ? Math.min(area.width / frame.width, area.height / frame.height) : 0
  const display = { width: frame.width * scale, height: frame.height * scale }
  const shown = active ?? focused

  useEffect(() => {
    const canvas = loupeRef.current
    if (shown === null || !canvas || !image || scale === 0) return
    drawLoupe(canvas, image, frame, quad, shown, scale)
  }, [shown, quad, image, frame, scale])

  function toFrame(event: PointerEvent): Point {
    const rect = svgRef.current!.getBoundingClientRect()
    return { x: ((event.clientX - rect.left) / rect.width) * frame.width, y: ((event.clientY - rect.top) / rect.height) * frame.height }
  }

  function moveCorner(index: number, to: Point) {
    const clamped = { x: Math.min(frame.width, Math.max(0, to.x)), y: Math.min(frame.height, Math.max(0, to.y)) }
    setQuad((current) => current.map((corner, i) => (i === index ? clamped : corner)) as unknown as Quad)
  }

  function onPointerDown(event: PointerEvent<SVGSVGElement>) {
    const point = toFrame(event)
    // The nearest corner within reach of a thumb, so that it need not be hit exactly.
    let nearest = -1
    let best = GRAB_RADIUS / scale
    quad.forEach((corner, i) => {
      const d = Math.hypot(corner.x - point.x, corner.y - point.y)
      if (d < best) {
        best = d
        nearest = i
      }
    })
    if (nearest < 0) return
    event.preventDefault()
    event.currentTarget.setPointerCapture(event.pointerId)
    // The corner keeps its distance to the finger instead of jumping under it.
    drag.current = { index: nearest, offset: { x: quad[nearest]!.x - point.x, y: quad[nearest]!.y - point.y } }
    setActive(nearest)
  }

  function onPointerMove(event: PointerEvent<SVGSVGElement>) {
    if (!drag.current) return
    const point = toFrame(event)
    moveCorner(drag.current.index, { x: point.x + drag.current.offset.x, y: point.y + drag.current.offset.y })
  }

  function endDrag() {
    drag.current = null
    setActive(null)
  }

  function onKeyDown(event: KeyboardEvent, index: number) {
    const step = (event.shiftKey ? 10 : 1) / scale
    const delta = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[event.key]
    if (!delta) return
    event.preventDefault()
    moveCorner(index, { x: quad[index]!.x + delta[0]!, y: quad[index]!.y + delta[1]! })
  }

  const convex = isConvex(quad)
  const points = quad.map((p) => `${p.x},${p.y}`).join(' ')
  const loupeLeft = shown !== null && quad[shown]!.x > frame.width / 2

  return (
    <FullScreen
      title={title}
      description="Die vier Ecken des Belegs auf dem Foto. Mit dem Finger oder der Maus ziehen, oder mit Tab wählen und mit den Pfeiltasten verschieben."
      onClose={onClose}
      actions={
        <div className="mx-auto grid max-w-3xl gap-3">
          {!convex ? <Notice kind="warning">Die Ecken überkreuzen sich. Bitte so ziehen, dass ein Viereck entsteht.</Notice> : null}
          <div className="flex flex-wrap gap-2 max-sm:[&>*]:flex-1">
            {detected ? (
              <Button size="sm" onClick={() => setQuad(detected)}>
                Erkannte Ecken
              </Button>
            ) : null}
            <Button size="sm" onClick={() => setQuad(insetQuad(frame, 0))}>
              Ganzes Bild
            </Button>
            {onRetake ? (
              <Button size="sm" onClick={onRetake}>
                Neu aufnehmen
              </Button>
            ) : null}
            <Button variant="primary" className="sm:ml-auto" disabled={!convex} onClick={() => onApply(quad)}>
              Übernehmen
            </Button>
          </div>
        </div>
      }
    >
      <div className="flex h-full flex-col gap-2 px-3 pb-3 sm:px-6">
        <p className="text-sm text-ink-muted">
          {detected ? 'Kanten erkannt. Passt der Rahmen nicht genau, die Ecken nachziehen.' : 'Keine Kanten gefunden. Bitte die Ecken auf die Ecken des Belegs ziehen.'}
        </p>
        <div ref={observeArea} className="relative min-h-0 flex-1">
          {failed ? (
            <Notice kind="error">Dieses Foto kann der Browser nicht öffnen. Bitte ein JPEG- oder PNG-Foto wählen.</Notice>
          ) : !image || scale === 0 ? (
            <Loading>Foto wird geladen …</Loading>
          ) : (
            <div className="absolute top-1/2 left-1/2 -translate-x-1/2 -translate-y-1/2" style={{ width: display.width, height: display.height }}>
              <img src={image.src} alt="Foto des Belegs" className="size-full select-none" draggable={false} />
              <svg
                ref={svgRef}
                viewBox={`0 0 ${frame.width} ${frame.height}`}
                className="absolute inset-0 size-full touch-none"
                onPointerDown={onPointerDown}
                onPointerMove={onPointerMove}
                onPointerUp={endDrag}
                onPointerCancel={endDrag}
              >
                {/* Dims what will be cut away. */}
                <path
                  d={`M0 0H${frame.width}V${frame.height}H0Z M${points.replaceAll(' ', ' L')}Z`}
                  fillRule="evenodd"
                  className="fill-overlay"
                />
                <polygon points={points} vectorEffect="non-scaling-stroke" strokeWidth={2.5} className="fill-none stroke-accent" />
                {quad.map((corner, i) => (
                  <g
                    key={i}
                    tabIndex={0}
                    role="button"
                    aria-label={`Ecke ${CORNER_NAMES[i]}, mit den Pfeiltasten verschieben`}
                    onKeyDown={(event) => onKeyDown(event, i)}
                    onFocus={() => setFocused(i)}
                    onBlur={() => setFocused(null)}
                    className="cursor-grab outline-none"
                  >
                    <circle cx={corner.x} cy={corner.y} r={GRAB_RADIUS / scale} className="fill-transparent" />
                    {focused === i ? <circle cx={corner.x} cy={corner.y} r={(HANDLE_RADIUS + 6) / scale} strokeWidth={3 / scale} className="fill-none stroke-focus" /> : null}
                    <circle
                      cx={corner.x}
                      cy={corner.y}
                      r={(active === i ? HANDLE_RADIUS + 3 : HANDLE_RADIUS) / scale}
                      strokeWidth={3 / scale}
                      className="fill-accent/35 stroke-surface"
                    />
                  </g>
                ))}
              </svg>
            </div>
          )}
          {shown !== null && image ? (
            <canvas
              ref={loupeRef}
              aria-hidden="true"
              className={`pointer-events-none absolute top-0 rounded-full border-4 border-surface shadow-xl ${loupeLeft ? 'left-0' : 'right-0'}`}
              style={{ width: LOUPE_SIZE, height: LOUPE_SIZE }}
            />
          ) : null}
        </div>
      </div>
    </FullScreen>
  )
}

/** Draws the surroundings of one corner, enlarged, with a cross on the corner and the two sides meeting there. */
function drawLoupe(canvas: HTMLCanvasElement, image: HTMLImageElement, frame: Size, quad: Quad, index: number, scale: number) {
  const ratio = window.devicePixelRatio || 1
  const size = Math.round(LOUPE_SIZE * ratio)
  if (canvas.width !== size) {
    canvas.width = size
    canvas.height = size
  }
  const ctx = canvas.getContext('2d')
  if (!ctx) return
  const corner = quad[index]!
  // Pixels of the working copy shown across the magnifier, and their size in the photo itself.
  const span = LOUPE_SIZE / (scale * LOUPE_ZOOM)
  const toImage = image.naturalWidth / frame.width
  const styles = getComputedStyle(document.documentElement)
  // Beyond the edge of the photo the magnifier is dark, like the camera.
  ctx.fillStyle = styles.getPropertyValue('--camera').trim() || '#000'
  ctx.fillRect(0, 0, size, size)
  ctx.imageSmoothingQuality = 'high'
  ctx.drawImage(image, (corner.x - span / 2) * toImage, (corner.y - span / 2) * toImage, span * toImage, span * toImage, 0, 0, size, size)

  const map = (p: Point) => ({ x: ((p.x - corner.x) / span + 0.5) * size, y: ((p.y - corner.y) / span + 0.5) * size })
  ctx.lineWidth = 2 * ratio
  ctx.strokeStyle = styles.getPropertyValue('--camera-outline').trim() || '#5ec4aa'
  ctx.beginPath()
  const previous = map(quad[(index + 3) % 4]!)
  const next = map(quad[(index + 1) % 4]!)
  ctx.moveTo(previous.x, previous.y)
  ctx.lineTo(size / 2, size / 2)
  ctx.lineTo(next.x, next.y)
  ctx.stroke()
  ctx.strokeStyle = styles.getPropertyValue('--camera-ink').trim() || '#fff'
  ctx.lineWidth = 1.5 * ratio
  ctx.beginPath()
  ctx.moveTo(size / 2, size / 2 - 14 * ratio)
  ctx.lineTo(size / 2, size / 2 + 14 * ratio)
  ctx.moveTo(size / 2 - 14 * ratio, size / 2)
  ctx.lineTo(size / 2 + 14 * ratio, size / 2)
  ctx.stroke()
}
