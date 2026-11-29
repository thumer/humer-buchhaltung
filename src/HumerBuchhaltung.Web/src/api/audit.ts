import { api } from './client.ts'

export interface AuditChange {
  field: string
  before: string | null
  after: string | null
}

/** One line of the change log: who changed what and when. */
export interface AuditEntry {
  id: number
  occurredAt: string
  actorKind: 'User' | 'System' | 'Ai' | 'Mcp'
  actorName: string
  entityType: string
  entityLabel: string
  action: 'Created' | 'Changed' | 'Deleted'
  changes: AuditChange[]
}

/** Newest first. `next` continues the list, null at the end. */
export interface AuditPage {
  entries: AuditEntry[]
  next: number | null
}

const query = (before?: number) => (before === undefined ? '' : `?before=${before}`)

export const listMandantAudit = (mandantId: string, before?: number, signal?: AbortSignal) =>
  api<AuditPage>(`/mandanten/${mandantId}/audit${query(before)}`, { signal })

export const listAdministrativeAudit = (before?: number, signal?: AbortSignal) =>
  api<AuditPage>(`/admin/audit${query(before)}`, { signal })
