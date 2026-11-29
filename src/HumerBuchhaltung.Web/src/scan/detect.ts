// Finds the four corners of a sheet of paper in a photo, without a library.
//
// 1. Search on a small copy (about 360 px): gradient over the colour channels, thin edges
//    (non-maximum suppression), straight lines by a Hough transform in which every edge pixel
//    votes only for lines along its own direction.
// 2. Candidates: every combination of two roughly opposite and two crossing lines that forms a
//    plausible convex quadrilateral, plus the outline of the largest bright region. The edges
//    of the frame count as weak lines, for a sheet that reaches beyond the photo.
// 3. Score: how much of each side is backed by an edge of the right direction, and how
//    different it looks on both sides of it. A ruled table inside an invoice has edges too,
//    but the same paper on both sides; the sheet's own edge separates paper from table.
// 4. Refine the winner on a larger copy (about 1000 px): along each side the exact edge
//    position is searched with sub-pixel precision, and a robust line fit ignores fingers,
//    shadows and dog-ears. The corners are where the fitted lines meet.

import {
  cornerAngles,
  intersect,
  isConvex,
  lineThrough,
  orderCorners,
  quadArea,
  quadFromSides,
  scaleQuad,
  type Line,
  type Point,
  type Quad,
} from './geometry.ts'
import { channels, colorGradient, downscale, gaussianBlur, luminance, otsuThreshold, sampleChannel, type Channel, type Gradient, type Raster } from './raster.ts'
import { FOUND_THRESHOLD } from './settings.ts'

export interface DetectionResult {
  /** Corners in the coordinates of the image given to `detectDocument`; null if no sheet was found. */
  quad: Quad | null
  /** 0 to 1: how clearly the outline stands out. Below FOUND_THRESHOLD the quad is withheld. */
  confidence: number
}

export interface DetectOptions {
  /** Longer side of the copy the candidates are searched on. */
  searchSize?: number
  /** Longer side of the copy the corners are refined on; the image itself if it is smaller. */
  refineSize?: number
}

const DEFAULT_SEARCH_SIZE = 360
const DEFAULT_REFINE_SIZE = 1024
const THETA_BINS = 180
const MAX_LINES = 36
const BORDER_STRENGTH = 0.3
const LUMA = [0.299, 0.587, 0.114] as const

interface HoughLine extends Line {
  theta: number
  votes: number
  border: boolean
}

interface Candidate {
  quad: Quad
  /** Which sides lie on the edge of the frame. */
  border: readonly [boolean, boolean, boolean, boolean]
  score: number
}

interface Features {
  width: number
  height: number
  blurred: [Channel, Channel, Channel]
  gradient: Gradient
  /** Per pixel a bit for each of 8 edge directions found at it or next to it. */
  orientation: Uint8Array
  low: number
  high: number
}

export function detectDocument(image: Raster, options: DetectOptions = {}): DetectionResult {
  const search = downscale(image, options.searchSize ?? DEFAULT_SEARCH_SIZE)
  const features = analyse(search, 1.2)

  const lines = houghLines(features)
  const candidates = [...lineCandidates(lines, features), ...regionCandidates(search, features)]
  if (candidates.length === 0) return { quad: null, confidence: 0 }

  candidates.sort((p, q) => q.score - p.score)
  let best: Candidate | null = null
  for (const candidate of candidates.slice(0, 40)) {
    const score = fullScore(candidate, features)
    if (!best || score > best.score) best = { ...candidate, score }
  }
  if (!best || best.score < FOUND_THRESHOLD) return { quad: null, confidence: best?.score ?? 0 }

  // Refine on a larger copy; the image given is used directly when it is small enough.
  const refineSize = options.refineSize ?? DEFAULT_REFINE_SIZE
  const fine = downscale(image, refineSize)
  const fineGradient = colorGradient(channels(fine).map((c) => gaussianBlur(c, 1)))
  const toFine = fine.width / search.width
  const coarse = refineQuad(scaleQuad(best.quad, toFine, fine.height / search.height), best.border, fineGradient, Math.max(4, 2.5 * toFine))
  const refined = refineQuad(coarse.quad, best.border, fineGradient, 2.5)

  // A sheet's edges are straight: the share of each side that lies on its fitted line within a
  // pixel or two tells a sheet from wavy wood grain or a crumpled shadow.
  const confidence = Math.min(1, best.score * (0.4 + 0.6 * refined.straightness))
  if (confidence < FOUND_THRESHOLD) return { quad: null, confidence }
  return { quad: scaleQuad(refined.quad, image.width / fine.width, image.height / fine.height), confidence }
}

