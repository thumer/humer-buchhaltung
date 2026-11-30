// The order of the pages of one scan and what can be done to it: add (at the end or in place of
// a page taken again), move, remove and bring back, turn. Pure functions without browser access,
// so that `npm run scan:check` tests them under Node.

export type Rotation = 0 | 90 | 180 | 270

/**
 * Pages in one scan. A Beleg rarely has more than a handful; the bound keeps the memory of a
 * phone and the 25 MB the server takes per file in reach (20 pages of about 1 MB each).
 */
export const MAX_PAGES = 20

export interface ListedPage {
  id: string
}

export type PageAction<P extends ListedPage> =
  | { type: 'add'; page: P }
  | { type: 'replace'; id: string; page: P }
  | { type: 'update'; id: string; patch: Partial<P> }
  | { type: 'remove'; id: string }
  | { type: 'restore'; page: P; index: number }
  | { type: 'move'; id: string; delta: -1 | 1 }
  | { type: 'set'; pages: readonly P[] }

export function reducePages<P extends ListedPage>(pages: readonly P[], action: PageAction<P>): readonly P[] {
  switch (action.type) {
    case 'add':
      return pages.length >= MAX_PAGES ? pages : [...pages, action.page]
    case 'replace':
      return pages.map((page) => (page.id === action.id ? action.page : page))
    case 'update':
      return pages.map((page) => (page.id === action.id ? { ...page, ...action.patch } : page))
    case 'remove':
      return pages.filter((page) => page.id !== action.id)
    case 'restore': {
      if (pages.some((page) => page.id === action.page.id) || pages.length >= MAX_PAGES) return pages
      const next = [...pages]
      next.splice(Math.max(0, Math.min(action.index, next.length)), 0, action.page)
      return next
    }
    case 'move': {
      const from = pages.findIndex((page) => page.id === action.id)
      const to = from + action.delta
      if (from < 0 || to < 0 || to >= pages.length) return pages
      const next = [...pages]
      ;[next[from], next[to]] = [next[to]!, next[from]!]
      return next
    }
    case 'set':
      return action.pages.slice(0, MAX_PAGES)
  }
}

/** A quarter turn clockwise. */
export const rotateClockwise = (rotation: Rotation): Rotation => ((rotation + 90) % 360) as Rotation
