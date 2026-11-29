import { api } from './client.ts'

export interface CurrentUser {
  id: string
  email: string
  displayName: string
  isAdmin: boolean
}

/** The session as the server sees it. Data is only served once the second factor was presented. */
export interface SessionInfo {
  user: CurrentUser
  secondFactorVerified: boolean
}

/** What has to happen after a sign-in step. */
export interface LoginResult {
  next: 'Done' | 'Code' | 'Setup'
  session: SessionInfo | null
}

export interface SecondFactorSetup {
  /** Key for typing by hand, grouped in blocks of four. */
  sharedKey: string
  /** otpauth:// address for the QR code. */
  authenticatorUri: string
}

export const getSession = (signal?: AbortSignal) => api<SessionInfo>('/auth/me', { signal })

export const login = (email: string, password: string, rememberMe: boolean) =>
  api<LoginResult>('/auth/login', { body: { email, password, rememberMe } })

export const sendLoginCode = (options: {
  code: string
  useRecoveryCode: boolean
  rememberMe: boolean
  rememberDevice: boolean
}) => api<LoginResult>('/auth/login/code', { body: options })

export const logout = () => api('/auth/logout', { method: 'POST' })

export const requestPasswordLink = (email: string) =>
  api('/auth/password/forgot', { body: { email } })

/** `resetSecondFactor` also removes authenticator app, recovery codes and passkeys: for someone who lost the phone. */
export const setPassword = (email: string, token: string, newPassword: string, resetSecondFactor = false) =>
  api('/auth/password/set', { body: { email, token, newPassword, resetSecondFactor } })

export const getSecondFactorSetup = (signal?: AbortSignal) =>
  api<SecondFactorSetup>('/auth/second-factor/setup', { signal })

export const enableSecondFactor = (code: string) =>
  api<{ codes: string[] }>('/auth/second-factor/enable', { body: { code } })
