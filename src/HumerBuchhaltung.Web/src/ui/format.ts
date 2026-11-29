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

export const formatTime =(value: string | Date) => time.format(typeof value === 'string' ? new Date(value) : value)
