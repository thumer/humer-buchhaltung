import type { VermittlungsfallStatus } from '../api/vermittlungsfaelle.ts'

// What the list of Vermittlungsfälle keeps in its address: the state shown and whether „Abrechnen“ opens at once (the
// way from the start page). The text search stays on the page: it may hold an end customer's name, which never goes
// into an address.

export interface VermittlungsfaelleSuche {
  status?: VermittlungsfallStatus
  abrechnen?: boolean
}

const alle: readonly VermittlungsfallStatus[] = ['Beraten', 'AuftragErteilt', 'Abgerechnet', 'Bezahlt']

export function validateVermittlungsfaelleSuche(search: Record<string, unknown>): VermittlungsfaelleSuche {
  const status = alle.find((entry) => entry === search['status'])
  const abrechnen = search['abrechnen'] === true || search['abrechnen'] === 'true'
  return {
    ...(status ? { status } : {}),
    ...(abrechnen ? { abrechnen: true } : {}),
  }
}
