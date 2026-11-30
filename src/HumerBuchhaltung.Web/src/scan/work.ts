// The heavy work, as messages: detection and straightening with enhancement. The same handler
// runs in the worker (scan.worker.ts) and, where no worker can be started, on the main thread.

import { detectDocument, type DetectionResult, type DetectOptions } from './detect.ts'
import { enhance } from './enhance.ts'
import type { ScanFilter } from './settings.ts'
import type { Quad } from './geometry.ts'
import { paperLevel } from './quality.ts'
import type { Raster } from './raster.ts'
import { planOutput, warpPerspective } from './warp.ts'

export type WorkRequest =
  | { id: number; kind: 'detect'; image: Raster; options?: DetectOptions }
  /** `quad` in the coordinates of `image`, which must be the whole photo (for its proportions). */
  | { id: number; kind: 'process'; image: Raster; quad: Quad; filter: ScanFilter }

export type WorkResponse =
  | { id: number; ok: true; kind: 'detect'; result: DetectionResult; ms: number }
  /** `paperLevel`: brightness of the paper before enhancement, see quality.ts. */
  | { id: number; ok: true; kind: 'process'; page: Raster; paperLevel: number; warpMs: number; enhanceMs: number }
  | { id: number; ok: false; error: string }

/** Handles one request; returns the answer and the buffers to hand over without copying. */
export function handleWork(request: WorkRequest): { response: WorkResponse; transfer: ArrayBuffer[] } {
  try {
    if (request.kind === 'detect') {
      const started = performance.now()
      const result = detectDocument(request.image, request.options)
      return { response: { id: request.id, ok: true, kind: 'detect', result, ms: performance.now() - started }, transfer: [] }
    }
    const started = performance.now()
    const output = planOutput(request.quad, request.image)
    const page = warpPerspective(request.image, request.quad, output)
    const warped = performance.now()
    const level = paperLevel(page)
    enhance(page, request.filter)
    const response: WorkResponse = {
      id: request.id,
      ok: true,
      kind: 'process',
      page,
      paperLevel: level,
      warpMs: warped - started,
      enhanceMs: performance.now() - warped,
    }
    return { response, transfer: [page.data.buffer] }
  } catch (error) {
    return { response: { id: request.id, ok: false, error: error instanceof Error ? error.message : String(error) }, transfer: [] }
  }
}
