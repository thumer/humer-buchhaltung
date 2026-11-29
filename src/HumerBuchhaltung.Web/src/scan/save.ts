// Handing the PDF over to the person: the share sheet where the device has one for files (on the
// iPhone with „In Dateien sichern“), otherwise a download. Nothing is uploaded.

/** Whether the browser can hand a PDF to the share sheet. */
export function canShareFiles(): boolean {
  try {
    return typeof navigator.canShare === 'function' && navigator.canShare({ files: [new File([new Uint8Array(1)], 'probe.pdf', { type: 'application/pdf' })] })
  } catch {
    return false
  }
}

/**
 * Must be called directly from a tap: Safari opens the share sheet only then, which is why the
 * PDF is built beforehand and not here.
 */
export async function savePdf(pdf: Blob, url: string, name: string): Promise<void> {
  const file = new File([pdf], name, { type: 'application/pdf' })
  if (canShareFiles()) {
    try {
      await navigator.share({ files: [file] })
      return
    } catch (error) {
      // Closing the share sheet is no error; anything else falls back to the download.
      if (error instanceof DOMException && error.name === 'AbortError') return
    }
  }
  const link = document.createElement('a')
  link.href = url
  link.download = name
  document.body.append(link)
  link.click()
  link.remove()
}

/** „Scan-2026-11-29-1432.pdf“: sorts by time in the Files app. */
export function scanFileName(now: Date): string {
  const two = (n: number) => String(n).padStart(2, '0')
  return `Scan-${now.getFullYear()}-${two(now.getMonth() + 1)}-${two(now.getDate())}-${two(now.getHours())}${two(now.getMinutes())}.pdf`
}
