import { useSyncExternalStore } from 'react'

// The few pages that work without a session (sign in, forgot password, set password) need
// no more than this. Everything behind the sign-in uses the real router in src/app/router.tsx.

export const paths = {
  home: '/',
  forgotPassword: '/passwort-vergessen',
  setPassword: '/passwort-setzen',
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
