import { useDiscardBeleg, useRestoreBeleg, type Beleg } from '../api/belege.ts'
import { errorText } from '../api/queries.ts'
import { useToast } from '../ui/Toast.tsx'
import { belegName } from './belegTexte.ts'

/**
 * Discarding a Beleg the way the application undoes instead of asking: discard at once, then a
 * message with „Rückgängig“, which restores it. The file stays stored either way. Returns the
 * function and whether a discard or restore is under way. Refusals (the Beleg proves a Buchung)
 * appear as a message too.
 */
export function useBelegVerwerfen(mandantId: string) {
  const discard = useDiscardBeleg(mandantId)
  const restore = useRestoreBeleg(mandantId)
  const toast = useToast()

  async function verwerfen(beleg: Pick<Beleg, 'id' | 'fileName' | 'mediaType' | 'eingegangenAm'>): Promise<Beleg | undefined> {
    try {
      const verworfen = await discard.mutateAsync(beleg.id)
      toast({
        text: `Verworfen: „${belegName(beleg)}“. Er wird nicht gebucht.`,
        undo: () => void zuruecknehmen(beleg),
      })
      return verworfen
    } catch (error) {
      toast({ text: errorText(error) })
      return undefined
    }
  }

  async function zuruecknehmen(beleg: Pick<Beleg, 'id' | 'fileName' | 'mediaType' | 'eingegangenAm'>): Promise<Beleg | undefined> {
    try {
      const wieder = await restore.mutateAsync(beleg.id)
      toast({ text: 'Rückgängig gemacht – der Beleg wartet wieder auf die Prüfung.' })
      return wieder
    } catch (error) {
      toast({ text: errorText(error) })
      return undefined
    }
  }

  return { verwerfen, zuruecknehmen, beschaeftigt: discard.isPending || restore.isPending }
}
