import { useEffect, useState } from 'react'
import { maxNachfragenMs, nachfragenNeuBeginnen } from '../api/unterlagen.ts'

/**
 * Whether a page has seen a version waiting longer than it asks again (`maxNachfragenMs`); then it says so instead of
 * asking on. Opening the page starts asking anew – „später wieder ansehen“ means exactly that.
 */
export function useNachfrageFrist(queryKey: readonly unknown[], wartet: boolean): boolean {
  const schluessel = JSON.stringify(queryKey)
  const [abgelaufen, setAbgelaufen] = useState(false)

  useEffect(() => {
    nachfragenNeuBeginnen(schluessel)
  }, [schluessel])

  useEffect(() => {
    if (!wartet) return undefined
    const timer = window.setTimeout(() => setAbgelaufen(true), maxNachfragenMs)
    return () => {
      window.clearTimeout(timer)
      setAbgelaufen(false)
    }
  }, [wartet, schluessel])

  return wartet && abgelaufen
}
