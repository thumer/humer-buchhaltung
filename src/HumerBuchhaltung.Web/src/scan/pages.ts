// The pages of one scan: taking them in, straightening them (one after the other, so that only
// one large photo is in memory at a time), turning, ordering, removing with undo, and the PDF
// of all of them. Nothing leaves the device.

import { useCallback, useEffect, useReducer, useRef, useState } from 'react'
import type { ScanFilter } from './settings.ts'
import { createScanEngine, type ScanEngine } from './engine.ts'
import { insetQuad, scaleQuad, type Quad, type Size } from './geometry.ts'
import { canvasToBlob, decodeImage, DETECT_SIDE, encodeJpeg, fitWithin, readPixels, releaseCanvas, WORKING_LIMITS } from './image.ts'
import { buildPdf } from './pdf.ts'

/** Where a page came from: the live camera in the page, the camera app of the phone, or a file. */
export type CaptureOrigin = 'live' | 'camera-app' | 'file'

export type Rotation = 0 | 90 | 180 | 270

/**
 * JPEG quality of the stored pages. 0.82 keeps small print sharp; on a page made white by the
 * enhancement an A4 page comes to roughly 300 to 700 KB.
 */
export const PAGE_JPEG_QUALITY = 0.82

/** Quality of the photo kept for adjusting the corners later; never stored in the PDF. */
const SOURCE_JPEG_QUALITY = 0.92

export interface PageTimings {
  /** Decoding the photo and reading its working copy, before straightening. */
  decodeMs?: number
  detectMs?: number
  warpMs?: number
  enhanceMs?: number
  encodeMs?: number
}

/** A photo taken in, with what detection found in it. */
export interface Analysis {
  origin: CaptureOrigin
  /** The photo as taken (a live frame encoded as JPEG); kept to adjust the corners later. */
  source: Blob
  /** Pixel size of the photo as delivered by the camera or the file. */
  captureSize: Size
  /** Size of the working copy; all corners refer to it. */
  frame: Size
  detected: Quad | null
  confidence: number
  timings: PageTimings
}

export interface ScanPage extends Analysis {
  id: string
  quad: Quad
  rotation: Rotation
  status: 'processing' | 'ready' | 'failed'
  result: { blob: Blob; url: string; width: number; height: number } | null
  error: string | null
}

type Action =
  | { type: 'add'; page: ScanPage }
  | { type: 'update'; id: string; patch: Partial<ScanPage> }
  | { type: 'remove'; id: string }
  | { type: 'restore'; page: ScanPage; index: number }
  | { type: 'move'; id: string; delta: -1 | 1 }
  | { type: 'clear' }

function reducer(pages: ScanPage[], action: Action): ScanPage[] {
  switch (action.type) {
    case 'add':
      return [...pages, action.page]
    case 'update':
      return pages.map((page) => (page.id === action.id ? { ...page, ...action.patch } : page))
    case 'remove':
      return pages.filter((page) => page.id !== action.id)
    case 'restore': {
      const next = [...pages]
      next.splice(Math.min(action.index, next.length), 0, action.page)
      return next
    }
    case 'move': {
      const from = pages.findIndex((page) => page.id === action.id)
      const to = from + action.delta
      if (from < 0 || to < 0 || to >= pages.length) return pages
      const next = [...pages]
      ;[next[from], next[to]] = [next[to]!, next[from]!]
      return next
    }
    case 'clear':
      return []
  }
}

