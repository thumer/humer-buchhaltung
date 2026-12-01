// Small helpers around the scanned PDF that need no heavy code.

/** Whether the browser can hand a PDF to the share sheet; shown in the technical details. */
export function canShareFiles(): boolean {
  try {
    return typeof navigator.canShare === 'function' && navigator.canShare({ files: [new File([new Uint8Array(1)], 'probe.pdf', { type: 'application/pdf' })] })
  } catch {
    return false
  }
}

/** „Scan-2026-11-29-1432.pdf“: the time of the first page; sorts by time wherever it is listed. */
export function scanFileName(taken: Date): string {
  const two = (n: number) => String(n).padStart(2, '0')
  return `Scan-${taken.getFullYear()}-${two(taken.getMonth() + 1)}-${two(taken.getDate())}-${two(taken.getHours())}${two(taken.getMinutes())}.pdf`
}
