// Whether a straightened page is too dark to be legible. Pure, for the worker and for
// `npm run scan:check`.
//
// Only darkness is judged. Paper is the brightest thing on a Beleg, so the brightness that the
// brightest tenth of the page reaches is the brightness of its paper, whatever is printed on it.
// When even that stays dark, the photo was taken in poor light, and making the paper white
// afterwards brightens the noise as well. Blur is not judged: how sharp a page looks depends on
// what is printed on it (a page with little print looks soft however sharp it is), and without
// real photos to calibrate against, a warning would be wrong too often to be useful.

import type { Raster } from './raster.ts'

/**
 * Below this paper brightness (0 to 255) the page counts as too dark. Paper in an ordinary
 * room, photographed with automatic exposure, lies at 150 to 230; 70 is clearly dim light.
 */
export const DARK_PAPER_LEVEL = 70

/** Brightness that the brightest tenth of the pixels reaches: the paper's brightness. */
export function paperLevel(page: Raster): number {
  const histogram = new Uint32Array(256)
  const { data } = page
  // Every fourth pixel is plenty for a histogram and keeps this fast on 5 megapixels.
  for (let i = 0; i < data.length; i += 16) histogram[(77 * data[i]! + 150 * data[i + 1]! + 29 * data[i + 2]!) >> 8]!++
  const count = Math.ceil(data.length / 16)
  let seen = 0
  for (let level = 255; level > 0; level--) {
    seen += histogram[level]!
    if (seen >= count * 0.1) return level
  }
  return 0
}

export const isTooDark = (level: number | null | undefined) => level !== null && level !== undefined && level < DARK_PAPER_LEVEL
