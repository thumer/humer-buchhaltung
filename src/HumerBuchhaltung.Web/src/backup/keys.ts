/**
 * The key pair backups are encrypted for is made here, in the browser. The private key goes
 * straight into a file on this device and is never sent anywhere; the server only ever
 * receives the public key.
 */
export interface BackupKeyPair {
  publicKeyPem: string
  privateKeyPem: string
  /** SHA-256 of the public key as hex; the server shows the same value for a registered key. */
  keyId: string
}

export const backupKeysSupported = () => typeof crypto !== 'undefined' && typeof crypto.subtle?.generateKey === 'function'

export async function generateBackupKeyPair(): Promise<BackupKeyPair> {
  const pair = await crypto.subtle.generateKey(
    { name: 'RSA-OAEP', modulusLength: 4096, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' },
    true,
    ['encrypt', 'decrypt'],
  )
  const publicKey = await crypto.subtle.exportKey('spki', pair.publicKey)
  const privateKey = await crypto.subtle.exportKey('pkcs8', pair.privateKey)
  const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', publicKey))

  return {
    publicKeyPem: toPem('PUBLIC KEY', publicKey),
    privateKeyPem: toPem('PRIVATE KEY', privateKey),
    keyId: Array.from(digest, (byte) => byte.toString(16).padStart(2, '0')).join(''),
  }
}

function toPem(label: string, der: ArrayBuffer): string {
  let binary = ''
  for (const byte of new Uint8Array(der)) {
    binary += String.fromCharCode(byte)
  }
  const lines = btoa(binary).match(/.{1,64}/g) ?? []
  return `-----BEGIN ${label}-----\n${lines.join('\n')}\n-----END ${label}-----\n`
}

/** Offers a text as a file to save. Nothing leaves the device. */
export function saveTextFile(name: string, content: string) {
  const url = URL.createObjectURL(new Blob([content], { type: 'application/x-pem-file' }))
  const link = document.createElement('a')
  link.href = url
  link.download = name
  document.body.append(link)
  link.click()
  link.remove()
  // The download has started by then; the content must not stay reachable under an address.
  setTimeout(() => URL.revokeObjectURL(url), 10_000)
}

/** A key ID in a form one can compare by eye: the first 16 characters in groups of four. */
export const shortKeyId = (keyId: string) => (keyId.slice(0, 16).match(/.{1,4}/g) ?? []).join(' ')
