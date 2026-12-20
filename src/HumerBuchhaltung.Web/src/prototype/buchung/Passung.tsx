import type { DoppeltGrund, GeschaeftsfallStaerke } from '../../api/buchungen.ts'
import { Badge } from '../../ui/Feedback.tsx'

// How sure the server's rule for „the same business case“ (docs/DOPPELTE.md) is that a Beleg and a Buchung belong together,
// and why – in the words the server sends. Nothing is compared here.

/** The strength in calm words, for a badge. */
export const staerkeText: Record<GeschaeftsfallStaerke, { label: string; tone: 'accent' | 'neutral' }> = {
  Sicher: { label: 'passt sicher', tone: 'accent' },
  Wahrscheinlich: { label: 'passt wahrscheinlich', tone: 'accent' },
  Moeglich: { label: 'könnte passen', tone: 'neutral' },
}

/** The badge with the strength. */
export function StaerkeBadge({ staerke }: { staerke: GeschaeftsfallStaerke }) {
  const text = staerkeText[staerke]
  return <Badge tone={text.tone}>{text.label}</Badge>
}

/** The server's reasons in one line: „gleicher Betrag auf den Cent · gleiche Belegnummer“. */
export function Gruende({ gruende }: { gruende: readonly DoppeltGrund[] }) {
  if (gruende.length === 0) return null
  return <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{gruende.map((grund) => grund.text).join(' · ')}</span>
}

/**
 * The one match the server is sure of, when there is exactly one: that one is chosen beforehand. With several sure
 * matches none is, the person picks.
 */
export function einzigerSicherer<T extends { staerke: GeschaeftsfallStaerke }>(treffer: readonly T[]): T | undefined {
  const sichere = treffer.filter((eintrag) => eintrag.staerke === 'Sicher')
  return sichere.length === 1 ? sichere[0] : undefined
}