function analyse(image: Raster, sigma: number): Features {
  const blurred = channels(image).map((c) => gaussianBlur(c, sigma)) as [Channel, Channel, Channel]
  const gradient = colorGradient(blurred)
  const { width, height, magnitude, gx, gy } = gradient

  // Thresholds relative to the photo: the strongest tenth of all changes counts as a clear
  // edge. The lower bound keeps sensor noise out; the upper bound keeps a faint sheet edge in
  // when strong print sets the scale.
  const sorted = Float32Array.from(magnitude).sort()
  const high = Math.max(3, sorted[Math.floor(sorted.length * 0.9)]!)
  const low = Math.min(6, Math.max(1.2, 0.3 * high))

  const orientation = new Uint8Array(width * height)
  for (let y = 1; y < height - 1; y++) {
    for (let x = 1; x < width - 1; x++) {
      const i = y * width + x
      const m = magnitude[i]!
      if (m < low || !isLocalMaximum(gradient, i)) continue
      const bit = 1 << directionBin(gx[i]!, gy[i]!)
      for (let dy = -1; dy <= 1; dy++) {
        for (let dx = -1; dx <= 1; dx++) orientation[i + dy * width + dx]! |= bit
      }
    }
  }
  return { width, height, blurred, gradient, orientation, low, high }
}

/** Non-maximum suppression: an edge pixel must be stronger than its neighbours across the edge. */
function isLocalMaximum({ width, gx, gy, magnitude }: Gradient, i: number): boolean {
  const m = magnitude[i]!
  const ax = Math.abs(gx[i]!)
  const ay = Math.abs(gy[i]!)
  let offset: number
  if (ay <= ax * 0.4142) offset = 1
  else if (ax <= ay * 0.4142) offset = width
  else offset = gx[i]! * gy[i]! > 0 ? width + 1 : width - 1
  return m >= magnitude[i - offset]! && m > magnitude[i + offset]!
}

/** Direction of an edge normal, folded to [0, π) and split into 8 bins. */
function directionBin(gx: number, gy: number): number {
  let angle = Math.atan2(gy, gx)
  if (angle < 0) angle += Math.PI
  return Math.min(7, Math.floor((angle / Math.PI) * 8))
}

function houghLines(features: Features): HoughLine[] {
  const { width, height, gradient, low, high } = features
  const { gx, gy, magnitude } = gradient
  const cx = width / 2
  const cy = height / 2
  const maxRho = Math.ceil(Math.hypot(width, height) / 2) + 1
  const rhoBins = maxRho * 2 + 1
  const accumulator = new Float32Array(THETA_BINS * rhoBins)
  const cos = new Float32Array(THETA_BINS)
  const sin = new Float32Array(THETA_BINS)
  for (let t = 0; t < THETA_BINS; t++) {
    cos[t] = Math.cos((t * Math.PI) / THETA_BINS)
    sin[t] = Math.sin((t * Math.PI) / THETA_BINS)
  }

  const spread = 5
  for (let y = 1; y < height - 1; y++) {
    for (let x = 1; x < width - 1; x++) {
      const i = y * width + x
      const m = magnitude[i]!
      if (m < low || !isLocalMaximum(gradient, i)) continue
      // Weak but long edges must still be able to win against short strong print.
      const weight = Math.sqrt(Math.min(1, m / high))
      let angle = Math.atan2(gy[i]!, gx[i]!)
      if (angle < 0) angle += Math.PI
      const center = Math.round((angle / Math.PI) * THETA_BINS)
      const px = x + 0.5 - cx
      const py = y + 0.5 - cy
      for (let k = -spread; k <= spread; k++) {
        const t = (center + k + THETA_BINS) % THETA_BINS
        const r = Math.round(px * cos[t]! + py * sin[t]!) + maxRho
        accumulator[t * rhoBins + r]! += weight
      }
    }
  }

  const minVotes = Math.max(10, 0.06 * Math.min(width, height))
  const peaks: { t: number; r: number; votes: number }[] = []
  for (let t = 0; t < THETA_BINS; t++) {
    for (let r = 1; r < rhoBins - 1; r++) {
      const votes = accumulator[t * rhoBins + r]!
      if (votes < minVotes) continue
      let isPeak = true
      for (let dt = -2; dt <= 2 && isPeak; dt++) {
        // Past 0° or 180° the same line continues with the opposite sign of ρ.
        let tt = t + dt
        let rr = r
        if (tt < 0 || tt >= THETA_BINS) {
          tt = (tt + THETA_BINS) % THETA_BINS
          rr = 2 * maxRho - r
        }
        for (let dr = -3; dr <= 3; dr++) {
          if (dt === 0 && dr === 0) continue
          const rrr = rr + dr
          if (rrr < 0 || rrr >= rhoBins) continue
          const other = accumulator[tt * rhoBins + rrr]!
          if (other > votes || (other === votes && (dt < 0 || (dt === 0 && dr < 0)))) {
            isPeak = false
            break
          }
        }
      }
      if (isPeak) peaks.push({ t, r, votes })
    }
  }
  peaks.sort((p, q) => q.votes - p.votes)

  const lines: HoughLine[] = []
  for (const peak of peaks) {
    const theta = (peak.t * Math.PI) / THETA_BINS
    const rho = peak.r - maxRho
    const a = Math.cos(theta)
    const b = Math.sin(theta)
    const line: HoughLine = { a, b, c: rho + a * cx + b * cy, theta, votes: peak.votes, border: false }
    if (lines.some((other) => nearlySameLine(line, other, width, height))) continue
    lines.push(line)
    if (lines.length >= MAX_LINES) break
  }

  // The frame itself, for a sheet that reaches beyond the photo.
  lines.push(
    { a: 1, b: 0, c: 0, theta: 0, votes: 0, border: true },
    { a: 1, b: 0, c: width, theta: 0, votes: 0, border: true },
    { a: 0, b: 1, c: 0, theta: Math.PI / 2, votes: 0, border: true },
    { a: 0, b: 1, c: height, theta: Math.PI / 2, votes: 0, border: true },
  )
  return lines
}

