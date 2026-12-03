import { getRouteApi } from '@tanstack/react-router'

// Everything about "which Mandant and which year am I looking at". Both live in the address
// (/m/<Mandant>/…?jahr=2026), so that a link or a reload shows the same thing again.

const mandantRoute = getRouteApi('/m/$mandantId')
const lastMandantKey = 'hb.mandant'

/**
 * The earliest year that can be chosen: the first year with a rule set (2024, for entering an Arbeitnehmerveranlagung that was
 * already assessed). The business books start later; a year without data simply shows nothing.
 */
export const firstYear = 2024

/** The Mandant of the current page. Only inside pages of a Mandant. */
export function useMandantId(): string {
  return mandantRoute.useParams().mandantId
}

/** The year the current page shows: the chosen one, otherwise the current calendar year. */
export function useJahr(): number {
  return jahrAus(mandantRoute.useSearch().jahr)
}

/** Years offered for choosing, newest first. Next year is included for planning ahead. */
export function selectableYears(): number[] {
  const latest = new Date().getFullYear() + 1
  return Array.from({ length: latest - firstYear + 1 }, (_, index) => latest - index)
}

/** A year from the address, if it is one that can be chosen; anything else counts as none. */
export function parseJahr(value: unknown): number | undefined {
  const year = Number(value)
  return Number.isInteger(year) && selectableYears().includes(year) ? year : undefined
}

/**
 * The year shown for a value from the address: the one rule for pages and the year switcher,
 * so that both always name the same year.
 */
export function jahrAus(value: unknown): number {
  return parseJahr(value) ?? new Date().getFullYear()
}

export function rememberMandant(id: string) {
  try {
    window.localStorage.setItem(lastMandantKey, id)
  } catch {
    // Without storage the application simply asks again next time.
  }
}

export function lastMandant(): string | null {
  try {
    return window.localStorage.getItem(lastMandantKey)
  } catch {
    return null
  }
}
