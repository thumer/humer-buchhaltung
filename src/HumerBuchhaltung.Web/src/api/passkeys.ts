import type { LoginResult } from './auth.ts'
import { api } from './client.ts'

/** A passkey of the signed-in user. `id` identifies it for removal. */
export interface Passkey {
  id: string
  name: string
  createdAt: string
}

/** The browser dialog was closed, timed out, or the device refused. `message` is German and shown to the user. */
export class PasskeyError extends Error {
  /** True when the person simply cancelled; no need to shout about it. */
  readonly cancelled: boolean

  constructor(message: string, cancelled = false) {
    super(message)
    this.name = 'PasskeyError'
    this.cancelled = cancelled
  }
}

/** Whether this browser can create and use passkeys the way this application needs. */
export function passkeysSupported(): boolean {
  return (
    typeof window.PublicKeyCredential === 'function' &&
    typeof PublicKeyCredential.parseCreationOptionsFromJSON === 'function' &&
    typeof PublicKeyCredential.parseRequestOptionsFromJSON === 'function'
  )
}

export const listPasskeys = (signal?: AbortSignal) => api<Passkey[]>('/account/passkeys', { signal })

export const removePasskey = (id: string) =>
  api(`/account/passkeys/${encodeURIComponent(id)}`, { method: 'DELETE' })

/**
 * Adds a passkey for the signed-in user. The server checks the password first, then the
 * browser asks the person to unlock the device, and the result is stored under `name`.
 */
export async function addPasskey(password: string, name: string): Promise<Passkey> {
  const options = await api<PublicKeyCredentialCreationOptionsJSON>('/account/passkeys/options', {
    body: { password },
  })
  const credential = await ceremony(() =>
    navigator.credentials.create({ publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(options) }),
  )
  return api<Passkey>('/account/passkeys', { body: { credential: credential.toJSON(), name } })
}

/** Signs in with a passkey: no address, password or code needed. */
export async function loginWithPasskey(rememberMe: boolean): Promise<LoginResult> {
  const options = await api<PublicKeyCredentialRequestOptionsJSON>('/auth/passkey/options', { method: 'POST' })
  const credential = await ceremony(() =>
    navigator.credentials.get({ publicKey: PublicKeyCredential.parseRequestOptionsFromJSON(options) }),
  )
  return api<LoginResult>('/auth/passkey/login', { body: { credential: credential.toJSON(), rememberMe } })
}

/** Runs the browser's part and turns its error names into messages a person can act on. */
async function ceremony(run: () => Promise<Credential | null>): Promise<PublicKeyCredential> {
  let credential: Credential | null
  try {
    credential = await run()
  } catch (error) {
    const name = error instanceof DOMException ? error.name : ''
    if (name === 'NotAllowedError' || name === 'AbortError') {
      throw new PasskeyError('Der Vorgang wurde abgebrochen oder hat zu lange gedauert.', true)
    }
    if (name === 'InvalidStateError') {
      throw new PasskeyError('Auf diesem Gerät gibt es für diesen Zugang schon einen Passkey.')
    }
    throw new PasskeyError('Der Passkey konnte auf diesem Gerät nicht verwendet werden.')
  }

  if (!(credential instanceof PublicKeyCredential)) {
    throw new PasskeyError('Der Passkey konnte auf diesem Gerät nicht verwendet werden.')
  }
  return credential
}
