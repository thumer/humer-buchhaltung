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
  /** Only in demo mode: fictitious data throughout, and the prototype screens are shown. */
  demoMode: boolean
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

/**
 * The addresses a password link for this sign-in address can go to, shortened ("t*****@example.org").
 * An unknown address answers like an account without a second address.
 */
export const getPasswordLinkOptions = (email: string) =>
  api<{ addresses: string[] }>('/auth/password/options', { body: { email } })

/** `sendTo` is the address the link should go to, typed out in full. The answer never says whether it matched. */
export const requestPasswordLink = (email: string, sendTo: string) =>
  api('/auth/password/forgot', { body: { email, sendTo } })

/** Changes the own password; the current one confirms it. This session goes on, all others end. */
export const changePassword = (currentPassword: string, newPassword: string) =>
  api('/account/password', { method: 'PUT', body: { currentPassword, newPassword } })

/** The signed-in person's second e-mail address, or null. */
export const getSecondEmail = (signal?: AbortSignal) => api<{ email: string | null }>('/account/second-email', { signal })

/** An empty address removes it. The password confirms the change. */
export const setSecondEmail = (email: string, password: string) =>
  api<{ email: string | null }>('/account/second-email', { method: 'PUT', body: { email, password } })

/** `resetSecondFactor` also removes authenticator app, recovery codes and passkeys: for someone who lost the phone. */
export const setPassword = (email: string, token: string, newPassword: string, resetSecondFactor = false) =>
  api('/auth/password/set', { body: { email, token, newPassword, resetSecondFactor } })

export const getSecondFactorSetup = (signal?: AbortSignal) =>
  api<SecondFactorSetup>('/auth/second-factor/setup', { signal })

export const enableSecondFactor = (code: string) =>
  api<{ codes: string[] }>('/auth/second-factor/enable', { body: { code } })
