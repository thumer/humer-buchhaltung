// Plane geometry for scanning: corners, lines, the perspective mapping between a photographed
// sheet and the straight page, and the page's true proportions.
//
// Coordinates are continuous: the pixel in column i and row j covers [i, i+1) x [j, j+1), its
// centre lies at (i + 0.5, j + 0.5). A point therefore scales between resolutions by plain
// multiplication, without half-pixel corrections.

export interface Point {
  x: number
  y: number
}

export interface Size {
  width: number
  height: number
}

/** The four corners of a sheet in the order top left, top right, bottom right, bottom left. */
export type Quad = readonly [Point, Point, Point, Point]

/** A line a·x + b·y = c with a² + b² = 1, so that a·x + b·y − c is the signed distance. */
export interface Line {
  a: number
  b: number
  c: number
}

/** Row-major 3×3 matrix. */
export type Matrix3 = readonly [number, number, number, number, number, number, number, number, number]

export const distance = (p: Point, q: Point) => Math.hypot(p.x - q.x, p.y - q.y)

export function scaleQuad(quad: Quad, factorX: number, factorY = factorX): Quad {
  return quad.map((p) => ({ x: p.x * factorX, y: p.y * factorY })) as unknown as Quad
}

/** Shoelace area; positive for the clockwise order of a Quad on screen (y pointing down). */
export function signedArea(points: readonly Point[]): number {
  let sum = 0
  for (let i = 0; i < points.length; i++) {
    const p = points[i]!
    const q = points[(i + 1) % points.length]!
    sum += p.x * q.y - q.x * p.y
  }
  return sum / 2
}

export const quadArea = (quad: Quad) => Math.abs(signedArea(quad))

/**
 * Puts four points into the order of a Quad: clockwise around their centre, starting with the
 * point nearest to the top left. Works for any convex arrangement, including a sheet that lies
 * almost diagonally.
 */
export function orderCorners(points: readonly Point[]): Quad {
  if (points.length !== 4) throw new Error('A quad needs exactly four points.')
  const cx = points.reduce((sum, p) => sum + p.x, 0) / 4
  const cy = points.reduce((sum, p) => sum + p.y, 0) / 4
  const sorted = [...points].sort((p, q) => Math.atan2(p.y - cy, p.x - cx) - Math.atan2(q.y - cy, q.x - cx))
  let first = 0
  for (let i = 1; i < 4; i++) {
    if (sorted[i]!.x + sorted[i]!.y < sorted[first]!.x + sorted[first]!.y) first = i
  }
  return [0, 1, 2, 3].map((k) => sorted[(first + k) % 4]!) as unknown as Quad
}

/** Whether the corners form a convex quadrilateral that does not cross itself. */
export function isConvex(quad: Quad): boolean {
  let sign = 0
  for (let i = 0; i < 4; i++) {
    const p = quad[i]!
    const q = quad[(i + 1) % 4]!
    const r = quad[(i + 2) % 4]!
    const cross = (q.x - p.x) * (r.y - q.y) - (q.y - p.y) * (r.x - q.x)
    if (Math.abs(cross) < 1e-9) return false
    const current = Math.sign(cross)
    if (sign !== 0 && current !== sign) return false
    sign = current
  }
  return true
}

/** Interior angle at each corner in degrees. */
export function cornerAngles(quad: Quad): number[] {
  return quad.map((p, i) => {
    const prev = quad[(i + 3) % 4]!
    const next = quad[(i + 1) % 4]!
    const ax = prev.x - p.x
    const ay = prev.y - p.y
    const bx = next.x - p.x
    const by = next.y - p.y
    const cos = (ax * bx + ay * by) / (Math.hypot(ax, ay) * Math.hypot(bx, by) || 1)
    return (Math.acos(Math.max(-1, Math.min(1, cos))) * 180) / Math.PI
  })
}

