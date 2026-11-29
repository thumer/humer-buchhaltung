import { useCallback, useEffect, useRef } from 'react'

/**
 * Moves the focus once the next render is on the screen: when the element that had it
 * disappears (a removed position, a closed part), the focus goes where it makes sense instead
 * of falling back to the page. `fokusDanach(() => element.focus())` in the event handler that
 * causes the render.
 */
export function useFokusDanach(): (run: () => void) => void {
  const pending = useRef<(() => void) | null>(null)
  useEffect(() => {
    const run = pending.current
    pending.current = null
    run?.()
  })
  return useCallback((run: () => void) => {
    pending.current = run
  }, [])
}