function angleBetween(p: number, q: number): number {
  const d = Math.abs(p - q) % Math.PI
  return Math.min(d, Math.PI - d)
}

/** Two lines that stay within a few pixels of each other across the whole image. */
function nearlySameLine(l: Line & { theta: number }, m: Line & { theta: number }, width: number, height: number): boolean {
  if (angleBetween(l.theta, m.theta) > (4 * Math.PI) / 180) return false
  // Compare where both lines pass the image centre: the foot of the centre on the first line
  // must lie close to the second.
  const tolerance = 0.025 * Math.max(width, height)
  const cx = width / 2
  const cy = height / 2
  const off = l.a * cx + l.b * cy - l.c
  return Math.abs(m.a * (cx - l.a * off) + m.b * (cy - l.b * off) - m.c) < tolerance
}

const MAX_OPPOSITE_ANGLE = (38 * Math.PI) / 180
const MIN_CROSSING_ANGLE = (40 * Math.PI) / 180

function lineCandidates(lines: HoughLine[], features: Features): Candidate[] {
  const { width, height } = features
  const pairs: { i: number; j: number; direction: number }[] = []
  for (let i = 0; i < lines.length; i++) {
    for (let j = i + 1; j < lines.length; j++) {
      const l = lines[i]!
      const m = lines[j]!
      if (l.border && m.border && angleBetween(l.theta, m.theta) > 0.01) continue
      if (angleBetween(l.theta, m.theta) > MAX_OPPOSITE_ANGLE) continue
      // Opposite sides of a sheet in the picture never cross within it.
      const crossing = intersect(l, m)
      if (crossing && crossing.x > -0.1 * width && crossing.x < 1.1 * width && crossing.y > -0.1 * height && crossing.y < 1.1 * height) continue
      pairs.push({ i, j, direction: meanDirection(l.theta, m.theta) })
    }
  }

  const candidates: Candidate[] = []
  const margin = 0.03 * Math.max(width, height)
  const minArea = 0.04 * width * height
  const minSide = 0.06 * Math.min(width, height)
  for (let p = 0; p < pairs.length; p++) {
    const first = pairs[p]!
    for (let q = p + 1; q < pairs.length; q++) {
      const second = pairs[q]!
      if (angleBetween(first.direction, second.direction) < MIN_CROSSING_ANGLE) continue
      if (first.i === second.i || first.i === second.j || first.j === second.i || first.j === second.j) continue
      const sides = [lines[first.i]!, lines[second.i]!, lines[first.j]!, lines[second.j]!]
      const borderCount = sides.filter((side) => side.border).length
      if (borderCount > 2) continue

      const corners: Point[] = []
      for (let k = 0; k < 4; k++) {
        const corner = intersect(sides[k]!, sides[(k + 1) % 4]!)
        if (!corner || corner.x < -margin || corner.y < -margin || corner.x > width + margin || corner.y > height + margin) break
        corners.push(corner)
      }
      if (corners.length !== 4) continue
      const quad = orderCorners(corners)
      if (!isConvex(quad) || quadArea(quad) < minArea) continue
      if (quad.some((corner, k) => Math.hypot(corner.x - quad[(k + 1) % 4]!.x, corner.y - quad[(k + 1) % 4]!.y) < minSide)) continue
      if (cornerAngles(quad).some((angle) => angle < 35 || angle > 145)) continue

      const border = borderFlags(quad, width, height)
      const score = quickScore(quad, border, features)
      if (score > 0.05) candidates.push({ quad, border, score })
    }
  }
  return candidates
}