export function lineThrough(p: Point, q: Point): Line {
  const dx = q.x - p.x
  const dy = q.y - p.y
  const length = Math.hypot(dx, dy) || 1
  const a = -dy / length
  const b = dx / length
  return { a, b, c: a * p.x + b * p.y }
}

/** The crossing point, or null for (nearly) parallel lines. */
export function intersect(l: Line, m: Line): Point | null {
  const det = l.a * m.b - l.b * m.a
  if (Math.abs(det) < 1e-9) return null
  return { x: (l.c * m.b - l.b * m.c) / det, y: (l.a * m.c - l.c * m.a) / det }
}

/** The corners where consecutive sides meet; null if two neighbouring sides are parallel. */
export function quadFromSides(sides: readonly [Line, Line, Line, Line]): Quad | null {
  const corners: Point[] = []
  for (let i = 0; i < 4; i++) {
    const corner = intersect(sides[(i + 3) % 4]!, sides[i]!)
    if (!corner) return null
    corners.push(corner)
  }
  return corners as unknown as Quad
}

/** Side i runs from corner i to corner i + 1: top, right, bottom, left. */
export const quadSides = (quad: Quad): [Line, Line, Line, Line] =>
  [0, 1, 2, 3].map((i) => lineThrough(quad[i]!, quad[(i + 1) % 4]!)) as [Line, Line, Line, Line]

/** A rectangle inset from the edges of the frame: where the corners start when nothing was found. */
export function insetQuad(size: Size, fraction = 0.08): Quad {
  const dx = size.width * fraction
  const dy = size.height * fraction
  return [
    { x: dx, y: dy },
    { x: size.width - dx, y: dy },
    { x: size.width - dx, y: size.height - dy },
    { x: dx, y: size.height - dy },
  ]
}

export function clampQuad(quad: Quad, size: Size): Quad {
  return quad.map((p) => ({
    x: Math.min(size.width, Math.max(0, p.x)),
    y: Math.min(size.height, Math.max(0, p.y)),
  })) as unknown as Quad
}

/**
 * The homography H with H·from[i] ~ to[i] for four point pairs, solved directly as the 8×8
 * linear system with h33 = 1.
 */
export function homography(from: readonly Point[], to: readonly Point[]): Matrix3 {
  const rows: number[][] = []
  for (let i = 0; i < 4; i++) {
    const { x, y } = from[i]!
    const { x: u, y: v } = to[i]!
    rows.push([x, y, 1, 0, 0, 0, -u * x, -u * y, u])
    rows.push([0, 0, 0, x, y, 1, -v * x, -v * y, v])
  }
  const h = solveLinear(rows)
  return [h[0]!, h[1]!, h[2]!, h[3]!, h[4]!, h[5]!, h[6]!, h[7]!, 1]
}

export function applyHomography(h: Matrix3, x: number, y: number): Point {
  const w = h[6] * x + h[7] * y + h[8]
  return { x: (h[0] * x + h[1] * y + h[2]) / w, y: (h[3] * x + h[4] * y + h[5]) / w }
}

/** Gaussian elimination with partial pivoting on an augmented n×(n+1) matrix. */
function solveLinear(augmented: number[][]): number[] {
  const n = augmented.length
  const m = augmented.map((row) => [...row])
  for (let col = 0; col < n; col++) {
    let pivot = col
    for (let row = col + 1; row < n; row++) {
      if (Math.abs(m[row]![col]!) > Math.abs(m[pivot]![col]!)) pivot = row
    }
    if (Math.abs(m[pivot]![col]!) < 1e-12) throw new Error('The corners do not span a plane.')
    ;[m[col], m[pivot]] = [m[pivot]!, m[col]!]
    const pivotRow = m[col]!
    for (let row = 0; row < n; row++) {
      if (row === col) continue
      const target = m[row]!
      const factor = target[col]! / pivotRow[col]!
      if (factor === 0) continue
      for (let k = col; k <= n; k++) target[k] = target[k]! - factor * pivotRow[k]!
    }
  }
  return m.map((row, i) => row[n]! / row[i]!)
}

