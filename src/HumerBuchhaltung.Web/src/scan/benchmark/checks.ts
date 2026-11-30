// Checks of the scanner's pure parts: `npm run scan:check`. Runs under Node (type stripping),
// without a browser and without a test framework; exits with 1 when a check fails.
//
// What is checked: the geometry behind straightening (corners, perspective mapping, true
// proportions), the size of the straightened page, the order of pages (add, replace, move,
// remove and bring back, turn, the upper bound), the PDF (structure, offsets, page sizes,
// rotation, identical bytes for identical pages), the darkness check, the paper flattening and
// the automatic capture. The detection itself is measured by `npm run scan:benchmark`.

import assert from 'node:assert/strict'
import { createAutoCapture } from '../autoCapture.ts'
import { enhance } from '../enhance.ts'
import { applyHomography, estimateAspectRatio, homography, insetQuad, isConvex, orderCorners, type Point, type Quad } from '../geometry.ts'
import { MAX_PAGES, reducePages, rotateClockwise, type PageAction } from '../pageList.ts'
import { buildPdf, jpegInfo, pageSize } from '../pdf.ts'
import { DARK_PAPER_LEVEL, isTooDark, paperLevel } from '../quality.ts'
import { createRaster, type Raster } from '../raster.ts'
import { scanFileName } from '../save.ts'
import { DEFAULT_LIMITS, planOutput, warpPerspective } from '../warp.ts'

const failures: string[] = []
let passed = 0

async function check(name: string, run: () => void | Promise<void>) {
  try {
    await run()
    passed++
  } catch (error) {
    failures.push(`${name}: ${error instanceof Error ? error.message : String(error)}`)
  }
}

const near = (actual: number, expected: number, tolerance: number, what: string) =>
  assert.ok(Math.abs(actual - expected) <= tolerance, `${what}: ${actual} is not within ${tolerance} of ${expected}`)

// --- Geometry --------------------------------------------------------------------------------

await check('orderCorners puts shuffled corners into the order top left, top right, bottom right, bottom left', () => {
  const quad = orderCorners([
    { x: 90, y: 110 },
    { x: 10, y: 5 },
    { x: 5, y: 100 },
    { x: 100, y: 0 },
  ])
  assert.deepEqual(quad, [
    { x: 10, y: 5 },
    { x: 100, y: 0 },
    { x: 90, y: 110 },
    { x: 5, y: 100 },
  ])
})

await check('isConvex accepts a sheet and rejects crossed corners', () => {
  assert.equal(isConvex(insetQuad({ width: 100, height: 140 })), true)
  const crossed: Quad = [
    { x: 0, y: 0 },
    { x: 100, y: 140 },
    { x: 100, y: 0 },
    { x: 0, y: 140 },
  ]
  assert.equal(isConvex(crossed), false)
})

await check('homography maps the four corners exactly and lines stay lines', () => {
  const from: Point[] = [
    { x: 0, y: 0 },
    { x: 210, y: 0 },
    { x: 210, y: 297 },
    { x: 0, y: 297 },
  ]
  const to: Point[] = [
    { x: 120, y: 80 },
    { x: 900, y: 140 },
    { x: 980, y: 1300 },
    { x: 60, y: 1180 },
  ]
  const h = homography(from, to)
  from.forEach((p, i) => {
    const q = applyHomography(h, p.x, p.y)
    near(q.x, to[i]!.x, 1e-6, `x of corner ${i}`)
    near(q.y, to[i]!.y, 1e-6, `y of corner ${i}`)
  })
  // The middle of the top edge lies on the line between the mapped top corners.
  const mid = applyHomography(h, 105, 0)
  const cross = (to[1]!.x - to[0]!.x) * (mid.y - to[0]!.y) - (to[1]!.y - to[0]!.y) * (mid.x - to[0]!.x)
  near(cross, 0, 1e-6, 'collinearity')
})

