import { MutationCache, QueryClient, queryOptions } from '@tanstack/react-query'
import { getSecondEmail } from './auth.ts'
import { getBackupStatus } from './backup.ts'
import { ApiError } from './client.ts'
import { getMandant, listAllMandanten, listOwnMandanten } from './mandanten.ts'
import { istOffenePunkte } from './offenePunkte.ts'
import { listPasskeys } from './passkeys.ts'
import { listUsers } from './users.ts'
import { istVeranlagung } from './veranlagung.ts'

/**
 * Server data is cached here. After a change, invalidate the affected key and lists reload by
 * themselves. „Was ist zu tun?“ (start page and the number at „Eingang“) counts what nearly every
 * change touches, and so does the Arbeitnehmerveranlagung (Buchungen, Wirtschaftsgüter, Lohnzettel):
 * every successful change marks both stale here, whichever page made it.
 */
export const queryClient: QueryClient = new QueryClient({
  mutationCache: new MutationCache({
    onSuccess: () => queryClient.invalidateQueries({ predicate: (query) => istOffenePunkte(query.queryKey) || istVeranlagung(query.queryKey) }),
  }),
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      // "Not found" and "not allowed" will not get better by asking again.
      retry: (failureCount, error) => !(error instanceof ApiError && error.status >= 400 && error.status < 500) && failureCount < 2,
      refetchOnWindowFocus: false,
    },
  },
})

export const keys = {
  ownMandanten: ['mandanten', 'own'] as const,
  mandant: (id: string) => ['mandanten', id] as const,
  allMandanten: ['admin', 'mandanten'] as const,
  users: ['admin', 'users'] as const,
  passkeys: ['account', 'passkeys'] as const,
  secondEmail: ['account', 'second-email'] as const,
  backup: ['admin', 'backup'] as const,
}

export const backupStatusQuery = queryOptions({
  queryKey: keys.backup,
  queryFn: ({ signal }) => getBackupStatus(signal),
})

export const ownMandantenQuery = queryOptions({
  queryKey: keys.ownMandanten,
  queryFn: ({ signal }) => listOwnMandanten(signal),
})

export const mandantQuery = (id: string) =>
  queryOptions({
    queryKey: keys.mandant(id),
    queryFn: ({ signal }) => getMandant(id, signal),
  })

export const allMandantenQuery = queryOptions({
  queryKey: keys.allMandanten,
  queryFn: ({ signal }) => listAllMandanten(signal),
})

export const usersQuery = queryOptions({
  queryKey: keys.users,
  queryFn: ({ signal }) => listUsers(signal),
})

export const secondEmailQuery = queryOptions({
  queryKey: keys.secondEmail,
  queryFn: ({ signal }) => getSecondEmail(signal),
})

export const passkeysQuery = queryOptions({
  queryKey: keys.passkeys,
  queryFn: ({ signal }) => listPasskeys(signal),
})

/** German text for whatever went wrong while loading. */
export function errorText(error: unknown, fallback = 'Das konnte nicht geladen werden.'): string {
  return error instanceof Error ? error.message : fallback
}
