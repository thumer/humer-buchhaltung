import type { ComponentProps } from 'react'
import { Badge } from '../../ui/Feedback.tsx'
import type { BelegStatus, BuchungStatus, EingangStatus, MeldezeitraumStatus, Sicherheit } from '../model.ts'

type Tone = NonNullable<ComponentProps<typeof Badge>['tone']>

/** Every state a Vorgang can show. "Offen" means the same for an Eingangsvorgang and a Meldezeitraum. */
export type Status = BuchungStatus | EingangStatus | BelegStatus | MeldezeitraumStatus

// Warning colour for what waits for a person, accent for what is done, neutral for what is closed.
const states: Record<Status, { label: string; tone: Tone }> = {
  Vorschlag: { label: 'Vorschlag', tone: 'warning' },
  Geprueft: { label: 'Geprüft', tone: 'accent' },
  Gemeldet: { label: 'Gemeldet', tone: 'neutral' },
  Festgeschrieben: { label: 'Festgeschrieben', tone: 'neutral' },
  Offen: { label: 'Offen', tone: 'warning' },
  Bestaetigt: { label: 'Gebucht', tone: 'accent' },
  Abgelehnt: { label: 'Abgelehnt', tone: 'neutral' },
  ZuPruefen: { label: 'Zu prüfen', tone: 'warning' },
  ImEingang: { label: 'Im Eingang', tone: 'neutral' },
  Gebucht: { label: 'Gebucht', tone: 'accent' },
  Verworfen: { label: 'Verworfen', tone: 'neutral' },
}

/** The word for a state, as the badge shows it; for filters and sentences that name a state. */
export function statusText(status: Status): string {
  return states[status].label
}

/** The state of a Buchung, Eingangsvorgang, Beleg or Meldezeitraum, always worded the same way. */
export function StatusBadge({ status }: { status: Status }) {
  const { label, tone } = states[status]
  return <Badge tone={tone}>{label}</Badge>
}

const sicherheiten: Record<Sicherheit, { label: string; tone: Tone }> = {
  Hoch: { label: 'Sicher erkannt', tone: 'accent' },
  Mittel: { label: 'Bitte prüfen', tone: 'warning' },
  Niedrig: { label: 'Unsicher', tone: 'danger' },
}

/** How sure the preparation is about a Vorgang or a recognised field. */
export function SicherheitBadge({ sicherheit }: { sicherheit: Sicherheit }) {
  const { label, tone } = sicherheiten[sicherheit]
  return <Badge tone={tone}>{label}</Badge>
}
