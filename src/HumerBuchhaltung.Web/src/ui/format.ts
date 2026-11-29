// Austrian formats for everything a person reads: 1.234,56 € and 29.11.2026.

// The Austrian locale of browsers groups thousands with a space ("1 234,56"). Bank statements,
// invoices and FinanzOnline write "1.234,56", and that is what people here expect to read.
const amount = new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const date = new Intl.DateTimeFormat('de-AT', { day: '2-digit', month: '2-digit', year: 'numeric' })
const dateTime = new Intl.DateTimeFormat('de-AT', { dateStyle: 'medium', timeStyle: 'short' })
const time = new Intl.DateTimeFormat('de-AT', { timeStyle: 'short' })

/** 1234.5 → "1.234,50". A real minus sign, so that negative amounts line up and read well. */
export function formatAmount(value: number): string {
  return amount.format(value).replace('-', '−')
}

export const formatEuro = (value: number) => `${formatAmount(value)} €`

const decimal = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 2 })

/** 12.5 → "12,5", 20 → "20". For rates and shares, where trailing zeros only add noise. */
export function formatNumber(value: number): string {
  return decimal.format(value).replace('-', '−')
}

/** 20 → "20 %". */
export const formatPercent = (value: number) => `${formatNumber(value)} %`

/**
 * Reads a number as people here type it: "1234,5", "1.234,50", "-12", also with "€", "%"
 * or spaces. Dots group thousands, except a single dot followed by one or two digits
 * ("12.50"), which is taken as the decimal point typed out of habit. Returns null for empty
 * input and for anything that is not a number.
 */
export function parseAmount(input: string): number | null {
  const match = /^(-?)([\d.]*)(?:,(\d*))?$/.exec(input.replace(/[\s€%]/g, '').replace('−', '-'))
  if (!match) return null
  const sign = match[1] ?? ''
  let whole = match[2] ?? ''
  let fraction = match[3]
  if (fraction === undefined) {
    const dotted = /^(\d+)\.(\d{1,2})$/.exec(whole)
    if (dotted) [, whole = '', fraction] = dotted
  }
  whole = whole.replace(/\./g, '')
  if (whole === '' && !fraction) return null
  const value = Number(`${sign}${whole || '0'}.${fraction || '0'}`)
  // No "-0": a sign without a value means nothing.
  return Number.isFinite(value) ? value || 0 : null
}

/** Accepts an ISO date ("2026-11-29") or date-time. A plain date is not shifted by the time zone. */
export function formatDate(value: string | Date): string {
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)) {
    const [year, month, day] = value.split('-')
    return `${day}.${month}.${year}`
  }
  return date.format(typeof value === 'string' ? new Date(value) : value)
}

export const formatDateTime = (value: string | Date) => dateTime.format(typeof value === 'string' ? new Date(value) : value)

const size = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 1 })

/** 1536 → "1,5 KB". For sizes of files; exact to one decimal is enough for a person. */
export function formatBytes(bytes: number): string {
  const units = ['Byte', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  return `${size.format(value)} ${units[unit]}`
}

/** 1 → "1 Buchung", 3 → "3 Buchungen": a count with the word in the right number. */
export function formatCount(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`
}

export const formatTime = (value: string | Date) => time.format(typeof value === 'string' ? new Date(value) : value)
