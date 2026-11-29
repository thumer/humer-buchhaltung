import { useSession } from '../auth/session.tsx'

/**
 * Whether the prototype screens are shown. Only in demo mode, which the server reports with
 * the session: the prototype runs on fictitious data in the browser and must never appear
 * beside real data.
 */
export function usePrototype(): boolean {
  const { session } = useSession()
  return session.status === 'signedIn' && session.demoMode
}