/** The mean of two directions of lines, which are only defined up to 180°. */
function meanDirection(p: number, q: number): number {
  const x = Math.cos(2 * p) + Math.cos(2 * q)
  const y = Math.sin(2 * p) + Math.sin(2 * q)
  let angle = Math.atan2(y, x) / 2
  if (angle < 0) angle += Math.PI
  return angle
}

/** Which sides of the quad run along the edge of the frame. */
function borderFlags(quad: Quad, width: number, height: number): [boolean, boolean, boolean, boolean] {
  const near = 1.5
  return [0, 1, 2, 3].map((k) => {
    const p = quad[k]!
    const q = quad[(k + 1) % 4]!
    return (
      (Math.abs(p.x) < near && Math.abs(q.x) < near) ||
      (Math.abs(p.y) < near && Math.abs(q.y) < near) ||
      (Math.abs(p.x - width) < near && Math.abs(q.x - width) < near) ||
      (Math.abs(p.y - height) < near && Math.abs(q.y - height) < near)
    )
  }) as [boolean, boolean, boolean, boolean]
}

/** Share of points along each side where an edge of matching direction lies; fast, for ranking many candidates. */
function quickScore(quad: Quad, border: readonly boolean[], features: Features): number {
  const { width, height, orientation } = features
  const strengths: number[] = []
  for (let k = 0; k < 4; k++) {
    if (border[k]) {
      strengths.push(BORDER_STRENGTH)
      continue
    }
    const p = quad[k]!
    const q = quad[(k + 1) % 4]!
    const side = lineThrough(p, q)
    const bin = directionBin(side.a, side.b)
    const mask = (1 << bin) | (1 << ((bin + 1) % 8)) | (1 << ((bin + 7) % 8))
    const length = Math.hypot(q.x - p.x, q.y - p.y)
    const count = Math.max(10, Math.min(40, Math.round(length / 4)))
    let hits = 0
    let inside = 0
    for (let s = 0; s < count; s++) {
      const t = 0.1 + (0.8 * (s + 0.5)) / count
      const x = Math.floor(p.x + (q.x - p.x) * t)
      const y = Math.floor(p.y + (q.y - p.y) * t)
      if (x < 0 || y < 0 || x >= width || y >= height) continue
      inside++
      if (orientation[y * width + x]! & mask) hits++
    }
    strengths.push(inside > 0 ? hits / inside : 0)
  }
  return combine(strengths, quad, border, width, height)
}

/**
 * Edge support with a small search across the side, and the difference in colour between a
 * strip just inside and a strip just outside.
 */
