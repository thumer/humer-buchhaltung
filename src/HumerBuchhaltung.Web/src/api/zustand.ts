/** Antwort von GET /api/zustand. */
export interface Zustand {
  status: string
  version: string
  modus: 'Normal' | 'Demo'
}

export async function zustandLesen(signal?: AbortSignal): Promise<Zustand> {
  const antwort = await fetch('/api/zustand', {
    headers: { Accept: 'application/json' },
    signal,
  })
  if (!antwort.ok) {
    throw new Error(`Die Anwendung antwortet mit Status ${antwort.status}.`)
  }
  return (await antwort.json()) as Zustand
}
