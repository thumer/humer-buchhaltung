// When to take the picture by itself: as soon as a sheet has been found and has stood still
// for a moment. After a picture it waits until something has changed (the next page was put
// down, the phone moved), so that holding still does not take the same page again.

import { distance, type Quad, type Size } from './geometry.ts'
import type { Raster } from './raster.ts'

/** How long the outline must stand still. */
const STEADY_MS = 900
/** How far a corner may wander meanwhile, as a share of the frame's diagonal. */
const STEADY_TOLERANCE = 0.015
/** How much the picture must change after a capture before the next one, in grey levels on average. */
const CHANGE_LEVEL = 10

export interface AutoCaptureStatus {
  /** 0 to 1: how far the outline is towards a picture. */
  progress: number
  /** True exactly once, when the picture is to be taken. */
  fire: boolean
  /** Waiting for a change after the last picture. */
  waiting: boolean
}

export interface AutoCapture {
  update(quad: Quad | null, frame: Size, fingerprint: Float32Array, now: number): AutoCaptureStatus
  /** After a picture taken by hand: wait for a change, too. */
  captured(quad: Quad | null, fingerprint: Float32Array): void
}

export function createAutoCapture(): AutoCapture {
  let steadySince: number | null = null
  let anchor: Quad | null = null
  let armed = true
  let lastQuad: Quad | null = null
  let lastFingerprint: Float32Array | null = null

  function disarm(quad: Quad | null, fingerprint: Float32Array) {
    armed = false
    lastQuad = quad
    lastFingerprint = fingerprint
    steadySince = null
    anchor = null
  }

  return {
    update(quad, frame, fingerprint, now) {
      const diagonal = Math.hypot(frame.width, frame.height)
      if (!armed) {
        // A sheet lost for a moment is no change: detection flickers; the picture must differ.
        const moved = quad !== null && lastQuad !== null && maxCornerShift(quad, lastQuad) > 0.04 * diagonal
        const changed = lastFingerprint ? fingerprintDifference(fingerprint, lastFingerprint) > CHANGE_LEVEL : true
        if (moved || changed) armed = true
        else return { progress: 0, fire: false, waiting: true }
      }
      if (!quad) {
        steadySince = null
        anchor = null
        return { progress: 0, fire: false, waiting: false }
      }
      if (!anchor || maxCornerShift(quad, anchor) > STEADY_TOLERANCE * diagonal) {
        anchor = quad
        steadySince = now
      }
      const progress = Math.min(1, (now - (steadySince ?? now)) / STEADY_MS)
      if (progress >= 1) {
        disarm(quad, fingerprint)
        return { progress: 1, fire: true, waiting: false }
      }
      return { progress, fire: false, waiting: false }
    },
    captured(quad, fingerprint) {
      disarm(quad, fingerprint)
    },
  }
}

function maxCornerShift(p: Quad, q: Quad): number {
  return Math.max(...p.map((corner, i) => distance(corner, q[i]!)))
}

/** A tiny grey copy of the frame (16 × 12), enough to notice that the scene has changed. */
export function fingerprint(image: Raster): Float32Array {
  const columns = 16
  const rows = 12
  const result = new Float32Array(columns * rows)
  const counts = new Uint32Array(columns * rows)
  const { width, height, data } = image
  for (let y = 0; y < height; y += 2) {
    const row = Math.min(rows - 1, Math.floor((y / height) * rows))
    for (let x = 0; x < width; x += 2) {
      const cell = row * columns + Math.min(columns - 1, Math.floor((x / width) * columns))
      const i = (y * width + x) * 4
      result[cell]! += 0.299 * data[i]! + 0.587 * data[i + 1]! + 0.114 * data[i + 2]!
      counts[cell]!++
    }
  }
  for (let i = 0; i < result.length; i++) result[i] = result[i]! / Math.max(1, counts[i]!)
  return result
}

function fingerprintDifference(p: Float32Array, q: Float32Array): number {
  let sum = 0
  for (let i = 0; i < p.length; i++) sum += Math.abs(p[i]! - q[i]!)
  return sum / p.length
}
