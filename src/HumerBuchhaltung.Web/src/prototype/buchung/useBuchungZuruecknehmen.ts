import { useUnlinkBeleg } from '../../api/belege.ts'
import { useDeleteBuchung, type BuchungView } from '../../api/buchungen.ts'

/**
 * „Rückgängig“ for a Buchung just entered: its Belege are taken off first (they wait in the
 * Belegprüfung again), then the Buchung goes – the server keeps a Buchung that still has a Beleg.
 */
export function useBuchungZuruecknehmen(mandantId: string) {
  const unlink = useUnlinkBeleg(mandantId)
  const remove = useDeleteBuchung(mandantId)
  return async (buchung: Pick<BuchungView, 'id' | 'version' | 'belegIds'>) => {
    for (const belegId of buchung.belegIds) await unlink.mutateAsync(belegId)
    await remove.mutateAsync({ id: buchung.id, version: buchung.version })
  }
}