function fullScore(candidate: Candidate, features: Features): number {
  const { quad, border } = candidate
  const { width, height, gradient, blurred, low } = features
  const { gx, gy } = gradient
  const centroid = { x: quad.reduce((s, p) => s + p.x, 0) / 4, y: quad.reduce((s, p) => s + p.y, 0) / 4 }
  const strengths: number[] = []
  for (let k = 0; k < 4; k++) {
    if (border[k]) {
      strengths.push(BORDER_STRENGTH)
      continue
    }
    const p = quad[k]!
    const q = quad[(k + 1) % 4]!
    const side = lineThrough(p, q)
    // Normal pointing out of the sheet.
    const outward = side.a * centroid.x + side.b * centroid.y - side.c > 0 ? -1 : 1
    const nx = side.a * outward
    const ny = side.b * outward
    const length = Math.hypot(q.x - p.x, q.y - p.y)
    const count = Math.max(16, Math.min(80, Math.round(length / 2)))
    let supported = 0
    let samples = 0
    let step = 0
    let polarity = 0
    let stepSamples = 0
    for (let s = 0; s < count; s++) {
      const t = 0.06 + (0.88 * (s + 0.5)) / count
      const x = p.x + (q.x - p.x) * t
      const y = p.y + (q.y - p.y) * t
      if (x < 1 || y < 1 || x >= width - 1 || y >= height - 1) continue
      samples++
      let best = 0
      for (let d = -2; d <= 2; d++) {
        const xi = Math.floor(x + nx * d)
        const yi = Math.floor(y + ny * d)
        if (xi < 0 || yi < 0 || xi >= width || yi >= height) continue
        const i = yi * width + xi
        const across = Math.abs(gx[i]! * nx + gy[i]! * ny)
        const along = Math.abs(gx[i]! * ny - gy[i]! * nx)
        if (across > best && across >= 1.6 * along) best = across
      }
      if (best >= low) supported++

      const ox = x + nx * 4
      const oy = y + ny * 4
      const ix = x - nx * 4
      const iy = y - ny * 4
      if (ox < 0 || oy < 0 || ox >= width || oy >= height || ix < 0 || iy < 0 || ix >= width || iy >= height) continue
      let difference = 0
      let lighterInside = 0
      blurred.forEach((channel, c) => {
        const delta = sampleChannel(channel.data, width, height, ix, iy) - sampleChannel(channel.data, width, height, ox, oy)
        difference = Math.max(difference, Math.abs(delta))
        lighterInside += LUMA[c]! * delta
      })
      step += difference
      polarity += lighterInside
      stepSamples++
    }
    const coverage = samples > 0 ? supported / samples : 0
    const contrast = stepSamples > 0 ? Math.min(1, step / stepSamples / 40) : 0
    const darkerInside = stepSamples > 0 ? Math.max(0, -polarity / stepSamples - 6) : 0
    // Paper is usually lighter than what it lies on. A side with darker inside is more likely
    // the edge of a printed block on the sheet (the text column, a logo) than the sheet itself;
    // only more likely, because a shadow across the sheet darkens the inside too.
    const penalty = 1 - 0.45 * Math.min(1, darkerInside / 20)
    strengths.push(coverage * (0.35 + 0.65 * contrast) * penalty)
  }
  return combine(strengths, quad, border, width, height)
}

/** All four sides must hold; a larger outline wins over a smaller one inside it. */
function combine(strengths: number[], quad: Quad, border: readonly boolean[], width: number, height: number): number {
  const mean = strengths.reduce((s, v) => s + v, 0) / 4
  const weakest = Math.min(...strengths)
  const area = quadArea(quad) / (width * height)
  const borderPenalty = 0.92 ** border.filter(Boolean).length
  return mean * Math.sqrt(weakest) * area ** 0.25 * borderPenalty
}

/**
 * The outline of the largest bright region (Otsu threshold), reduced to four corners. Catches
 * a receipt whose short sides are too short for the line search.
 */
function regionCandidates(image: Raster, features: Features): Candidate[] {
  const { width, height } = image
  const light = gaussianBlur(luminance(image), 1.5)
  const histogram = new Uint32Array(256)
  for (const value of light.data) histogram[Math.min(255, Math.max(0, Math.round(value)))]!++
  const threshold = otsuThreshold(histogram)

  // Label the connected bright regions (flood fill) and count their pixels.
  const n = width * height
  const labels = new Int32Array(n).fill(-1)
  const stack = new Int32Array(n)
  const sizes: number[] = []
  let top = 0
  const visit = (j: number, label: number) => {
    if (labels[j] !== -1 || light.data[j]! <= threshold) return
    labels[j] = label
    stack[top++] = j
  }
  for (let start = 0; start < n; start++) {
    if (labels[start] !== -1 || light.data[start]! <= threshold) continue
    const label = sizes.length
    let size = 0
    visit(start, label)
    while (top > 0) {
      const i = stack[--top]!
      size++
      const x = i % width
      if (x > 0) visit(i - 1, label)
      if (x < width - 1) visit(i + 1, label)
      if (i >= width) visit(i - width, label)
      if (i < n - width) visit(i + width, label)
    }
    sizes.push(size)
  }

  const candidates: Candidate[] = []
  sizes.forEach((size, label) => {
    if (size < 0.04 * n || size > 0.97 * n) return
    // The leftmost and rightmost pixel of each row are enough for the convex hull.
    const outline: Point[] = []
    for (let y = 0; y < height; y++) {
      let left = -1
      let right = -1
      for (let x = 0; x < width; x++) {
        if (labels[y * width + x] !== label) continue
        if (left < 0) left = x
        right = x
      }
      if (left >= 0) outline.push({ x: left, y: y + 0.5 }, { x: right + 1, y: y + 0.5 })
    }
    const quad = hullToQuad(convexHull(outline))
    if (!quad || !isConvex(quad)) return
    const border = borderFlags(quad, width, height)
    candidates.push({ quad, border, score: quickScore(quad, border, features) })
  })
  return candidates
}

