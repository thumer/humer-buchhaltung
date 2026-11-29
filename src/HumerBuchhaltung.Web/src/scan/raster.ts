// Pixel buffers and the few filters that detection, straightening and enhancement share.
// Pure functions without DOM access, so that they run in a worker, on the main thread and in
// the benchmark under Node alike.

/** RGBA, 8 bits per channel, rows from top to bottom: the layout of ImageData. */
export interface Raster {
  width: number
  height: number
  data: Uint8ClampedArray<ArrayBuffer>
}

/** One channel as floating point, for filters that need more than 8 bits. */
export interface Channel {
  width: number
  height: number
  data: Float32Array
}

export function createRaster(width: number, height: number): Raster {
  return { width, height, data: new Uint8ClampedArray(width * height * 4) }
}

/** The factor by which an image of this size is reduced so that its longer side is at most `maxSide`. */
export const reductionFor = (width: number, height: number, maxSide: number) => Math.min(1, maxSide / Math.max(width, height))

/**
 * Reduces by averaging all source pixels that fall into a target pixel (area averaging), which
 * suppresses noise and fine print instead of aliasing them. Returns the image itself when it is
 * small enough already.
 */
export function downscale(source: Raster, maxSide: number): Raster {
  const factor = reductionFor(source.width, source.height, maxSide)
  if (factor >= 1) return source
  const width = Math.max(1, Math.round(source.width * factor))
  const height = Math.max(1, Math.round(source.height * factor))
  const target = createRaster(width, height)
  const sx = source.width / width
  const sy = source.height / height
  const src = source.data
  const dst = target.data
  for (let y = 0; y < height; y++) {
    const y0 = Math.floor(y * sy)
    const y1 = Math.max(y0 + 1, Math.floor((y + 1) * sy))
    for (let x = 0; x < width; x++) {
      const x0 = Math.floor(x * sx)
      const x1 = Math.max(x0 + 1, Math.floor((x + 1) * sx))
      let r = 0
      let g = 0
      let b = 0
      for (let yy = y0; yy < y1; yy++) {
        let i = (yy * source.width + x0) * 4
        for (let xx = x0; xx < x1; xx++, i += 4) {
          r += src[i]!
          g += src[i + 1]!
          b += src[i + 2]!
        }
      }
      const count = (y1 - y0) * (x1 - x0)
      const o = (y * width + x) * 4
      dst[o] = r / count
      dst[o + 1] = g / count
      dst[o + 2] = b / count
      dst[o + 3] = 255
    }
  }
  return target
}

/** Splits into three float channels R, G, B. */
export function channels(source: Raster): [Channel, Channel, Channel] {
  const n = source.width * source.height
  const result = [0, 1, 2].map(() => ({ width: source.width, height: source.height, data: new Float32Array(n) })) as [Channel, Channel, Channel]
  const [r, g, b] = result
  const src = source.data
  for (let i = 0, j = 0; i < n; i++, j += 4) {
    r.data[i] = src[j]!
    g.data[i] = src[j + 1]!
    b.data[i] = src[j + 2]!
  }
  return result
}

/** Luminance after ITU-R BT.601, as the eye weighs the channels. */
export function luminance(source: Raster): Channel {
  const n = source.width * source.height
  const data = new Float32Array(n)
  const src = source.data
  for (let i = 0, j = 0; i < n; i++, j += 4) {
    data[i] = 0.299 * src[j]! + 0.587 * src[j + 1]! + 0.114 * src[j + 2]!
  }
  return { width: source.width, height: source.height, data }
}

