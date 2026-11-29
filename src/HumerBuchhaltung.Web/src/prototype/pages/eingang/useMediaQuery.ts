import { useCallback, useSyncExternalStore } from 'react'

/** Whether a media query matches right now, for layouts that differ in structure, not only in style. */
export function useMediaQuery(query: string): boolean {
  const subscribe = useCallback(
    (onChange: () => void) => {
      const list = window.matchMedia(query)
      list.addEventListener('change', onChange)
      return () => list.removeEventListener('change', onChange)
    },
    [query],
  )
  return useSyncExternalStore(subscribe, () => window.matchMedia(query).matches)
}

/** The `lg` breakpoint of Tailwind, where list and Vorgang stand on one page. */
export const breitQuery = '(min-width: 64rem)'
