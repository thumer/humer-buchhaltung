import type { Beleg } from '../api/belege.ts'
import { Badge } from '../ui/Feedback.tsx'
import { zustandAnzeigeVon } from './belegTexte.ts'

/** Where a stored Beleg stands: „Zu prüfen“, „Gebucht“, „Beim Lohnzettel“ or „Verworfen“. */
export function BelegZustandBadge({ beleg }: { beleg: Pick<Beleg, 'zustand' | 'lohnzettel'> }) {
  const { label, tone } = zustandAnzeigeVon(beleg)
  return <Badge tone={tone}>{label}</Badge>
}
