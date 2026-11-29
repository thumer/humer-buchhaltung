// Makes a photographed page look scanned: even white paper instead of shadows and the yellow
// of a lamp, dark print, and on request grey or black and white only.

import { otsuThreshold, type Raster } from './raster.ts'
import type { ScanFilter } from './settings.ts'

/** Changes the page in place. */
export function enhance(page: Raster, filter: ScanFilter): void {
  if (filter === 'original') return
  flattenPaper(page)
  if (filter === 'farbe') return
  toGray(page)
  if (filter === 'schwarzweiss') toBlackAndWhite(page)
}

/**
 * Divides every pixel by the estimated colour of the bare paper at its place. Where the paper
 * lies in shadow or under warm light, it becomes white all the same; print keeps its contrast
 * to it. The paper colour is estimated on a coarse grid: in each cell the brightest tenth of
 * the pixels (print is darker than paper), widened over neighbouring cells so that large
 * letters do not count as paper, then smoothed. Finally the darkest print is stretched to black.
 */
function flattenPaper(page: Raster): void {
  const { width, height, data } = page
  const cell = Math.max(8, Math.ceil(Math.max(width, height) / 96))
  const gw = Math.ceil(width / cell)
  const gh = Math.ceil(height / cell)
  const paper = [new Float32Array(gw * gh), new Float32Array(gw * gh), new Float32Array(gw * gh)] as const
  const brightness = new Float32Array(gw * gh)
  const histogram = new Uint32Array(256)

  for (let gy = 0; gy < gh; gy++) {
    for (let gx = 0; gx < gw; gx++) {
      const x0 = gx * cell
      const y0 = gy * cell
      const x1 = Math.min(width, x0 + cell)
      const y1 = Math.min(height, y0 + cell)
      histogram.fill(0)
      for (let y = y0; y < y1; y++) {
        for (let x = x0, i = (y * width + x0) * 4; x < x1; x++, i += 4) histogram[luma(data, i)]!++
      }
      const count = (x1 - x0) * (y1 - y0)
      let limit = 255
      for (let seen = 0; limit > 0; limit--) {
        seen += histogram[limit]!
        if (seen >= count * 0.1) break
      }
      let r = 0
      let g = 0
      let b = 0
      let n = 0
      for (let y = y0; y < y1; y++) {
        for (let x = x0, i = (y * width + x0) * 4; x < x1; x++, i += 4) {
          if (luma(data, i) < limit) continue
          r += data[i]!
          g += data[i + 1]!
          b += data[i + 2]!
          n++
        }
      }
      const k = gy * gw + gx
      paper[0][k] = r / n
      paper[1][k] = g / n
      paper[2][k] = b / n
      brightness[k] = limit
    }
  }

  // Widen: each cell takes the paper colour of the brightest cell around it.
  const radius = 2
  const widened = [new Float32Array(gw * gh), new Float32Array(gw * gh), new Float32Array(gw * gh)] as const
  for (let gy = 0; gy < gh; gy++) {
    for (let gx = 0; gx < gw; gx++) {
      let best = gy * gw + gx
      for (let dy = -radius; dy <= radius; dy++) {
        for (let dx = -radius; dx <= radius; dx++) {
          const yy = gy + dy
          const xx = gx + dx
          if (yy < 0 || xx < 0 || yy >= gh || xx >= gw) continue
          if (brightness[yy * gw + xx]! > brightness[best]!) best = yy * gw + xx
        }
      }
      for (let c = 0; c < 3; c++) widened[c]![gy * gw + gx] = paper[c]![best]!
    }
  }
  const smooth = widened.map((plane) => boxBlur(boxBlur(plane, gw, gh, 2), gw, gh, 2))

  // Divide by the paper colour, interpolated between the cell centres.
  const lumaHistogram = new Uint32Array(256)
  for (let y = 0; y < height; y++) {
    const fy = Math.min(gh - 1, Math.max(0, (y + 0.5) / cell - 0.5))
    const y0 = Math.floor(fy)
    const y1 = Math.min(gh - 1, y0 + 1)
    const ty = fy - y0
    for (let x = 0; x < width; x++) {
      const fx = Math.min(gw - 1, Math.max(0, (x + 0.5) / cell - 0.5))
      const x0 = Math.floor(fx)
      const x1 = Math.min(gw - 1, x0 + 1)
      const tx = fx - x0
      const i = (y * width + x) * 4
      for (let c = 0; c < 3; c++) {
        const plane = smooth[c]!
        const top = plane[y0 * gw + x0]! + (plane[y0 * gw + x1]! - plane[y0 * gw + x0]!) * tx
        const bottom = plane[y1 * gw + x0]! + (plane[y1 * gw + x1]! - plane[y1 * gw + x0]!) * tx
        const white = Math.max(24, top + (bottom - top) * ty)
        data[i + c] = (data[i + c]! / white) * 255
      }
      lumaHistogram[luma(data, i)]!++
    }
  }

  // The darkest percent becomes black; never more than a third of the scale.
  let black = 0
  for (let seen = 0; black < 85; black++) {
    seen += lumaHistogram[black]!
    if (seen >= width * height * 0.01) break
  }
  if (black <= 0) return
  const stretch = 255 / (255 - black)
  for (let i = 0; i < data.length; i += 4) {
    data[i] = (data[i]! - black) * stretch
    data[i + 1] = (data[i + 1]! - black) * stretch
    data[i + 2] = (data[i + 2]! - black) * stretch
  }
}

function toGray(page: Raster): void {
  const { data } = page
  for (let i = 0; i < data.length; i += 4) {
    const y = luma(data, i)
    data[i] = data[i + 1] = data[i + 2] = y
  }
}

/**
 * Black print on white paper. The threshold separates paper and print (Otsu), kept within
 * sensible bounds; a narrow soft step instead of a hard cut keeps letters smooth at their edges.
 */
function toBlackAndWhite(page: Raster): void {
  const { data } = page
  const histogram = new Uint32Array(256)
  for (let i = 0; i < data.length; i += 4) histogram[data[i]!]!++
  const threshold = Math.min(215, Math.max(140, otsuThreshold(histogram)))
  const soft = 14
  for (let i = 0; i < data.length; i += 4) {
    const value = ((data[i]! - (threshold - soft)) / (2 * soft)) * 255
    data[i] = data[i + 1] = data[i + 2] = value
  }
}

const luma = (data: Uint8ClampedArray, i: number) => (77 * data[i]! + 150 * data[i + 1]! + 29 * data[i + 2]!) >> 8

function boxBlur(plane: Float32Array, width: number, height: number, radius: number): Float32Array {
  const temp = new Float32Array(plane.length)
  const out = new Float32Array(plane.length)
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      let sum = 0
      let n = 0
      for (let k = -radius; k <= radius; k++) {
        const xx = x + k
        if (xx < 0 || xx >= width) continue
        sum += plane[y * width + xx]!
        n++
      }
      temp[y * width + x] = sum / n
    }
  }
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      let sum = 0
      let n = 0
      for (let k = -radius; k <= radius; k++) {
        const yy = y + k
        if (yy < 0 || yy >= height) continue
        sum += temp[yy * width + x]!
        n++
      }
      out[y * width + x] = sum / n
    }
  }
  return out
}
