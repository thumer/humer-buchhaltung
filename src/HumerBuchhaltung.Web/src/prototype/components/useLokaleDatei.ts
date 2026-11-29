import { useCallback, useEffect, useRef, useState } from 'react'
import type { BelegDatei } from '../model.ts'

/**
 * A file chosen or photographed in this browser, shown through a blob: address until it is sent.
 * The address is freed as soon as the file is no longer shown, unless it was handed to the store
 * (`abgeben`): from then on a Beleg shows the file by it. Sending failed, `zuruecknehmen` makes it
 * the page's own again.
 */
export function useLokaleDatei() {
  const [datei, setDatei] = useState<BelegDatei | null>(null)
  // The address this page still owns and therefore frees.
  const eigene = useRef<string | null>(null)

  const freigeben = useCallback(() => {
    if (eigene.current) URL.revokeObjectURL(eigene.current)
    eigene.current = null
  }, [])

  useEffect(() => freigeben, [freigeben])

  const waehlen = useCallback(
    (file: File | null) => {
      freigeben()
      const neu = file ? { url: URL.createObjectURL(file), name: file.name, medientyp: file.type, groesse: file.size } : null
      eigene.current = neu?.url ?? null
      setDatei(neu)
    },
    [freigeben],
  )

  const abgeben = useCallback(() => {
    eigene.current = null
    return datei
  }, [datei])

  const zuruecknehmen = useCallback(() => {
    eigene.current = datei?.url ?? null
  }, [datei])

  return { datei, waehlen, abgeben, zuruecknehmen }
}
