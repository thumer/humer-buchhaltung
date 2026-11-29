import { api } from './client.ts'

export type MandantType = 'Personengemeinschaft' | 'Einzelunternehmen' | 'Privatperson'

export const mandantTypes: readonly MandantType[] = ['Personengemeinschaft', 'Einzelunternehmen', 'Privatperson']

/** A Mandant the signed-in user may work in. */
export interface Mandant {
  id: string
  name: string
  type: MandantType
}

/** A Mandant as the administration sees it: the master line and who has access. */
export interface MandantWithAccess extends Mandant {
  userIds: string[]
}

export const listOwnMandanten = (signal?: AbortSignal) => api<Mandant[]>('/mandanten', { signal })

export const getMandant = (id: string, signal?: AbortSignal) => api<Mandant>(`/mandanten/${id}`, { signal })

export const listAllMandanten = (signal?: AbortSignal) => api<MandantWithAccess[]>('/admin/mandanten', { signal })

export const createMandant = (input: { name: string; type: MandantType }) =>
  api<MandantWithAccess>('/admin/mandanten', { body: input })

export const updateMandant = (id: string, input: { name: string; type: MandantType }) =>
  api<MandantWithAccess>(`/admin/mandanten/${id}`, { method: 'PUT', body: input })

export const setMandantUsers = (id: string, userIds: string[]) =>
  api<MandantWithAccess>(`/admin/mandanten/${id}/users`, { method: 'PUT', body: { userIds } })
