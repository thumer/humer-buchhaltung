import type { BelegZustand } from '../api/belege.ts'
import { Badge } from '../ui/Feedback.tsx'
import { zustandAnzeige } from './belegTexte.ts'

/** Where a stored Beleg stands: „Zu prüfen“, „Gebucht“ or „Verworfen“. */
export function BelegZustandBadge({ zustand }: { zustand: BelegZustand }) {
  const { label, tone } = zustandAnzeige[zustand]
  return <Badge tone={tone}>{label}</Badge>
}
