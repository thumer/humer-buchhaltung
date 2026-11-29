// A minimal PDF writer for scanned pages: each page is one JPEG, embedded unchanged
// (DCTDecode), so nothing is compressed a second time. About a hundred lines instead of a
// library: a PDF of images needs a catalogue, a page tree, per page the page, its drawing
// instruction and the image, and the table of byte offsets at the end.

export interface PdfPage {
  /** A baseline or progressive JPEG as the browser encodes it. */
  jpeg: Uint8Array
  /** Clockwise, applied by the viewer (/Rotate); the image itself stays as it is. */
  rotation: 0 | 90 | 180 | 270
}

/** A4 in points (1/72 inch). */
const A4 = { width: 595.28, height: 841.89 }

/**
 * Every page keeps its own proportions and is as large as fits into A4 in its orientation:
 * an A4 sheet becomes exactly A4, a receipt keeps its narrow shape at the height of A4 and
 * prints legibly with "fit to page".
 */
export function pageSize(width: number, height: number): { width: number; height: number } {
  const box = width > height ? { width: A4.height, height: A4.width } : A4
  const scale = Math.min(box.width / width, box.height / height)
  return { width: round(width * scale), height: round(height * scale) }
}

export function buildPdf(pages: readonly PdfPage[], created: Date): Blob {
  const encoder = new TextEncoder()
  const parts: Uint8Array[] = []
  const offsets: number[] = []
  let length = 0
  const write = (part: string | Uint8Array) => {
    const bytes = typeof part === 'string' ? encoder.encode(part) : part
    parts.push(bytes)
    length += bytes.length
  }
  const object = (number: number, body: string) => {
    offsets[number] = length
    write(`${number} 0 obj\n${body}\nendobj\n`)
  }

  // The binary comment tells transfer programs that the file is not text.
  write('%PDF-1.4\n%âãÏÓ\n')
  const pageNumbers = pages.map((_, i) => 4 + i * 3)
  object(1, '<< /Type /Catalog /Pages 2 0 R >>')
  object(2, `<< /Type /Pages /Kids [${pageNumbers.map((n) => `${n} 0 R`).join(' ')}] /Count ${pages.length} >>`)
  object(3, `<< /Producer (Humer Buchhaltung) /CreationDate (${pdfDate(created)}) >>`)

  pages.forEach((page, i) => {
    const info = jpegInfo(page.jpeg)
    const size = pageSize(info.width, info.height)
    const [pageNo, contentNo, imageNo] = [pageNumbers[i]!, pageNumbers[i]! + 1, pageNumbers[i]! + 2]
    object(
      pageNo,
      `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${size.width} ${size.height}] /Rotate ${page.rotation} ` +
        `/Resources << /XObject << /Im0 ${imageNo} 0 R >> >> /Contents ${contentNo} 0 R >>`,
    )
    const draw = `q ${size.width} 0 0 ${size.height} 0 0 cm /Im0 Do Q`
    object(contentNo, `<< /Length ${draw.length} >>\nstream\n${draw}\nendstream`)

    offsets[imageNo] = length
    write(
      `${imageNo} 0 obj\n<< /Type /XObject /Subtype /Image /Width ${info.width} /Height ${info.height} ` +
        `/ColorSpace /${info.components === 1 ? 'DeviceGray' : 'DeviceRGB'} /BitsPerComponent 8 /Filter /DCTDecode /Length ${page.jpeg.length} >>\nstream\n`,
    )
    write(page.jpeg)
    write('\nendstream\nendobj\n')
  })

  const count = 4 + pages.length * 3
  const xref = length
  let table = `xref\n0 ${count}\n0000000000 65535 f \n`
  for (let n = 1; n < count; n++) table += `${String(offsets[n]).padStart(10, '0')} 00000 n \n`
  write(table)
  write(`trailer\n<< /Size ${count} /Root 1 0 R /Info 3 0 R >>\nstartxref\n${xref}\n%%EOF\n`)
  return new Blob(parts as BlobPart[], { type: 'application/pdf' })
}

/** Width, height and number of colour channels from the frame header (SOFn) of a JPEG. */
export function jpegInfo(jpeg: Uint8Array): { width: number; height: number; components: number } {
  if (jpeg[0] !== 0xff || jpeg[1] !== 0xd8) throw new Error('Not a JPEG.')
  let i = 2
  while (i + 9 < jpeg.length) {
    if (jpeg[i] !== 0xff) {
      i++
      continue
    }
    const marker = jpeg[i + 1]!
    const segment = (jpeg[i + 2]! << 8) | jpeg[i + 3]!
    // SOF0 to SOF15 except DHT (C4), JPG (C8) and DAC (CC).
    if (marker >= 0xc0 && marker <= 0xcf && marker !== 0xc4 && marker !== 0xc8 && marker !== 0xcc) {
      return { height: (jpeg[i + 5]! << 8) | jpeg[i + 6]!, width: (jpeg[i + 7]! << 8) | jpeg[i + 8]!, components: jpeg[i + 9]! }
    }
    i += 2 + segment
  }
  throw new Error('The JPEG has no frame header.')
}

const round = (value: number) => Math.round(value * 100) / 100

/** D:YYYYMMDDHHmmSS in local time, as PDF dates are written. */
function pdfDate(date: Date): string {
  const two = (n: number) => String(n).padStart(2, '0')
  return `D:${date.getFullYear()}${two(date.getMonth() + 1)}${two(date.getDate())}${two(date.getHours())}${two(date.getMinutes())}${two(date.getSeconds())}`
}
