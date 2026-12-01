// The pages of one scan: taking them in, straightening them (one after the other, so that only
// one large photo is in memory at a time), turning, ordering, taking one again, removing with
// undo, keeping them on the device until they are stored (draftStore.ts), and the PDF of all of
// them. Nothing leaves the device here; storing the PDF is up to the screen.

import { useCallback, useEffect, useReducer, useRef, useState } from 'react'
import { deleteDraft, draftStorageAvailable, loadDraft, saveDraft, type CaptureOrigin, type StoredPage } from './draftStore.ts'
import { createScanEngine, type ScanEngine } from './engine.ts'
import { insetQuad, scaleQuad, type Quad, type Size } from './geometry.ts'
import { canvasToBlob, decodeImage, DETECT_SIDE, encodeJpeg, fitWithin, readPixels, releaseCanvas, WORKING_LIMITS } from './image.ts'
import { MAX_PAGES, reducePages, rotateClockwise, type PageAction, type Rotation } from './pageList.ts'
import { buildPdf } from './pdf.ts'
import { scanFileName } from './save.ts'
import type { ScanFilter } from './settings.ts'

export type { CaptureOrigin } from './draftStore.ts'
export type { Rotation } from './pageList.ts'

/**
 * JPEG quality of the stored pages. At 0.85 the edges of small print stay clean (at 0.8 and
 * below, rings appear around thin strokes of thermal print); a page made white by the
 * enhancement comes to roughly 0.3 to 1 MB at 5 megapixels, so that 20 pages stay below the
 * 25 MB the server takes.
 */
export const PAGE_JPEG_QUALITY = 0.85

/** Quality of the photo kept for adjusting the corners later; never stored in the PDF. */
const SOURCE_JPEG_QUALITY = 0.92

/** How long a removed page's picture stays in memory for „Rückgängig“ before it is released. */
const RELEASE_AFTER_MS = 60_000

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
  /** Brightness of the paper before enhancement; see quality.ts. */
  paperLevel: number | null
}

/**
 * Whether the pages survive a reload: `off` without a draft key, `on` while they are kept on
 * the device, `unavailable` when the browser refused (private mode, storage full); the screen
 * then warns before the page is left.
 */
export type DraftPersistence = 'off' | 'on' | 'unavailable'

export interface RestoredDraft {
  count: number
  createdAt: number
}

function toStored(page: ScanPage, draftKey: string): StoredPage {
  return {
    id: page.id,
    draftKey,
    origin: page.origin,
    source: page.source,
    captureSize: page.captureSize,
    frame: page.frame,
    detected: page.detected,
    confidence: page.confidence,
    quad: page.quad,
    rotation: page.rotation,
    result: page.status === 'ready' && page.result ? { blob: page.result.blob, width: page.result.width, height: page.result.height } : null,
    paperLevel: page.paperLevel,
  }
}

const reducer = (pages: readonly ScanPage[], action: PageAction<ScanPage>) => reducePages(pages, action)

/**
 * @param options.draftKey keeps the pages on this device until they are stored or discarded
 *   (see draftStore.ts); without it they live as long as the screen.
 */
