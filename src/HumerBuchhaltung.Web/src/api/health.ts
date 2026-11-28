/** Response of GET /api/health. */
export interface Health {
  status: string
  version: string
  mode: 'Normal' | 'Demo'
  database: 'NotConfigured' | 'Reachable' | 'Unreachable'
}

export async function getHealth(signal?: AbortSignal): Promise<Health> {
  const response = await fetch('/api/health', {
    headers: { Accept: 'application/json' },
    signal,
  })
  if (!response.ok) {
    throw new Error(`Die Anwendung antwortet mit Status ${response.status}.`)
  }
  return (await response.json()) as Health
}
