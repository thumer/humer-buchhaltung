import { api } from './client.ts'

export interface CurrentUser {
  id: string
  email: string
  displayName: string
  isAdmin: boolean
}

export const getCurrentUser = (signal?: AbortSignal) => api<CurrentUser>('/auth/me', { signal })

export const login = (email: string, password: string, rememberMe: boolean) =>
  api<CurrentUser>('/auth/login', { body: { email, password, rememberMe } })

export const logout = () => api('/auth/logout', { method: 'POST' })

export const requestPasswordLink = (email: string) =>
  api('/auth/password/forgot', { body: { email } })

export const setPassword = (email: string, token: string, newPassword: string) =>
  api('/auth/password/set', { body: { email, token, newPassword } })
