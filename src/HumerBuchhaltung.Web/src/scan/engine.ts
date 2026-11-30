// Main-thread side of the heavy work: sends requests to a worker and resolves their answers.
// Where a worker cannot be started, the same code runs on the main thread instead (slower,
// the page stutters while it works, but the result is the same).

import type { DetectionResult, DetectOptions } from './detect.ts'
import type { ScanFilter } from './settings.ts'
import type { Quad } from './geometry.ts'
import type { Raster } from './raster.ts'
import type { WorkRequest, WorkResponse } from './work.ts'

export interface ScanEngine {
  /** Whether the work runs in a worker; shown in the diagnostics. */
  readonly inWorker: () => boolean
  /** Hands the pixels over to the worker: `image` is unusable afterwards. */
  detect(image: Raster, options?: DetectOptions): Promise<{ result: DetectionResult; ms: number }>
  /** Hands the pixels over to the worker: `image` is unusable afterwards. */
  process(image: Raster, quad: Quad, filter: ScanFilter): Promise<{ page: Raster; paperLevel: number; warpMs: number; enhanceMs: number }>
  dispose(): void
}

type Pending = { resolve: (response: WorkResponse) => void; reject: (error: Error) => void }

/** Distributes WorkRequest without its id over the union members. */
type Request = WorkRequest extends infer R ? (R extends WorkRequest ? Omit<R, 'id'> : never) : never

export function createScanEngine(): ScanEngine {
  let worker: Worker | null = null
  let nextId = 1
  const pending = new Map<number, Pending>()

  try {
    worker = new Worker(new URL('./scan.worker.ts', import.meta.url), { type: 'module' })
    worker.onmessage = (event: MessageEvent<WorkResponse>) => {
      const entry = pending.get(event.data.id)
      pending.delete(event.data.id)
      entry?.resolve(event.data)
    }
    // A worker that fails to load (blocked, unsupported) gives way to the main thread.
    worker.onerror = (event) => {
      event.preventDefault()
      worker?.terminate()
      worker = null
      for (const entry of pending.values()) entry.reject(new Error('The worker stopped.'))
      pending.clear()
    }
  } catch {
    worker = null
  }

  function run(request: Request, transfer: ArrayBuffer[]): Promise<WorkResponse> {
    const id = nextId++
    const message = { ...request, id } as WorkRequest
    if (!worker) {
      // The same code on the main thread, loaded only in this rare case.
      return import('./work.ts').then(({ handleWork }) => handleWork(message).response)
    }
    // If the worker fails now, the pixels handed to it are gone; the caller reports the error,
    // and the next request runs on the main thread.
    const current = worker
    return new Promise<WorkResponse>((resolve, reject) => {
      pending.set(id, { resolve, reject })
      current.postMessage(message, transfer)
    })
  }

  return {
    inWorker: () => worker !== null,
    async detect(image, options) {
      const response = await run({ kind: 'detect', image, options }, [image.data.buffer])
      if (!response.ok) throw new Error(response.error)
      if (response.kind !== 'detect') throw new Error('Unexpected answer from the worker.')
      return { result: response.result, ms: response.ms }
    },
    async process(image, quad, filter) {
      const response = await run({ kind: 'process', image, quad, filter }, [image.data.buffer])
      if (!response.ok) throw new Error(response.error)
      if (response.kind !== 'process') throw new Error('Unexpected answer from the worker.')
      return { page: response.page, paperLevel: response.paperLevel, warpMs: response.warpMs, enhanceMs: response.enhanceMs }
    },
    dispose() {
      worker?.terminate()
      worker = null
      for (const entry of pending.values()) entry.reject(new Error('The engine was closed.'))
      pending.clear()
    },
  }
}