/** Separable Gaussian blur; edges repeat the border pixel. */
export function gaussianBlur(image: Channel, sigma: number): Channel {
  if (sigma <= 0) return image
  const radius = Math.max(1, Math.ceil(sigma * 2.5))
  const kernel = new Float32Array(radius * 2 + 1)
  let sum = 0
  for (let k = -radius; k <= radius; k++) {
    const value = Math.exp(-(k * k) / (2 * sigma * sigma))
    kernel[k + radius] = value
    sum += value
  }
  for (let k = 0; k < kernel.length; k++) kernel[k] = kernel[k]! / sum

  const { width, height } = image
  const temp = new Float32Array(width * height)
  const out = new Float32Array(width * height)
  const src = image.data
  for (let y = 0; y < height; y++) {
    const row = y * width
    for (let x = 0; x < width; x++) {
      let acc = 0
      for (let k = -radius; k <= radius; k++) {
        const xx = x + k < 0 ? 0 : x + k >= width ? width - 1 : x + k
        acc += src[row + xx]! * kernel[k + radius]!
      }
      temp[row + x] = acc
    }
  }
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      let acc = 0
      for (let k = -radius; k <= radius; k++) {
        const yy = y + k < 0 ? 0 : y + k >= height ? height - 1 : y + k
        acc += temp[yy * width + x]! * kernel[k + radius]!
      }
      out[y * width + x] = acc
    }
  }
  return { width, height, data: out }
}

/** Gradient of an image (Sobel, divided by 8 so that a step of d grey levels yields about d/2 per pixel). */
export interface Gradient {
  width: number
  height: number
  gx: Float32Array
  gy: Float32Array
  magnitude: Float32Array
}

/**
 * Sobel gradient over several channels: at each pixel the channel with the strongest change
 * wins. A sheet whose brightness matches the table still stands out by its colour.
 */
export function colorGradient(images: readonly Channel[]): Gradient {
  const { width, height } = images[0]!
  const n = width * height
  const gx = new Float32Array(n)
  const gy = new Float32Array(n)
  const magnitude = new Float32Array(n)
  for (const image of images) {
    const d = image.data
    for (let y = 1; y < height - 1; y++) {
      for (let x = 1; x < width - 1; x++) {
        const i = y * width + x
        const tl = d[i - width - 1]!
        const t = d[i - width]!
        const tr = d[i - width + 1]!
        const l = d[i - 1]!
        const r = d[i + 1]!
        const bl = d[i + width - 1]!
        const b = d[i + width]!
        const br = d[i + width + 1]!
        const sx = (tr + 2 * r + br - tl - 2 * l - bl) / 8
        const sy = (bl + 2 * b + br - tl - 2 * t - tr) / 8
        const m = sx * sx + sy * sy
        if (m > magnitude[i]!) {
          magnitude[i] = m
          gx[i] = sx
          gy[i] = sy
        }
      }
    }
  }
  for (let i = 0; i < n; i++) magnitude[i] = Math.sqrt(magnitude[i]!)
  return { width, height, gx, gy, magnitude }
}

/** Bilinear value at a continuous coordinate (pixel centres at +0.5); outside, the border pixel. */
export function sampleChannel(data: Float32Array, width: number, height: number, x: number, y: number): number {
  const fx = Math.min(width - 1, Math.max(0, x - 0.5))
  const fy = Math.min(height - 1, Math.max(0, y - 0.5))
  const x0 = Math.floor(fx)
  const y0 = Math.floor(fy)
  const x1 = Math.min(width - 1, x0 + 1)
  const y1 = Math.min(height - 1, y0 + 1)
  const tx = fx - x0
  const ty = fy - y0
  const top = data[y0 * width + x0]! * (1 - tx) + data[y0 * width + x1]! * tx
  const bottom = data[y1 * width + x0]! * (1 - tx) + data[y1 * width + x1]! * tx
  return top * (1 - ty) + bottom * ty
}

/** Otsu's threshold on a histogram: the split that separates two classes of values best. */
export function otsuThreshold(histogram: ArrayLike<number>): number {
  let total = 0
  let sum = 0
  for (let i = 0; i < histogram.length; i++) {
    total += histogram[i]!
    sum += i * histogram[i]!
  }
  let weightBelow = 0
  let sumBelow = 0
  let best = 0
  let bestVariance = -1
  for (let t = 0; t < histogram.length; t++) {
    weightBelow += histogram[t]!
    if (weightBelow === 0) continue
    const weightAbove = total - weightBelow
    if (weightAbove === 0) break
    sumBelow += t * histogram[t]!
    const meanBelow = sumBelow / weightBelow
    const meanAbove = (sum - sumBelow) / weightAbove
    const variance = weightBelow * weightAbove * (meanBelow - meanAbove) ** 2
    if (variance > bestVariance) {
      bestVariance = variance
      best = t
    }
  }
  return best
}