export function useScanPages() {
  const [pages, dispatch] = useReducer(reducer, [])
  const [filter, setFilterState] = useState<ScanFilter>('farbe')
  const engineRef = useRef<ScanEngine | null>(null)
  const pagesRef = useRef(pages)
  const filterRef = useRef(filter)
  const queue = useRef<Promise<unknown>>(Promise.resolve())
  const urls = useRef(new Set<string>())
  const alive = useRef(true)
  // Pages added but not yet in the rendered state, so that the queue finds them.
  const pending = useRef(new Map<string, ScanPage>())

  useEffect(() => {
    pagesRef.current = pages
  }, [pages])

  useEffect(() => {
    alive.current = true
    const engine = createScanEngine()
    engineRef.current = engine
    const created = urls.current
    return () => {
      alive.current = false
      engine.dispose()
      engineRef.current = null
      for (const url of created) URL.revokeObjectURL(url)
      created.clear()
    }
  }, [])

  const engine = useCallback(() => {
    if (!engineRef.current) throw new Error('The scan engine is not running.')
    return engineRef.current
  }, [])

  /** Runs one task after the other: only one large photo is in memory at a time. */
  const enqueue = useCallback(<T>(task: () => Promise<T>): Promise<T> => {
    const next = queue.current.then(task, task)
    queue.current = next.catch(() => undefined)
    return next
  }, [])

  /** Straightens a page from its photo and stores the result. */
  const render = useCallback(
    (id: string, pixels?: HTMLCanvasElement) =>
      enqueue(async () => {
        const page = pagesRef.current.find((candidate) => candidate.id === id) ?? pending.current.get(id)
        if (!page || !alive.current) {
          if (pixels) releaseCanvas(pixels)
          return
        }
        try {
          const decodeStarted = performance.now()
          const image = pixels ?? (await decodeImage(page.source))
          const working = readPixels(image, page.frame)
          if (pixels) releaseCanvas(pixels)
          const decodeMs = performance.now() - decodeStarted
          const { page: straight, warpMs, enhanceMs } = await engine().process(working, page.quad, filterRef.current)
          const encodeStarted = performance.now()
          const blob = await encodeJpeg(straight, PAGE_JPEG_QUALITY)
          const encodeMs = performance.now() - encodeStarted
          if (!alive.current) return
          const url = URL.createObjectURL(blob)
          urls.current.add(url)
          const previous = pagesRef.current.find((candidate) => candidate.id === id)?.result
          if (previous) {
            URL.revokeObjectURL(previous.url)
            urls.current.delete(previous.url)
          }
          dispatch({
            type: 'update',
            id,
            patch: {
              status: 'ready',
              error: null,
              result: { blob, url, width: straight.width, height: straight.height },
              // The times of the latest straightening; detection keeps its time from the capture.
              timings: { ...page.timings, decodeMs, warpMs, enhanceMs, encodeMs },
            },
          })
        } catch (error) {
          if (alive.current) dispatch({ type: 'update', id, patch: { status: 'failed', error: error instanceof Error ? error.message : String(error) } })
        } finally {
          pending.current.delete(id)
        }
      }),
    [engine, enqueue],
  )

  const add = useCallback(
    (analysis: Analysis, quad: Quad, pixels?: HTMLCanvasElement) => {
      const page: ScanPage = { ...analysis, id: crypto.randomUUID(), quad, rotation: 0, status: 'processing', result: null, error: null }
      pending.current.set(page.id, page)
      dispatch({ type: 'add', page })
      void render(page.id, pixels)
      return page.id
    },
    [render],
  )

  /** Detection on a photo file, for the corner view that follows. */
  const analyseFile = useCallback(
    (file: Blob, origin: CaptureOrigin): Promise<Analysis> =>
      enqueue(async () => {
        const image = await decodeImage(file)
        const captureSize = { width: image.naturalWidth, height: image.naturalHeight }
        const frame = fitWithin(captureSize, WORKING_LIMITS.maxSide, WORKING_LIMITS.maxArea)
        const small = readPixels(image, fitWithin(captureSize, DETECT_SIDE))
        const smallWidth = small.width
        const { result, ms } = await engine().detect(small)
        const detected = result.quad ? scaleQuad(result.quad, frame.width / smallWidth) : null
        return { origin, source: file, captureSize, frame, detected, confidence: result.confidence, timings: { detectMs: ms } }
      }),
    [engine, enqueue],
  )

  /**
   * A frame of the live camera: detection runs once more on the full frame (sharper than the
   * small preview copy), the outline from the preview stands in if it finds nothing.
   */
  const addFrame = useCallback(
    async (canvas: HTMLCanvasElement, preview: Quad | null) => {
      const captureSize = { width: canvas.width, height: canvas.height }
      const frame = fitWithin(captureSize, WORKING_LIMITS.maxSide, WORKING_LIMITS.maxArea)
      const small = readPixels(canvas, fitWithin(captureSize, DETECT_SIDE))
      const smallWidth = small.width
      // The photo is kept as JPEG for adjusting the corners later; encoding it need not hold up detection.
      const [source, { result, ms }] = await Promise.all([
        canvasToBlob(canvas, 'image/jpeg', SOURCE_JPEG_QUALITY),
        enqueue(() => engine().detect(small)),
      ])
      const detected = result.quad
        ? scaleQuad(result.quad, frame.width / smallWidth)
        : preview
          ? scaleQuad(preview, frame.width / captureSize.width)
          : null
      const analysis: Analysis = { origin: 'live', source, captureSize, frame, detected, confidence: result.confidence, timings: { detectMs: ms } }
      return add(analysis, detected ?? insetQuad(frame), canvas)
    },
    [add, engine, enqueue],
  )

  const adjust = useCallback(
    (id: string, quad: Quad) => {
      dispatch({ type: 'update', id, patch: { quad, status: 'processing' } })
      pagesRef.current = pagesRef.current.map((page) => (page.id === id ? { ...page, quad } : page))
      void render(id)
    },
    [render],
  )

  const rotate = useCallback((id: string) => {
    const page = pagesRef.current.find((candidate) => candidate.id === id)
    if (page) dispatch({ type: 'update', id, patch: { rotation: ((page.rotation + 90) % 360) as Rotation } })
  }, [])

  const move = useCallback((id: string, delta: -1 | 1) => dispatch({ type: 'move', id, delta }), [])

  /** Removes a page and returns how to bring it back. Its result stays in memory until the page is left. */
  const remove = useCallback((id: string) => {
    const index = pagesRef.current.findIndex((page) => page.id === id)
    const page = pagesRef.current[index]
    if (!page) return () => undefined
    dispatch({ type: 'remove', id })
    return () => dispatch({ type: 'restore', page, index })
  }, [])

  const setFilter = useCallback(
    (next: ScanFilter) => {
      setFilterState(next)
      filterRef.current = next
      for (const page of pagesRef.current) {
        dispatch({ type: 'update', id: page.id, patch: { status: 'processing' } })
        void render(page.id)
      }
    },
    [render],
  )

  return { pages, filter, setFilter, analyseFile, add, addFrame, adjust, rotate, move, remove, inWorker: () => engineRef.current?.inWorker() ?? false }
}

export interface PdfResult {
  blob: Blob
  url: string
  pages: number
  ms: number
}

/** The PDF of all finished pages, rebuilt whenever they change; null while there is none or a page is still in work. */
export function usePdf(pages: readonly ScanPage[]): PdfResult | null {
  const [pdf, setPdf] = useState<PdfResult | null>(null)
  const ready = pages.length > 0 && pages.every((page) => page.status === 'ready' && page.result)
  const key = ready ? pages.map((page) => `${page.result!.url}:${page.rotation}`).join('|') : ''

  useEffect(() => {
    if (!key) return
    let cancelled = false
    let url: string | null = null
    const started = performance.now()
    Promise.all(pages.map(async (page) => ({ jpeg: new Uint8Array(await page.result!.blob.arrayBuffer()), rotation: page.rotation })))
      .then((parts) => {
        if (cancelled) return
        const blob = buildPdf(parts, new Date())
        url = URL.createObjectURL(blob)
        setPdf({ blob, url, pages: parts.length, ms: performance.now() - started })
      })
      .catch(() => setPdf(null))
    return () => {
      cancelled = true
      if (url) URL.revokeObjectURL(url)
      setPdf(null)
    }
    // `key` stands for the finished pages and their rotation.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])

  return key ? pdf : null
}