/** Corners of a sheet (in mm) photographed by a pinhole camera, independent of geometry.ts. */
function photograph(paper: { width: number; height: number }, tiltDegrees: number, frame: { width: number; height: number }): Quad {
  const f = 0.72 * Math.max(frame.width, frame.height)
  const t = (tiltDegrees * Math.PI) / 180
  const distance = 450
  const corners = [
    [-paper.width / 2, -paper.height / 2],
    [paper.width / 2, -paper.height / 2],
    [paper.width / 2, paper.height / 2],
    [-paper.width / 2, paper.height / 2],
  ] as const
  // The sheet tilted about its horizontal axis, its centre straight ahead of the camera.
  return corners.map(([x, y]) => {
    const yy = y * Math.cos(t)
    const z = distance + y * Math.sin(t)
    return { x: frame.width / 2 + (f * x) / z, y: frame.height / 2 + (f * yy) / z }
  }) as unknown as Quad
}

await check('estimateAspectRatio recovers A4 from a frontal photo', () => {
  const quad = photograph({ width: 210, height: 297 }, 0, { width: 3024, height: 4032 })
  near(estimateAspectRatio(quad, { width: 3024, height: 4032 }), 210 / 297, 0.005, 'ratio')
})

await check('estimateAspectRatio recovers A4 from a photo tilted by 35°', () => {
  const frame = { width: 3024, height: 4032 }
  const quad = photograph({ width: 210, height: 297 }, 35, frame)
  // The plain side lengths would be far off; the perspective correction is not.
  near(estimateAspectRatio(quad, frame), 210 / 297, 0.02 * (210 / 297), 'ratio')
})

await check('estimateAspectRatio recovers a long receipt', () => {
  const frame = { width: 3024, height: 4032 }
  const quad = photograph({ width: 80, height: 260 }, 25, frame)
  near(estimateAspectRatio(quad, frame), 80 / 260, 0.02 * (80 / 260), 'ratio')
})

// --- Straightened page -------------------------------------------------------------------------

await check('planOutput keeps the proportions, never enlarges and stays within the limits', () => {
  const frame = { width: 3024, height: 4032 }
  const big = insetQuad(frame, 0.02)
  const size = planOutput(big, frame)
  assert.ok(size.width * size.height <= DEFAULT_LIMITS.maxArea * 1.001, `area ${size.width * size.height}`)
  near(size.width / size.height, 3024 / 4032, 0.01, 'ratio')
  const small = insetQuad({ width: 400, height: 600 }, 0)
  const smallSize = planOutput(small, { width: 400, height: 600 })
  assert.ok(smallSize.width <= 400 && smallSize.height <= 600, `enlarged to ${smallSize.width} × ${smallSize.height}`)
})

await check('warpPerspective of the whole frame returns the picture unchanged', () => {
  const source = createRaster(40, 30)
  for (let i = 0; i < source.data.length; i += 4) {
    const pixel = i / 4
    source.data[i] = (pixel * 7) % 256
    source.data[i + 1] = (pixel * 13) % 256
    source.data[i + 2] = (pixel * 3) % 256
    source.data[i + 3] = 255
  }
  const out = warpPerspective(source, insetQuad({ width: 40, height: 30 }, 0), { width: 40, height: 30 })
  let worst = 0
  for (let i = 0; i < out.data.length; i++) worst = Math.max(worst, Math.abs(out.data[i]! - source.data[i]!))
  assert.ok(worst <= 1, `largest difference ${worst}`)
})

// --- Pages -------------------------------------------------------------------------------------

type Page = { id: string; rotation: 0 | 90 | 180 | 270 }
const page = (id: string): Page => ({ id, rotation: 0 })
const apply = (pages: readonly Page[], ...actions: PageAction<Page>[]) => actions.reduce<readonly Page[]>((all, action) => reducePages(all, action), pages)
const ids = (pages: readonly Page[]) => pages.map((p) => p.id).join('')

await check('pages: add, move within bounds, remove and bring back at the same place', () => {
  let pages = apply([], { type: 'add', page: page('a') }, { type: 'add', page: page('b') }, { type: 'add', page: page('c') })
  assert.equal(ids(pages), 'abc')
  pages = apply(pages, { type: 'move', id: 'c', delta: -1 })
  assert.equal(ids(pages), 'acb')
  assert.equal(ids(apply(pages, { type: 'move', id: 'a', delta: -1 })), 'acb', 'the first page cannot move forward')
  assert.equal(ids(apply(pages, { type: 'move', id: 'b', delta: 1 })), 'acb', 'the last page cannot move back')
  const removed = pages[1]!
  pages = apply(pages, { type: 'remove', id: 'c' })
  assert.equal(ids(pages), 'ab')
  pages = apply(pages, { type: 'restore', page: removed, index: 1 })
  assert.equal(ids(pages), 'acb')
  assert.equal(ids(apply(pages, { type: 'restore', page: removed, index: 0 })), 'acb', 'a page present is not brought back twice')
})

