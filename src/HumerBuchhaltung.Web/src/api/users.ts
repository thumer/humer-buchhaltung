import { api } from './client.ts'

export type UserStatus = 'Invited' | 'Active' | 'Deactivated'

/** A user as the administration page shows them. */
export interface UserSummary {
  id: string
  email: string
  displayName: string
  isAdmin: boolean
  status: UserStatus
  secondFactorEnabled: boolean
  /** Set while the account is locked after too many failed sign-ins. */
  lockedUntil: string | null
  createdAt: string
  lastSignInAt: string | null
  /** No password was ever set and nobody ever signed in: the invitation can still be withdrawn. */
  neverUsed: boolean
}

/** `emailSent` is false when the action worked but the user could not be notified. */
export interface UserActionResult {
  user: UserSummary
  emailSent: boolean
}

export const listUsers = (signal?: AbortSignal) => api<UserSummary[]>('/users', { signal })

export const inviteUser = (user: { email: string; displayName: string; isAdmin: boolean }) =>
  api<UserActionResult>('/users', { body: user })

export const updateUser = (id: string, change: { displayName: string; isAdmin: boolean }) =>
  api<UserActionResult>(`/users/${id}`, { method: 'PUT', body: change })

export const deactivateUser = (id: string) => api<UserActionResult>(`/users/${id}/deactivate`, { method: 'POST' })

export const activateUser = (id: string) => api<UserActionResult>(`/users/${id}/activate`, { method: 'POST' })

export const sendUserPasswordLink = (id: string) =>
  api<UserActionResult>(`/users/${id}/password-link`, { method: 'POST' })

/** Removes an account nobody ever used. Answers with the account as it was. */
export const withdrawInvitation = (id: string) => api<UserActionResult>(`/users/${id}`, { method: 'DELETE' })

export const resetUserSecondFactor = (id: string) =>
  api<UserActionResult>(`/users/${id}/second-factor/reset`, { method: 'POST' })
