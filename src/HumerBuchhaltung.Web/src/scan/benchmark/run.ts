// Measures the detection against invented photos with known corners: `npm run scan:benchmark`.
// Prints per scene how far the found corners lie from the true ones and how well the page's
// proportions are recovered. Runs under Node (type stripping), without a browser.

import { detectDocument } from '../detect.ts'
import { FOUND_THRESHOLD } from '../settings.ts'
import { distance, estimateAspectRatio, type Quad } from '../geometry.ts'
import { downscale } from '../raster.ts'
import { renderScene, SCENES } from './scenes.ts'

const rows: string[][] = [['scene', 'found', 'confidence', 'mean error', 'max error', 'max % of diag', 'aspect error', 'ms']]
// A sheet not found, a sheet seen where there is none, or corners more than 1 % of the diagonal off.
const failed: string[] = []

for (const scene of SCENES) {
  const { image, corners } = renderScene(scene)
  // The application detects on a copy of at most 1024 px; the scenes are that size already.
  const input = downscale(image, 1024)
  const started = performance.now()
  const result = detectDocument(input)
  const ms = performance.now() - started

  if (scene.empty) {
    rows.push([scene.name, result.quad ? 'FALSE POSITIVE' : 'no (correct)', result.confidence.toFixed(2), '', '', '', '', ms.toFixed(0)])
    if (result.quad) failed.push(scene.name)
    continue
  }
  if (!result.quad) {
    rows.push([scene.name, 'NO', result.confidence.toFixed(2), '', '', '', '', ms.toFixed(0)])
    failed.push(scene.name)
    continue
  }
  // A corner outside the photo cannot be found; only the visible ones are measured.
  const visible = corners.map((c) => c.x >= 0 && c.y >= 0 && c.x <= image.width && c.y <= image.height)
  const errors = cornerErrors(result.quad, corners).filter((_, i) => visible[i])
  const diagonal = Math.hypot(image.width, image.height)
  const trueRatio = scene.paper.width / scene.paper.height
  const ratio = estimateAspectRatio(result.quad, image)
  if (Math.max(...errors) > 0.01 * diagonal) failed.push(scene.name)
  rows.push([
    scene.name,
    errors.length === 4 ? 'yes' : `yes (${errors.length} corners in frame)`,
    result.confidence.toFixed(2),
    `${(errors.reduce((s, e) => s + e, 0) / 4).toFixed(2)} px`,
    `${Math.max(...errors).toFixed(2)} px`,
    `${((100 * Math.max(...errors)) / diagonal).toFixed(2)} %`,
    `${((100 * (ratio - trueRatio)) / trueRatio).toFixed(1)} %`,
    ms.toFixed(0),
  ])
}

const widths = rows[0]!.map((_, column) => Math.max(...rows.map((row) => row[column]!.length)))
for (const row of rows) console.log(row.map((cell, column) => cell.padEnd(widths[column]!)).join('  '))
console.log(`\nThreshold for "found": ${FOUND_THRESHOLD}`)
if (failed.length > 0) {
  console.log(`FAILED: ${failed.join(', ')}`)
  process.exitCode = 1
}

/** Corner distances, matching the found corners to the true ones in the best of the four rotations. */
function cornerErrors(found: Quad, truth: Quad): number[] {
  let best: number[] = []
  for (let shift = 0; shift < 4; shift++) {
    const errors = truth.map((corner, i) => distance(corner, found[(i + shift) % 4]!))
    if (best.length === 0 || errors.reduce((s, e) => s + e, 0) < best.reduce((s, e) => s + e, 0)) best = errors
  }
  return best
}
