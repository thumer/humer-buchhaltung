import { useEffect, useEffectEvent, useState } from 'react'

/**
 * `wert` once it has stood still for `ms` milliseconds, compared by content: while a person types an
 * amount, the server is asked once at the end instead of for every key.
 */
export function useVerzoegert<T>(wert: T, ms: number): T {
  const inhalt = JSON.stringify(wert)
  const [stand, setStand] = useState(wert)
  const uebernehmen = useEffectEvent(() => setStand(wert))

  useEffect(() => {
    const timer = window.setTimeout(uebernehmen, ms)
    return () => window.clearTimeout(timer)
  }, [inhalt, ms])

  return stand
}
