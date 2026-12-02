import { useEffect, useState } from 'react'
import { nachfrageFrist, nachfragenNeuBeginnen, type Warten } from '../api/unterlagen.ts'

/**
 * Whether a page has seen a version waiting longer than it asks again (`nachfrageFrist`: two minutes for the preparation,
 * longer while a scan is read); then it says so instead of asking on. Opening the page starts asking anew – „später
 * wieder ansehen“ means exactly that.
 */
export function useNachfrageFrist(queryKey: readonly unknown[], warten: Warten): boolean {
  const schluessel = JSON.stringify(queryKey)
  const [abgelaufen, setAbgelaufen] = useState(false)

  useEffect(() => {
    nachfragenNeuBeginnen(schluessel)
  }, [schluessel])

  useEffect(() => {
    if (!warten) return undefined
    const timer = window.setTimeout(() => setAbgelaufen(true), nachfrageFrist(warten))
    return () => {
      window.clearTimeout(timer)
      setAbgelaufen(false)
    }
  }, [warten, schluessel])

  return Boolean(warten) && abgelaufen
}