/** Andrew's monotone chain; clockwise on screen. */
function convexHull(points: Point[]): Point[] {
  const sorted = [...points].sort((p, q) => p.x - q.x || p.y - q.y)
  if (sorted.length < 3) return sorted
  const turn = (o: Point, a: Point, b: Point) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x)
  const lower: Point[] = []
  for (const p of sorted) {
    while (lower.length >= 2 && turn(lower[lower.length - 2]!, lower[lower.length - 1]!, p) <= 0) lower.pop()
    lower.push(p)
  }
  const upper: Point[] = []
  for (let i = sorted.length - 1; i >= 0; i--) {
    const p = sorted[i]!
    while (upper.length >= 2 && turn(upper[upper.length - 2]!, upper[upper.length - 1]!, p) <= 0) upper.pop()
    upper.push(p)
  }
  return [...lower.slice(0, -1), ...upper.slice(0, -1)]
}

/** Drops the hull point whose removal loses the least area until four remain. */
function hullToQuad(hull: Point[]): Quad | null {
  const points = [...hull]
  if (points.length < 4) return null
  while (points.length > 4) {
    let weakest = 0
    let smallest = Infinity
    for (let i = 0; i < points.length; i++) {
      const a = points[(i + points.length - 1) % points.length]!
      const b = points[i]!
      const c = points[(i + 1) % points.length]!
      const area = Math.abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x))
      if (area < smallest) {
        smallest = area
        weakest = i
      }
    }
    points.splice(weakest, 1)
  }
  return orderCorners(points)
}

/** Assumed straightness of a side on the edge of the frame, where there is nothing to measure. */
const BORDER_STRAIGHTNESS = 0.7

/**
 * Moves each side onto the exact edge nearby and returns the corners of the fitted sides, with
 * the mean share of samples per side that lie on the fitted line.
 */
function refineQuad(quad: Quad, border: readonly boolean[], gradient: Gradient, reach: number): { quad: Quad; straightness: number } {
  const centroid = { x: quad.reduce((s, p) => s + p.x, 0) / 4, y: quad.reduce((s, p) => s + p.y, 0) / 4 }
  const fits = [0, 1, 2, 3].map((k) => {
    const p = quad[k]!
    const q = quad[(k + 1) % 4]!
    const line = lineThrough(p, q)
    if (border[k]) return { line, straightness: BORDER_STRAIGHTNESS }
    return refineSide(p, q, line, centroid, gradient, reach) ?? { line, straightness: 0 }
  })
  const straightness = fits.reduce((sum, fit) => sum + fit.straightness, 0) / 4
  const refined = quadFromSides(fits.map((fit) => fit.line) as [Line, Line, Line, Line])
  if (!refined || !isConvex(refined)) return { quad, straightness }
  if (refined.some((corner, k) => Math.hypot(corner.x - quad[k]!.x, corner.y - quad[k]!.y) > 4 * reach)) return { quad, straightness }
  return { quad: refined, straightness }
}

