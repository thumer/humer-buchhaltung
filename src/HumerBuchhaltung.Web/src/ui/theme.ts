import { useSyncExternalStore } from 'react'

/** "system" follows the device; the other two override it for this browser. */
export type Theme = 'system' | 'light' | 'dark'

const storageKey = 'hb.theme'
const listeners = new Set<() => void>()

function read(): Theme {
  try {
    const stored = window.localStorage.getItem(storageKey)
    return stored === 'light' || stored === 'dark' ? stored : 'system'
  } catch {
    return 'system'
  }
}

function apply(theme: Theme) {
  if (theme === 'system') {
    delete document.documentElement.dataset['theme']
  } else {
    document.documentElement.dataset['theme'] = theme
  }
}

/** Call once before the first render, so that the page does not flash in the wrong colours. */
export function initTheme() {
  apply(read())
}

export function setTheme(theme: Theme) {
  try {
    if (theme === 'system') window.localStorage.removeItem(storageKey)
    else window.localStorage.setItem(storageKey, theme)
  } catch {
    // Without storage the choice simply lasts until the page is closed.
  }
  apply(theme)
  listeners.forEach((listener) => listener())
}

export function useTheme(): Theme {
  return useSyncExternalStore(
    (onChange) => {
      listeners.add(onChange)
      return () => listeners.delete(onChange)
    },
    () => (document.documentElement.dataset['theme'] as Theme | undefined) ?? 'system',
  )
}
