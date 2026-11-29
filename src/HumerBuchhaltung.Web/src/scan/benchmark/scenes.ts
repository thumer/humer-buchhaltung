// Invented photos of paper for measuring the detection: a sheet with lines of "text" lying on
// a table, photographed by a pinhole camera from a chosen angle. The camera model is computed
// here independently of geometry.ts, so that a mistake there cannot hide itself.
// Not part of the application bundle; used by run.ts and in the browser for trying the page.

import type { Point, Quad } from '../geometry.ts'
import { gaussianBlur, type Raster } from '../raster.ts'

export interface Scene {
  name: string
  /** Size of the photo in pixels. */
  width: number
  height: number
  /** Size of the sheet in millimetres. */
  paper: { width: number; height: number }
  /** Distance of the sheet's centre from the camera in millimetres, and its offset in the picture plane. */
  distance: number
  offset?: { x: number; y: number }
  /** Rotation in degrees: tilt forward/back, tilt sideways, turn on the table. */
  tilt: number
  roll?: number
  turn: number
  background: 'wood' | 'dark' | 'light' | 'gray'
  paperColor?: [number, number, number]
  content: 'letter' | 'invoice' | 'receipt'
  /** Strength of a shadow falling across the sheet, 0 to 1. */
  shadow?: number
  noise?: number
  /** Out of focus or shaken: Gaussian blur in pixels. */
  blur?: number
  /** A thumb over the sheet: an ellipse, in fractions of the photo's width and height. */
  finger?: { x: number; y: number; rx: number; ry: number }
  /** Leave the sheet out: a photo without a document. */
  empty?: boolean
  seed: number
}

export interface RenderedScene {
  image: Raster
  /** True corners in the order of a Quad (top left of the sheet first). */
  corners: Quad
}

/** Field of view of a typical phone main camera across the longer side: about 69° (deliberately not the 0.75 that geometry.ts assumes). */
const focalFactor = 0.72

export function renderScene(scene: Scene): RenderedScene {
  const { width, height } = scene
  const f = focalFactor * Math.max(width, height)
  const cx = width / 2
  const cy = height / 2
  const rotation = rotationMatrix(scene.tilt, scene.roll ?? 0, scene.turn)
  const center = [scene.offset?.x ?? 0, scene.offset?.y ?? 0, scene.distance] as const
  const normal = [rotation[2], rotation[5], rotation[8]] as const
  const random = mulberry32(scene.seed)
  const words = layout(scene, mulberry32(scene.seed + 1))
  const paperColor = scene.paperColor ?? [236, 234, 226]
  const noise = scene.noise ?? 3
  const planes = [0, 1, 2].map(() => ({ width, height, data: new Float32Array(width * height) }))
  const sub = [1 / 6, 0.5, 5 / 6]

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      let r = 0
      let g = 0
      let b = 0
      for (const sy of sub) {
        for (const sx of sub) {
          const dx = (x + sx - cx) / f
          const dy = (y + sy - cy) / f
          let color: [number, number, number] | null = null
          const finger = scene.finger
          if (finger && ((x + sx) / width - finger.x) ** 2 / finger.rx ** 2 + ((y + sy) / height - finger.y) ** 2 / finger.ry ** 2 <= 1) {
            const shade = 1 - 0.25 * Math.abs((x + sx) / width - finger.x) / finger.rx
            color = [205 * shade, 150 * shade, 125 * shade]
          }
          if (!color && !scene.empty) {
            // Ray from the camera through the pixel, meeting the plane of the sheet.
            const denominator = normal[0] * dx + normal[1] * dy + normal[2]
            const t = (normal[0] * center[0] + normal[1] * center[1] + normal[2] * center[2]) / denominator
            const px = t * dx - center[0]
            const py = t * dy - center[1]
            const pz = t - center[2]
            // Into the coordinates of the sheet (transpose of the rotation).
            const u = rotation[0] * px + rotation[3] * py + rotation[6] * pz
            const v = rotation[1] * px + rotation[4] * py + rotation[7] * pz
            const halfW = scene.paper.width / 2
            const halfH = scene.paper.height / 2
            if (t > 0 && Math.abs(u) <= halfW && Math.abs(v) <= halfH) {
              color = paperAt(u + halfW, v + halfH, scene, words, paperColor)
            }
          }
          color ??= backgroundAt(x + sx, y + sy, scene)
          r += color[0]
          g += color[1]
          b += color[2]
        }
      }
      const i = y * width + x
      planes[0]!.data[i] = r / 9
      planes[1]!.data[i] = g / 9
      planes[2]!.data[i] = b / 9
    }
  }

  const blurred = planes.map((plane) => gaussianBlur(plane, scene.blur ?? 0))
  const data = new Uint8ClampedArray(width * height * 4)
  for (let i = 0; i < width * height; i++) {
    const n = noise * gaussian(random)
    data[i * 4] = blurred[0]!.data[i]! + n
    data[i * 4 + 1] = blurred[1]!.data[i]! + n
    data[i * 4 + 2] = blurred[2]!.data[i]! + n
    data[i * 4 + 3] = 255
  }

  const project = (u: number, v: number): Point => {
    const px = rotation[0] * u + rotation[1] * v + center[0]
    const py = rotation[3] * u + rotation[4] * v + center[1]
    const pz = rotation[6] * u + rotation[7] * v + center[2]
    return { x: cx + (f * px) / pz, y: cy + (f * py) / pz }
  }
  const halfW = scene.paper.width / 2
  const halfH = scene.paper.height / 2
  const corners: Quad = [project(-halfW, -halfH), project(halfW, -halfH), project(halfW, halfH), project(-halfW, halfH)]
  return { image: { width, height, data }, corners }
}