await check('pages: a page taken again keeps its place', () => {
  const pages = apply([page('a'), page('b'), page('c')], { type: 'replace', id: 'b', page: page('x') })
  assert.equal(ids(pages), 'axc')
})

await check(`pages: at most ${MAX_PAGES} in one scan`, () => {
  let pages: readonly Page[] = []
  for (let i = 0; i < MAX_PAGES + 3; i++) pages = reducePages(pages, { type: 'add', page: page(`p${i}`) })
  assert.equal(pages.length, MAX_PAGES)
})

await check('pages: four quarter turns come back to the start', () => {
  assert.deepEqual([0, 1, 2, 3].reduce<(0 | 90 | 180 | 270)[]>((turns) => [...turns, rotateClockwise(turns.at(-1)!)], [0]), [0, 90, 180, 270, 0])
})

// --- PDF ---------------------------------------------------------------------------------------

/** The header of a JPEG (start, frame header, end): all the PDF writer reads of it. */
function fakeJpeg(width: number, height: number, components: 1 | 3): Uint8Array {
  const frame = [0xff, 0xc0, 0x00, 8 + 3 * components, 8, height >> 8, height & 255, width >> 8, width & 255, components]
  for (let c = 0; c < components; c++) frame.push(c + 1, 0x11, 0)
  // An application segment before the frame header, as browsers write one.
  return new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0x00, 0x04, 0x4a, 0x46, ...frame, 0xff, 0xd9])
}

const text = async (blob: Blob) => new TextDecoder('latin1').decode(await blob.arrayBuffer())

await check('jpegInfo reads size and colour channels and refuses what is no JPEG', () => {
  assert.deepEqual(jpegInfo(fakeJpeg(1880, 2660, 3)), { width: 1880, height: 2660, components: 3 })
  assert.throws(() => jpegInfo(new Uint8Array([0x89, 0x50, 0x4e, 0x47])))
})

await check('pageSize fits every page into A4 with its own proportions', () => {
  assert.deepEqual(pageSize(2100, 2970), { width: 595.28, height: 841.89 })
  const receipt = pageSize(800, 2600)
  near(receipt.height, 841.89, 0.01, 'receipt height')
  near(receipt.width / receipt.height, 800 / 2600, 0.001, 'receipt ratio')
  const landscape = pageSize(2970, 2100)
  near(landscape.width, 841.89, 0.01, 'landscape width')
})

await check('buildPdf writes a well-formed PDF: objects, offsets, pages, sizes, rotation', async () => {
  const jpegs = [fakeJpeg(1880, 2660, 3), fakeJpeg(800, 2600, 1)]
  const pdf = buildPdf(
    [
      { jpeg: jpegs[0]!, rotation: 0 },
      { jpeg: jpegs[1]!, rotation: 90 },
    ],
    new Date(2026, 10, 29, 14, 32, 5),
  )
  assert.equal(pdf.type, 'application/pdf')
  const body = await text(pdf)
  assert.ok(body.startsWith('%PDF-1.4\n'), 'header')
  assert.ok(body.endsWith('%%EOF\n'), 'trailer')
  assert.match(body, /\/Type \/Pages \/Kids \[4 0 R 7 0 R\] \/Count 2/)
  assert.match(body, /\/CreationDate \(D:20261129143205\)/)
  assert.match(body, /\/MediaBox \[0 0 595\.02 841\.89\] \/Rotate 0/)
  assert.match(body, /\/Rotate 90/)
  assert.match(body, /\/ColorSpace \/DeviceRGB/)
  assert.match(body, /\/ColorSpace \/DeviceGray/)
  assert.match(body, new RegExp(`/Length ${jpegs[0]!.length} >>`))

  // Every entry of the cross-reference table points at its object, and startxref at the table.
  const startxref = Number(/startxref\n(\d+)\n%%EOF/.exec(body)![1])
  assert.ok(body.startsWith('xref\n', startxref), 'startxref')
  const table = body.slice(startxref).split('\n')
  const count = Number(table[1]!.split(' ')[1])
  assert.equal(count, 10)
  for (let n = 1; n < count; n++) {
    const offset = Number(table[2 + n]!.slice(0, 10))
    assert.ok(body.startsWith(`${n} 0 obj\n`, offset), `offset of object ${n}`)
  }
  assert.match(body, new RegExp(`/Size ${count} /Root 1 0 R`))
})

