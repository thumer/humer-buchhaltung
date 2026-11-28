import { useSyncExternalStore } from 'react'

// A deliberately small router: the application has a handful of pages so far.
// It is replaced by a full router together with the design system (work package S0-8).

export const paths = {
  home: '/',
  forgotPassword: '/passwort-vergessen',
  setPassword: '/passwort-setzen',
  users: '/benutzer',
  account: '/zugang',
} as const

function subscribe(onChange: () => void) {
  window.addEventListener('popstate', onChange)
  return () => window.removeEventListener('popstate', onChange)
}

/** The current path; re-renders when it changes. */
export function usePath(): string {
  return useSyncExternalStore(subscribe, () => window.location.pathname)
}

export function navigate(path: string, options: { replace?: boolean } = {}) {
  if (options.replace) {
    window.history.replaceState(null, '', path)
  } else {
    window.history.pushState(null, '', path)
  }
  window.dispatchEvent(new PopStateEvent('popstate'))
}