type Matrix = [number, number, number, number, number, number, number, number, number]

/** Rotation R = Rz(turn) · Ry(roll) · Rx(tilt), row-major. */
function rotationMatrix(tiltDeg: number, rollDeg: number, turnDeg: number): Matrix {
  const [a, b, c] = [tiltDeg, rollDeg, turnDeg].map((d) => (d * Math.PI) / 180) as [number, number, number]
  const rx = [1, 0, 0, 0, Math.cos(a), -Math.sin(a), 0, Math.sin(a), Math.cos(a)]
  const ry = [Math.cos(b), 0, Math.sin(b), 0, 1, 0, -Math.sin(b), 0, Math.cos(b)]
  const rz = [Math.cos(c), -Math.sin(c), 0, Math.sin(c), Math.cos(c), 0, 0, 0, 1]
  return multiply(rz, multiply(ry, rx))
}

function multiply(p: readonly number[], q: readonly number[]): Matrix {
  const out = new Array<number>(9).fill(0)
  for (let i = 0; i < 3; i++) {
    for (let j = 0; j < 3; j++) {
      for (let k = 0; k < 3; k++) out[i * 3 + j]! += p[i * 3 + k]! * q[k * 3 + j]!
    }
  }
  return out as Matrix
}

interface Box {
  x: number
  y: number
  w: number
  h: number
  shade: number
}

/** Dark boxes where the sheet carries print: words in lines, a heading, for invoices a ruled table. */
function layout(scene: Scene, random: () => number): Box[] {
  const { width, height } = scene.paper
  const boxes: Box[] = []
  const margin = scene.content === 'receipt' ? 6 : 20
  const lineHeight = scene.content === 'receipt' ? 4.2 : 6.5
  const glyph = scene.content === 'receipt' ? 2.2 : 2.6
  // A heading.
  boxes.push({ x: margin, y: margin, w: (width - 2 * margin) * 0.55, h: scene.content === 'receipt' ? 4 : 7, shade: 30 })
  for (let y = margin + 16; y < height - margin; y += lineHeight) {
    if (scene.content === 'invoice' && y > height * 0.45 && y < height * 0.7) continue
    let x = margin
    const end = width - margin - random() * (width * 0.25)
    while (x < end) {
      const w = 3 + random() * 14
      boxes.push({ x, y, w: Math.min(w, end - x), h: glyph, shade: 35 + random() * 25 })
      x += w + 2 + random() * 2
    }
  }
  if (scene.content === 'invoice') {
    // The ruled table: thin lines over the full width, a classic trap for edge detection.
    const top = height * 0.45
    const bottom = height * 0.7
    for (let y = top; y <= bottom + 0.1; y += (bottom - top) / 5) boxes.push({ x: margin, y, w: width - 2 * margin, h: 0.5, shade: 50 })
    for (const x of [margin, width * 0.6, width * 0.8, width - margin]) boxes.push({ x, y: top, w: 0.5, h: bottom - top, shade: 50 })
  }
  return boxes
}

function paperAt(u: number, v: number, scene: Scene, boxes: Box[], base: [number, number, number]): [number, number, number] {
  let light = 1
  if (scene.shadow) {
    // A soft shadow across the sheet from the upper right, as from a hand or a phone.
    const t = (u / scene.paper.width + (1 - v / scene.paper.height)) / 2
    light = 1 - scene.shadow * Math.max(0, Math.min(1, (t - 0.45) * 3))
  }
  for (const box of boxes) {
    if (u >= box.x && u <= box.x + box.w && v >= box.y && v <= box.y + box.h) {
      return [box.shade * light, box.shade * light, box.shade * light]
    }
  }
  return [base[0] * light, base[1] * light, base[2] * light]
}