export function useScanPages({ draftKey = null }: { draftKey?: string | null } = {}) {
  const [pages, dispatch] = useReducer(reducer, [])
  const [filter, setFilterState] = useState<ScanFilter>('farbe')
  const [createdAt, setCreatedAt] = useState<number | null>(null)
  const [loading, setLoading] = useState(() => draftKey !== null && draftStorageAvailable())
  const [restored, setRestored] = useState<RestoredDraft | null>(null)
  const [persistence, setPersistence] = useState<DraftPersistence>(draftKey === null ? 'off' : draftStorageAvailable() ? 'on' : 'unavailable')
  const engineRef = useRef<ScanEngine | null>(null)
  const pagesRef = useRef<readonly ScanPage[]>(pages)
  const filterRef = useRef(filter)
  const queue = useRef<Promise<unknown>>(Promise.resolve())
  const urls = useRef(new Set<string>())
  const alive = useRef(true)
  // Pages added but not yet in the rendered state, so that the queue finds them.
  const pending = useRef(new Map<string, ScanPage>())
  // Page objects as last written to the draft; a change makes a new object (see reducePages).
  // A page that left the list is forgotten here, so that „Rückgängig“ writes it again.
  const saved = useRef(new Set<ScanPage>())
  const saving = useRef<{ running: boolean; again: boolean }>({ running: false, again: false })
  const releaseTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)

  useEffect(() => {
    pagesRef.current = pages
  }, [pages])

  useEffect(() => {
    alive.current = true
    const created = urls.current
    return () => {
      alive.current = false
      engineRef.current?.dispose()
      engineRef.current = null
      clearTimeout(releaseTimer.current)
      for (const url of created) URL.revokeObjectURL(url)
      created.clear()
    }
  }, [])

  /** The worker, started at the first page and stopped with the screen or after `clear`. */
  const engine = useCallback(() => {
    if (!alive.current) throw new Error('The scan has been closed.')
    engineRef.current ??= createScanEngine()
    return engineRef.current
  }, [])

  const createUrl = useCallback((blob: Blob) => {
    const url = URL.createObjectURL(blob)
    urls.current.add(url)
    return url
  }, [])

  /** Releases the pictures of pages that are gone: removed, discarded, or replaced by a new straightening. */
  const releaseUnused = useCallback(() => {
    const inUse = new Set(pagesRef.current.map((page) => page.result?.url))
    for (const url of urls.current) {
      if (!inUse.has(url)) {
        URL.revokeObjectURL(url)
        urls.current.delete(url)
      }
    }
  }, [])

  const scheduleRelease = useCallback(() => {
    clearTimeout(releaseTimer.current)
    releaseTimer.current = setTimeout(releaseUnused, RELEASE_AFTER_MS)
  }, [releaseUnused])

  /** A page brought back by „Rückgängig“ gets a new address for its picture if the old one was released. */
  const revive = useCallback(
    (page: ScanPage): ScanPage => (page.result && !urls.current.has(page.result.url) ? { ...page, result: { ...page.result, url: createUrl(page.result.blob) } } : page),
    [createUrl],
  )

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
          pending.current.delete(id)
          return
        }
        try {
          const decodeStarted = performance.now()
          const image = pixels ?? (await decodeImage(page.source))
          const working = readPixels(image, page.frame)
          if (pixels) releaseCanvas(pixels)
          const decodeMs = performance.now() - decodeStarted
          const { page: straight, paperLevel, warpMs, enhanceMs } = await engine().process(working, page.quad, filterRef.current)
          const encodeStarted = performance.now()
          const blob = await encodeJpeg(straight, PAGE_JPEG_QUALITY)
          const encodeMs = performance.now() - encodeStarted
          if (!alive.current) return
          const url = createUrl(blob)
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
              paperLevel,
              result: { blob, url, width: straight.width, height: straight.height },
              // The times of the latest straightening; detection keeps its time from the capture.
              timings: { ...page.timings, decodeMs, warpMs, enhanceMs, encodeMs },
            },
          })
        } catch (error) {
          if (pixels) releaseCanvas(pixels)
          if (alive.current) dispatch({ type: 'update', id, patch: { status: 'failed', error: error instanceof Error ? error.message : String(error) } })
        } finally {
          pending.current.delete(id)
        }
      }),
    [createUrl, engine, enqueue],
  )

  const createdAtRef = useRef(createdAt)
  useEffect(() => {
    createdAtRef.current = createdAt
  }, [createdAt])

  // Brings back the pages of an earlier visit that were not stored.
  useEffect(() => {
    if (draftKey === null || !draftStorageAvailable()) return
    let cancelled = false
    loadDraft(draftKey, Date.now())
      .then((found) => {
        if (cancelled || !found) return
        const restoredPages = found.pages.map(
          (stored): ScanPage => ({
            id: stored.id,
            origin: stored.origin,
            source: stored.source,
            captureSize: stored.captureSize,
            frame: stored.frame,
            detected: stored.detected,
            confidence: stored.confidence,
            timings: {},
            quad: stored.quad,
            rotation: stored.rotation,
            status: stored.result ? 'ready' : 'processing',
            result: stored.result ? { ...stored.result, url: createUrl(stored.result.blob) } : null,
            error: null,
            paperLevel: stored.paperLevel,
          }),
        )
        for (const page of restoredPages) saved.current.add(page)
        pagesRef.current = restoredPages
        dispatch({ type: 'set', pages: restoredPages })
        setFilterState(found.draft.filter)
        filterRef.current = found.draft.filter
        setCreatedAt(found.draft.createdAt)
        setRestored({ count: restoredPages.length, createdAt: found.draft.createdAt })
        for (const page of restoredPages) if (!page.result) void render(page.id)
      })
      .catch(() => {
        if (!cancelled) setPersistence('unavailable')
      })
      .finally(() => {
        if (!cancelled) setLoading(false)
      })
    return () => {
      cancelled = true
    }
  }, [draftKey, createUrl, render])

  // Keeps the draft in step with every change. Writes run one at a time; changes made meanwhile
  // are written right after. Only pages that changed are written again.
  const writeDraft = useCallback(() => {
    if (draftKey === null) return
    const state = saving.current
    if (state.running) {
      state.again = true
      return
    }
    state.running = true
    const write = (): Promise<void> => {
      const current = pagesRef.current
      const changed = current.filter((page) => !saved.current.has(page))
      const draft = {
        key: draftKey,
        createdAt: createdAtRef.current ?? Date.now(),
        updatedAt: Date.now(),
        filter: filterRef.current,
        pageIds: current.map((page) => page.id),
      }
      return saveDraft(
        draft,
        changed.map((page) => toStored(page, draftKey)),
      ).then(() => {
        const kept = new Set(current)
        for (const page of saved.current) if (!kept.has(page)) saved.current.delete(page)
        for (const page of changed) saved.current.add(page)
        if (state.again) {
          state.again = false
          return write()
        }
      })
    }
    write()
      .catch(() => setPersistence('unavailable'))
      .finally(() => {
        state.running = false
      })
  }, [draftKey])

  useEffect(() => {
    if (loading || persistence !== 'on') return
    writeDraft()
  }, [pages, filter, createdAt, loading, persistence, writeDraft])

  const full = pages.length >= MAX_PAGES

  const add = useCallback(
    (analysis: Analysis, quad: Quad, pixels?: HTMLCanvasElement, options: { replace?: string } = {}) => {
      const replaced = options.replace ? pagesRef.current.find((page) => page.id === options.replace) : undefined
      if (!replaced && pagesRef.current.length + pending.current.size >= MAX_PAGES) {
        if (pixels) releaseCanvas(pixels)
        return null
      }
      const page: ScanPage = { ...analysis, id: crypto.randomUUID(), quad, rotation: replaced?.rotation ?? 0, status: 'processing', result: null, error: null, paperLevel: null }
      if (pagesRef.current.length === 0 && pending.current.size === 0) setCreatedAt(Date.now())
      pending.current.set(page.id, page)
      if (replaced) {
        dispatch({ type: 'replace', id: replaced.id, page })
        scheduleRelease()
      } else {
        dispatch({ type: 'add', page })
      }
      void render(page.id, pixels)
      return { id: page.id, replaced: replaced ?? null }
    },
    [render, scheduleRelease],
  )

  /** Detection on a photo file, for the corner view that follows or for adding it directly. */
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
   * small preview copy), the outline from the preview stands in if it finds nothing. Returns
   * null, and releases the frame, when the scan is full.
   */
  const addFrame = useCallback(
    async (canvas: HTMLCanvasElement, preview: Quad | null, options: { replace?: string } = {}) => {
      if (!options.replace && pagesRef.current.length + pending.current.size >= MAX_PAGES) {
        releaseCanvas(canvas)
        return null
      }
      const captureSize = { width: canvas.width, height: canvas.height }
      const frame = fitWithin(captureSize, WORKING_LIMITS.maxSide, WORKING_LIMITS.maxArea)
      const small = readPixels(canvas, fitWithin(captureSize, DETECT_SIDE))
      const smallWidth = small.width
      try {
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
        return add(analysis, detected ?? insetQuad(frame), canvas, options)
      } catch (error) {
        releaseCanvas(canvas)
        throw error
      }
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
    if (page) dispatch({ type: 'update', id, patch: { rotation: rotateClockwise(page.rotation) } })
  }, [])

  const move = useCallback((id: string, delta: -1 | 1) => dispatch({ type: 'move', id, delta }), [])

  /** Removes a page and returns how to bring it back. */
  const remove = useCallback(
    (id: string) => {
      const index = pagesRef.current.findIndex((page) => page.id === id)
      const page = pagesRef.current[index]
      if (!page) return () => undefined
      dispatch({ type: 'remove', id })
      scheduleRelease()
      return () => dispatch({ type: 'restore', page: revive(page), index })
    },
    [revive, scheduleRelease],
  )

  /** Puts a replaced page back in place of the one that replaced it. */
  const unreplace = useCallback(
    (current: string, previous: ScanPage) => {
      dispatch({ type: 'replace', id: current, page: revive(previous) })
      scheduleRelease()
    },
    [revive, scheduleRelease],
  )

  /** Discards all pages and returns how to bring them back. */
  const discardAll = useCallback(() => {
    const before = pagesRef.current
    const started = createdAtRef.current
    dispatch({ type: 'set', pages: [] })
    setCreatedAt(null)
    setRestored(null)
    scheduleRelease()
    return () => {
      dispatch({ type: 'set', pages: before.map(revive) })
      setCreatedAt(started)
    }
  }, [revive, scheduleRelease])

  /** After the scan was stored: forgets the pages for good, frees their memory and stops the worker. */
  const clear = useCallback(() => {
    pagesRef.current = []
    dispatch({ type: 'set', pages: [] })
    setCreatedAt(null)
    setRestored(null)
    clearTimeout(releaseTimer.current)
    releaseUnused()
    engineRef.current?.dispose()
    engineRef.current = null
    if (draftKey !== null && draftStorageAvailable()) void deleteDraft(draftKey).catch(() => undefined)
  }, [draftKey, releaseUnused])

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

  return {
    pages,
    filter,
    setFilter,
    /** When the first page was taken; null while there is none. */
    createdAt,
    /** While the pages of an earlier visit are being looked for. */
    loading,
    restored,
    dismissRestored: useCallback(() => setRestored(null), []),
    persistence,
    full,
    analyseFile,
    add,
    addFrame,
    adjust,
    rotate,
    move,
    remove,
    unreplace,
    discardAll,
    clear,
    inWorker: () => engineRef.current?.inWorker() ?? true,
  }
}