/**
 * Width divided by height of the real sheet, from its photographed corners.
 *
 * A sheet photographed at an angle looks shorter in the direction it is tilted; the ratio of
 * the side lengths in the photo would squash an A4 page. The method of Zhang and He
 * ("Whiteboard scanning and image enhancement", 2007) recovers the focal length from the
 * vanishing points of the two pairs of sides, assuming the optical centre in the middle of the
 * frame, and with it the true proportions. When the photo is nearly frontal the focal length
 * cannot be recovered; a typical phone camera (field of view about 65°) is assumed then, which
 * is exact enough because the perspective is weak in that case.
 *
 * @param frame size of the whole photo the corners refer to (not a crop of it)
 */
export function estimateAspectRatio(quad: Quad, frame: Size): number {
  const u0 = frame.width / 2
  const v0 = frame.height / 2
  const longSide = Math.max(frame.width, frame.height)
  // Zhang and He number the corners m1 (0,0), m2 (w,0), m3 (0,h), m4 (w,h).
  const m1 = [quad[0].x - u0, quad[0].y - v0, 1] as const
  const m2 = [quad[1].x - u0, quad[1].y - v0, 1] as const
  const m3 = [quad[3].x - u0, quad[3].y - v0, 1] as const
  const m4 = [quad[2].x - u0, quad[2].y - v0, 1] as const

  const k2 = dot(cross(m1, m4), m3) / dot(cross(m2, m4), m3)
  const k3 = dot(cross(m1, m4), m2) / dot(cross(m3, m4), m2)
  const n2 = [k2 * m2[0] - m1[0], k2 * m2[1] - m1[1], k2 * m2[2] - m1[2]] as const
  const n3 = [k3 * m3[0] - m1[0], k3 * m3[1] - m1[1], k3 * m3[2] - m1[2]] as const

  const fallback = 0.75 * longSide
  let f2 = fallback * fallback
  // The focal length follows from the two vanishing points; when one pair of sides is (nearly)
  // parallel in the photo, its vanishing point lies at infinity and the estimate is noise.
  const converging = Math.min(sideAngle(quad[0], quad[1], quad[3], quad[2]), sideAngle(quad[0], quad[3], quad[1], quad[2]))
  if (converging > 2) {
    const estimate = -(n2[0] * n3[0] + n2[1] * n3[1]) / (n2[2] * n3[2])
    // Only a focal length a phone or webcam can have (field of view between about 20° and 110°).
    if (estimate > (0.35 * longSide) ** 2 && estimate < (3 * longSide) ** 2) f2 = estimate
  }

  const width2 = (n2[0] * n2[0] + n2[1] * n2[1]) / f2 + n2[2] * n2[2]
  const height2 = (n3[0] * n3[0] + n3[1] * n3[1]) / f2 + n3[2] * n3[2]
  const ratio = Math.sqrt(width2 / height2)
  if (Number.isFinite(ratio) && ratio > 0.05 && ratio < 20) return ratio

  // Degenerate corners (a dragged handle on top of another): the mean side lengths still give an answer.
  const width = (distance(quad[0], quad[1]) + distance(quad[3], quad[2])) / 2
  const height = (distance(quad[0], quad[3]) + distance(quad[1], quad[2])) / 2
  return width / Math.max(height, 1e-6)
}

/** Angle in degrees between the line p→q and the line r→s, ignoring direction. */
function sideAngle(p: Point, q: Point, r: Point, s: Point): number {
  const a = Math.atan2(q.y - p.y, q.x - p.x)
  const b = Math.atan2(s.y - r.y, s.x - r.x)
  const d = Math.abs(a - b) % Math.PI
  return (Math.min(d, Math.PI - d) * 180) / Math.PI
}

type Vec3 = readonly [number, number, number]

const cross = (a: Vec3, b: Vec3): Vec3 => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]
const dot = (a: Vec3, b: Vec3) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