function refineSide(p: Point, q: Point, line: Line, centroid: Point, gradient: Gradient, reach: number): { line: Line; straightness: number } | null {
  const { width, height, gx, gy } = gradient
  const outward = line.a * centroid.x + line.b * centroid.y - line.c > 0 ? -1 : 1
  const nx = line.a * outward
  const ny = line.b * outward
  const length = Math.hypot(q.x - p.x, q.y - p.y)
  const count = Math.max(8, Math.round(length / 3))
  const step = 0.5
  const offsets = Math.round(reach / step)

  // Edge response across the side at each sample.
  const profiles: Float32Array[] = []
  const bases: Point[] = []
  for (let s = 0; s < count; s++) {
    const t = 0.08 + (0.84 * (s + 0.5)) / count
    const base = { x: p.x + (q.x - p.x) * t, y: p.y + (q.y - p.y) * t }
    const profile = new Float32Array(offsets * 2 + 1)
    for (let o = -offsets; o <= offsets; o++) {
      const x = base.x + nx * o * step
      const y = base.y + ny * o * step
      profile[o + offsets] =
        x < 1 || y < 1 || x > width - 1 || y > height - 1 ? 0 : sampleChannel(gx, width, height, x, y) * nx + sampleChannel(gy, width, height, x, y) * ny
    }
    profiles.push(profile)
    bases.push(base)
  }

  // The sheet's edge changes brightness the same way along the whole side; that sign is kept.
  let polarity = 0
  for (const profile of profiles) {
    let extreme = 0
    for (const value of profile) if (Math.abs(value) > Math.abs(extreme)) extreme = value
    polarity += extreme
  }
  const sign = polarity >= 0 ? 1 : -1

  const peaks: number[] = []
  const found: { point: Point; strength: number }[] = []
  profiles.forEach((profile, s) => {
    let bestIndex = -1
    let bestValue = 0
    for (let o = 1; o < profile.length - 1; o++) {
      const value = sign * profile[o]!
      if (value > bestValue && value >= sign * profile[o - 1]! && value >= sign * profile[o + 1]!) {
        bestValue = value
        bestIndex = o
      }
    }
    if (bestIndex < 0) return
    const before = sign * profile[bestIndex - 1]!
    const after = sign * profile[bestIndex + 1]!
    const curvature = before - 2 * bestValue + after
    const shift = curvature < 0 ? (0.5 * (before - after)) / curvature : 0
    const offset = (bestIndex - offsets + Math.max(-0.5, Math.min(0.5, shift))) * step
    const base = bases[s]!
    peaks.push(bestValue)
    found.push({ point: { x: base.x + nx * offset, y: base.y + ny * offset }, strength: bestValue })
  })
  if (found.length < 5) return null
  const typical = [...peaks].sort((a, b) => a - b)[Math.floor(peaks.length / 2)]!
  const points = found.filter((f) => f.strength >= Math.max(1, 0.3 * typical)).map((f) => f.point)
  if (points.length < Math.max(5, 0.3 * count)) return null
  const fitted = fitLineRobust(points, Math.max(5, 0.3 * count))
  if (!fitted) return null
  const onLine = points.filter((point) => Math.abs(fitted.a * point.x + fitted.b * point.y - fitted.c) <= 1.5).length
  return { line: fitted, straightness: onLine / count }
}

/** Total least squares with Tukey weights: points far off the line (a finger, a shadow) stop counting. */
function fitLineRobust(points: Point[], minInliers: number): Line | null {
  let weights = points.map(() => 1)
  let line: Line | null = null
  for (let iteration = 0; iteration < 5; iteration++) {
    let sw = 0
    let mx = 0
    let my = 0
    points.forEach((p, i) => {
      sw += weights[i]!
      mx += weights[i]! * p.x
      my += weights[i]! * p.y
    })
    if (sw < 1e-6) return null
    mx /= sw
    my /= sw
    let sxx = 0
    let sxy = 0
    let syy = 0
    points.forEach((p, i) => {
      const dx = p.x - mx
      const dy = p.y - my
      sxx += weights[i]! * dx * dx
      sxy += weights[i]! * dx * dy
      syy += weights[i]! * dy * dy
    })
    // Direction of the line: eigenvector of the larger eigenvalue; the normal is perpendicular.
    const angle = 0.5 * Math.atan2(2 * sxy, sxx - syy)
    const a = -Math.sin(angle)
    const b = Math.cos(angle)
    line = { a, b, c: a * mx + b * my }
    const residuals = points.map((p) => a * p.x + b * p.y - line!.c)
    const sortedAbs = residuals.map(Math.abs).sort((u, v) => u - v)
    const scale = Math.max(0.25, 1.4826 * sortedAbs[Math.floor(sortedAbs.length / 2)]!)
    const cutoff = 4.685 * scale
    weights = residuals.map((r) => (Math.abs(r) < cutoff ? (1 - (r / cutoff) ** 2) ** 2 : 0))
  }
  return weights.filter((w) => w > 0).length >= minInliers ? line : null
}
