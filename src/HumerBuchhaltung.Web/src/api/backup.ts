import { api } from './client.ts'

/** Whether backups arrive: not set up, set up but none yet, fine, or too long ago. */
export type BackupState = 'NotSetUp' | 'Waiting' | 'Current' | 'Overdue'

export interface BackupKeyInfo {
  keyId: string
  createdAt: string
}

/** The access of one device that fetches backups. The token itself is never returned here. */
export interface BackupToken {
  id: string
  name: string
  createdAt: string
  lastUsedAt: string | null
  revokedAt: string | null
}

export interface BackupRun {
  completedAt: string
  setName: string
  databaseBytes: number
  fileCount: number
  fileBytes: number
  clientVersion: string
}

export interface BackupStatus {
  state: BackupState
  key: BackupKeyInfo | null
  tokens: BackupToken[]
  recentRuns: BackupRun[]
  overdueAfterHours: number
}

export const getBackupStatus = (signal?: AbortSignal) => api<BackupStatus>('/admin/backup', { signal })

export const setBackupKey = (publicKeyPem: string) =>
  api<BackupStatus>('/admin/backup/key', { method: 'PUT', body: { publicKeyPem } })

/** `token` is shown this once; the server keeps only its hash. */
export const createBackupToken = (name: string) =>
  api<{ token: string; info: BackupToken }>('/admin/backup/tokens', { body: { name } })

export const revokeBackupToken = (id: string) => api(`/admin/backup/tokens/${id}`, { method: 'DELETE' })
