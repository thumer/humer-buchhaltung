import { getRouteApi } from '@tanstack/react-router'

// Everything about "which Mandant and which year am I looking at". Both live in the address
// (/m/<Mandant>/…?jahr=2026), so that a link or a reload shows the same thing again.

const mandantRoute = getRouteApi('/m/$mandantId')
const lastMandantKey = 'hb.mandant'

/** The earliest year the application keeps books for. */
export const firstYear = 2025

/** The Mandant of the current page. Only inside pages of a Mandant. */
export function useMandantId(): string {
  return mandantRoute.useParams().mandantId
}

/** The year the current page shows: the chosen one, otherwise the current calendar year. */
export function useJahr(): number {
  return mandantRoute.useSearch().jahr ?? new Date().getFullYear()
}

/** Years offered for choosing, newest first. Next year is included for planning ahead. */
export function selectableYears(): number[] {
  const latest = new Date().getFullYear() + 1
  return Array.from({ length: latest - firstYear + 1 }, (_, index) => latest - index)
}

export function parseJahr(value: unknown): number | undefined {
  const year = Number(value)
  return Number.isInteger(year) && year >= firstYear && year <= 2100 ? year : undefined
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
