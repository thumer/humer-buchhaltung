import { useCallback, useRef } from 'react'

/**
 * Brings the focus back to where a dialog was opened from. ui/Dialog has no Radix trigger, so
 * on closing Radix focuses nothing and the focus falls to the page; this local workaround can
 * go once the Dialog returns the focus itself.
 */
export function useRueckfokus() {
  const ziel = useRef<HTMLElement | null>(null)

  const merken = useCallback(() => {
    ziel.current = document.activeElement instanceof HTMLElement && document.activeElement !== document.body ? document.activeElement : null
  }, [])

  /** After the dialog is gone; `ersatz` when the element it came from no longer exists. */
  const zurueck = useCallback((ersatz?: () => HTMLElement | null) => {
    setTimeout(() => {
      const element = ziel.current?.isConnected ? ziel.current : (ersatz?.() ?? null)
      element?.focus()
    }, 0)
  }, [])

  return { merken, zurueck }
}