function backgroundAt(x: number, y: number, scene: Scene): [number, number, number] {
  switch (scene.background) {
    case 'wood': {
      // Grain running across the picture, with knots of darker wood.
      const grain = Math.sin(y * 0.09 + Math.sin(x * 0.012) * 4) * 0.5 + 0.5
      const fine = Math.sin(y * 0.6 + x * 0.02) * 0.5 + 0.5
      const k = 0.75 + 0.2 * grain + 0.05 * fine
      return [150 * k, 105 * k, 70 * k]
    }
    case 'dark': {
      const pattern = (Math.sin(x * 0.35) * Math.sin(y * 0.33) + 1) * 8
      return [48 + pattern, 50 + pattern, 56 + pattern]
    }
    case 'light': {
      const pattern = (Math.sin(x * 0.05 + y * 0.03) + 1) * 3
      return [206 + pattern, 206 + pattern, 202 + pattern]
    }
    case 'gray': {
      const pattern = (Math.sin(x * 0.21) + Math.sin(y * 0.17)) * 6
      return [118 + pattern, 120 + pattern, 124 + pattern]
    }
  }
}

function mulberry32(seed: number): () => number {
  let a = seed >>> 0
  return () => {
    a = (a + 0x6d2b79f5) >>> 0
    let t = a
    t = Math.imul(t ^ (t >>> 15), t | 1)
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61)
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}

function gaussian(random: () => number): number {
  const u = Math.max(1e-9, random())
  return Math.sqrt(-2 * Math.log(u)) * Math.cos(2 * Math.PI * random())
}

/** The scenes of the benchmark: the situations the owner will meet with real receipts. */
export const SCENES: readonly Scene[] = [
  { name: 'A4 at an angle on wood', width: 1024, height: 768, paper: { width: 210, height: 297 }, distance: 520, tilt: 25, turn: 8, background: 'wood', content: 'letter', seed: 1 },
  { name: 'A4 strongly tilted (40°)', width: 1024, height: 768, paper: { width: 210, height: 297 }, distance: 470, tilt: 40, roll: 10, turn: -5, background: 'gray', content: 'letter', seed: 2 },
  { name: 'Low contrast with shadow', width: 1024, height: 768, paper: { width: 210, height: 297 }, distance: 520, tilt: 15, turn: 12, background: 'light', content: 'letter', shadow: 0.35, seed: 3 },
  { name: 'Narrow receipt on dark cloth', width: 768, height: 1024, paper: { width: 80, height: 240 }, distance: 330, tilt: 20, turn: 14, background: 'dark', paperColor: [240, 240, 236], content: 'receipt', seed: 4 },
  { name: 'Page filling the frame', width: 768, height: 1024, paper: { width: 210, height: 297 }, distance: 300, tilt: 6, turn: 1.5, background: 'gray', content: 'letter', seed: 5 },
  { name: 'Invoice with ruled table', width: 768, height: 1024, paper: { width: 210, height: 297 }, distance: 420, tilt: 18, roll: -12, turn: -10, background: 'gray', content: 'invoice', seed: 6 },
  { name: 'Long receipt on wood', width: 768, height: 1024, paper: { width: 80, height: 320 }, distance: 380, tilt: 12, turn: -24, background: 'wood', paperColor: [244, 242, 236], content: 'receipt', seed: 7 },
  { name: 'Live frame 480 px, blurred, noisy', width: 360, height: 480, paper: { width: 210, height: 297 }, distance: 500, tilt: 22, roll: 8, turn: 6, background: 'wood', content: 'letter', blur: 1.2, noise: 7, seed: 9 },
  { name: 'Thumb over the bottom edge', width: 768, height: 1024, paper: { width: 210, height: 297 }, distance: 450, tilt: 15, turn: -4, background: 'gray', content: 'letter', finger: { x: 0.45, y: 0.86, rx: 0.09, ry: 0.13 }, seed: 10 },
  { name: 'Corner outside the frame', width: 768, height: 1024, paper: { width: 210, height: 297 }, distance: 330, offset: { x: 45, y: 30 }, tilt: 10, turn: 7, background: 'dark', content: 'letter', seed: 11 },
  { name: 'White paper on white table', width: 1024, height: 768, paper: { width: 210, height: 297 }, distance: 520, tilt: 18, turn: 5, background: 'light', paperColor: [222, 222, 218], content: 'letter', seed: 12 },
  { name: 'No document (table only)', width: 1024, height: 768, paper: { width: 210, height: 297 }, distance: 520, tilt: 0, turn: 0, background: 'wood', content: 'letter', empty: true, seed: 8 },
]