await check('buildPdf gives the same bytes for the same pages and date', async () => {
  const pages = [{ jpeg: fakeJpeg(100, 140, 3), rotation: 0 as const }]
  const date = new Date(2026, 10, 29, 14, 32)
  const first = new Uint8Array(await buildPdf(pages, date).arrayBuffer())
  const second = new Uint8Array(await buildPdf(pages, date).arrayBuffer())
  assert.deepEqual(first, second)
})

await check('scanFileName names the scan after the time of its first page', () => {
  assert.equal(scanFileName(new Date(2026, 10, 9, 8, 5)), 'Scan-2026-11-09-0805.pdf')
})

// --- Quality and enhancement -------------------------------------------------------------------

/** A page of paper at `paper` brightness with dark lines of print over a third of it. */
function printedPage(paper: number, width = 200, height = 280, shadow = 0): Raster {
  const page = createRaster(width, height)
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const i = (y * width + x) * 4
      const print = y % 12 < 4 && x > 20 && x < width - 20
      // A shadow darkens the paper towards the right edge.
      const light = 1 - shadow * (x / width)
      const value = Math.round((print ? 30 : paper) * light)
      page.data[i] = page.data[i + 1] = page.data[i + 2] = value
      page.data[i + 3] = 255
    }
  }
  return page
}

await check('paperLevel finds the paper, not the print, and the darkness check follows it', () => {
  near(paperLevel(printedPage(200)), 200, 1, 'bright paper')
  assert.equal(isTooDark(paperLevel(printedPage(200))), false)
  const dim = paperLevel(printedPage(50))
  assert.ok(dim < DARK_PAPER_LEVEL, `dim paper at ${dim}`)
  assert.equal(isTooDark(dim), true)
  assert.equal(isTooDark(null), false)
})

await check('enhance „Farbe“ makes shaded paper white and keeps print dark', () => {
  const page = printedPage(190, 240, 320, 0.45)
  enhance(page, 'farbe')
  const paperRight = page.data[(160 * 240 + 230) * 4]!
  const paperLeft = page.data[(160 * 240 + 5) * 4]!
  const print = page.data[(1 * 240 + 120) * 4]!
  assert.ok(paperLeft > 220 && paperRight > 220, `paper ${paperLeft} / ${paperRight}`)
  assert.ok(print < 80, `print ${print}`)
})

await check('enhance „Original“ leaves the page as it is', () => {
  const page = printedPage(150)
  const before = page.data.slice()
  enhance(page, 'original')
  assert.deepEqual(page.data, before)
})

// --- Automatic capture -------------------------------------------------------------------------

await check('automatic capture fires once after the outline stood still, then waits for a change', () => {
  const capture = createAutoCapture()
  const frame = { width: 480, height: 640 }
  const quad = insetQuad(frame)
  const still = new Float32Array(192).fill(120)
  const changed = new Float32Array(192).fill(40)
  assert.equal(capture.update(quad, frame, still, 0).fire, false)
  assert.equal(capture.update(quad, frame, still, 500).fire, false)
  assert.equal(capture.update(quad, frame, still, 950).fire, true)
  assert.equal(capture.update(quad, frame, still, 2000).waiting, true, 'the same page is not taken twice')
  assert.equal(capture.update(quad, frame, still, 5000).fire, false)
  // The next page put down: the picture changes, and after standing still again it fires.
  capture.update(quad, frame, changed, 6000)
  assert.equal(capture.update(quad, frame, changed, 7000).fire, true)
})

console.log(`${passed} checks passed${failures.length ? `, ${failures.length} failed:` : '.'}`)
for (const failure of failures) console.log(`  FAILED ${failure}`)
if (failures.length > 0) process.exitCode = 1
