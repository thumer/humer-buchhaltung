// Straightens the photographed sheet: maps the four corners onto a rectangle with the sheet's
// true proportions and samples the photo for every pixel of that rectangle.

import { distance, estimateAspectRatio, homography, quadArea, type Quad, type Size } from './geometry.ts'
import { createRaster, type Raster } from './raster.ts'

export interface OutputLimits {
  /** Pixels in total; 5 million is an A4 page at about 225 dpi. */
  maxArea: number
  /** Longest side; a long receipt may use it while staying below the area. */
  maxSide: number
}

/**
 * An A4 page at about 225 dpi (1880 × 2660), a receipt 8 cm wide at well over 300 dpi: the
 * small print of a receipt or the footer of an invoice stays legible at 100 %. A scanner
 * archives at 200 to 300 dpi. The camera often holds fewer pixels for the sheet than this (a
 * 4K frame gives an A4 page about 200 to 230 dpi), and the page is never enlarged. A page needs
 * about 20 MB of memory while it is processed, which an iPhone handles without trouble.
 */
export const DEFAULT_LIMITS: OutputLimits = { maxArea: 5_000_000, maxSide: 4096 }

/**
 * Size of the straightened page: the sheet's true proportions, as many pixels as the photo
 * really holds for it (never enlarged), within the limits.
 */
export function planOutput(quad: Quad, frame: Size, limits: OutputLimits = DEFAULT_LIMITS): Size {
  const ratio = estimateAspectRatio(quad, frame)
  const widthInPhoto = Math.max(distance(quad[0], quad[1]), distance(quad[3], quad[2]))
  const heightInPhoto = Math.max(distance(quad[0], quad[3]), distance(quad[1], quad[2]))
  const height = Math.max(heightInPhoto, widthInPhoto / ratio)
  const width = height * ratio
  const scale = Math.min(1, Math.sqrt(limits.maxArea / (width * height)), limits.maxSide / Math.max(width, height))
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) }
}

/**
 * Perspective transform by inverse mapping: for each target pixel the matching point in the
 * photo is computed and read bilinearly. When the photo holds clearly more pixels than the
 * target (a large photo of a small page), four points per pixel are averaged to avoid jagged
 * print. Outside the photo the page is white.
 */
export function warpPerspective(source: Raster, quad: Quad, output: Size): Raster {
  const { width, height } = output
  const target = createRaster(width, height)
  const h = homography(
    [
      { x: 0, y: 0 },
      { x: width, y: 0 },
      { x: width, y: height },
      { x: 0, y: height },
    ],
    quad,
  )
  const samplesPerAxis = quadArea(quad) / (width * height) > 2.25 ? 2 : 1
  const offsets = samplesPerAxis === 2 ? [0.25, 0.75] : [0.5]
  const weight = 1 / (offsets.length * offsets.length)
  const src = source.data
  const sw = source.width
  const sh = source.height
  const dst = target.data
  const pixel = [0, 0, 0]

  for (let v = 0; v < height; v++) {
    for (let u = 0; u < width; u++) {
      let r = 0
      let g = 0
      let b = 0
      for (const oy of offsets) {
        for (const ox of offsets) {
          const x = u + ox
          const y = v + oy
          const w = h[6] * x + h[7] * y + h[8]
          sampleRgb(src, sw, sh, (h[0] * x + h[1] * y + h[2]) / w, (h[3] * x + h[4] * y + h[5]) / w, pixel)
          r += pixel[0]!
          g += pixel[1]!
          b += pixel[2]!
        }
      }
      const o = (v * width + u) * 4
      dst[o] = r * weight
      dst[o + 1] = g * weight
      dst[o + 2] = b * weight
      dst[o + 3] = 255
    }
  }
  return target
}

/** Bilinear RGB at a continuous coordinate; white outside the photo. */
function sampleRgb(data: Uint8ClampedArray, width: number, height: number, x: number, y: number, out: number[]) {
  const fx = x - 0.5
  const fy = y - 0.5
  if (fx < -0.5 || fy < -0.5 || fx > width - 0.5 || fy > height - 0.5) {
    out[0] = out[1] = out[2] = 255
    return
  }
  const cx = Math.min(width - 1, Math.max(0, fx))
  const cy = Math.min(height - 1, Math.max(0, fy))
  const x0 = Math.floor(cx)
  const y0 = Math.floor(cy)
  const x1 = Math.min(width - 1, x0 + 1)
  const y1 = Math.min(height - 1, y0 + 1)
  const tx = cx - x0
  const ty = cy - y0
  const i00 = (y0 * width + x0) * 4
  const i10 = (y0 * width + x1) * 4
  const i01 = (y1 * width + x0) * 4
  const i11 = (y1 * width + x1) * 4
  for (let c = 0; c < 3; c++) {
    const top = data[i00 + c]! + (data[i10 + c]! - data[i00 + c]!) * tx
    const bottom = data[i01 + c]! + (data[i11 + c]! - data[i01 + c]!) * tx
    out[c] = top + (bottom - top) * ty
  }
}