export type ScanPages = ReturnType<typeof useScanPages>

/** How the server records where the scan came from: a camera („Foto“) or chosen files („Upload“). */
export const scanHerkunft = (pages: readonly Pick<ScanPage, 'origin'>[]): 'Foto' | 'Upload' =>
  pages.some((page) => page.origin !== 'file') ? 'Foto' : 'Upload'

export interface PdfResult {
  file: File
  url: string
  pages: number
  ms: number
}

/**
 * The PDF of all finished pages, rebuilt whenever they change; null while there is none or a
 * page is still in work. The date inside and the file name come from `createdAt`, so the same
 * pages always give the same bytes: sent again after a lost answer (or after a reload), the
 * server recognises the file instead of storing it twice.
 */
export function usePdf(pages: readonly ScanPage[], createdAt: number | null): PdfResult | null {
  const [pdf, setPdf] = useState<PdfResult | null>(null)
  const ready = createdAt !== null && pages.length > 0 && pages.every((page) => page.status === 'ready' && page.result)
  const key = ready ? `${createdAt}|${pages.map((page) => `${page.result!.url}:${page.rotation}`).join('|')}` : ''

  useEffect(() => {
    if (!key || createdAt === null) return
    let cancelled = false
    let url: string | null = null
    const started = performance.now()
    Promise.all(pages.map(async (page) => ({ jpeg: new Uint8Array(await page.result!.blob.arrayBuffer()), rotation: page.rotation })))
      .then((parts) => {
        if (cancelled) return
        const date = new Date(createdAt)
        const file = new File([buildPdf(parts, date)], scanFileName(date), { type: 'application/pdf', lastModified: createdAt })
        url = URL.createObjectURL(file)
        setPdf({ file, url, pages: parts.length, ms: performance.now() - started })
      })
      .catch(() => setPdf(null))
    return () => {
      cancelled = true
      if (url) URL.revokeObjectURL(url)
      setPdf(null)
    }
    // `key` stands for the finished pages, their rotation and the date.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])

  return key ? pdf : null
}
