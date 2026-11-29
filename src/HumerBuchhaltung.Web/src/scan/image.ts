// Decoding photos, reading and writing pixels, encoding JPEG: what needs the browser's canvas.
//
// Memory on a phone is the limit that matters. Safari allows a canvas of at most 16.7 million
// pixels and a few hundred megabytes for all canvases together; a 48-megapixel photo or a few
// forgotten canvases would crash the tab. Hence: every photo is reduced to a working copy of at
// most 12 megapixels right when it is decoded, and every canvas is shrunk to nothing as soon as
// it has served (Safari frees its memory only then, not when it is garbage collected).

import type { Size } from './geometry.ts'
import type { Raster } from './raster.ts'

/** The working copy of a photo: as large as an iPhone photo (4032 × 3024), never larger. */
export const WORKING_LIMITS = { maxSide: 4032, maxArea: 12_200_000 }

/** Detection works on a copy of this size; more only costs time. */
export const DETECT_SIDE = 1024

export function fitWithin(size: Size, maxSide: number, maxArea = Infinity): Size {
  const scale = Math.min(1, maxSide / Math.max(size.width, size.height), Math.sqrt(maxArea / (size.width * size.height)))
  return { width: Math.max(1, Math.round(size.width * scale)), height: Math.max(1, Math.round(size.height * scale)) }
}

export function createCanvas(size: Size): HTMLCanvasElement {
  const canvas = document.createElement('canvas')
  canvas.width = size.width
  canvas.height = size.height
  return canvas
}

/** Frees the canvas's memory at once (needed in Safari). */
export function releaseCanvas(canvas: HTMLCanvasElement): void {
  canvas.width = 0
  canvas.height = 0
}

function context(canvas: HTMLCanvasElement): CanvasRenderingContext2D {
  const ctx = canvas.getContext('2d', { willReadFrequently: true })
  if (!ctx) throw new Error('No 2D canvas available.')
  return ctx
}

/** Decodes a photo file. The browser applies the orientation stored in the photo (EXIF). */
export async function decodeImage(blob: Blob): Promise<HTMLImageElement> {
  const url = URL.createObjectURL(blob)
  try {
    const image = new Image()
    image.src = url
    await image.decode()
    return image
  } finally {
    URL.revokeObjectURL(url)
  }
}

/** The pixels of an image, video frame or canvas, reduced to `size`. */
export function readPixels(source: CanvasImageSource, size: Size): Raster {
  const canvas = createCanvas(size)
  try {
    const ctx = context(canvas)
    ctx.imageSmoothingQuality = 'high'
    ctx.drawImage(source, 0, 0, size.width, size.height)
    const image = ctx.getImageData(0, 0, size.width, size.height)
    return { width: image.width, height: image.height, data: image.data }
  } finally {
    releaseCanvas(canvas)
  }
}

export async function encodeJpeg(page: Raster, quality: number): Promise<Blob> {
  const canvas = createCanvas(page)
  try {
    context(canvas).putImageData(new ImageData(page.data, page.width, page.height), 0, 0)
    return await canvasToBlob(canvas, 'image/jpeg', quality)
  } finally {
    releaseCanvas(canvas)
  }
}

export function canvasToBlob(canvas: HTMLCanvasElement, type: string, quality?: number): Promise<Blob> {
  return new Promise((resolve, reject) =>
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error('The image could not be encoded.'))), type, quality),
  )
}

/** The current frame of the camera at its full resolution, as a canvas the caller releases. */
export function grabFrame(video: HTMLVideoElement): HTMLCanvasElement {
  const canvas = createCanvas({ width: video.videoWidth, height: video.videoHeight })
  context(canvas).drawImage(video, 0, 0)
  return canvas
}
