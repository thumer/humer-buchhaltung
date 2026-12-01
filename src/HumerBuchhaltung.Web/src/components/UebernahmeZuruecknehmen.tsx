import type { Ruecknahme } from '../api/buchungen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'

/** The sentence beside a transfer that cannot be taken back here, or null when it can; `gemeldetIn` is the period whose report contains its Buchung. */
export function ruecknahmeSatz(ruecknahme: Ruecknahme, belegnummer: string, gemeldetIn: string | null): string | null {
  switch (ruecknahme) {
    case 'Zuruecknehmen':
    case 'Freigeben':
      return null
    case 'Gemeldet':
      return ` Die Buchung ist mit der UVA ${gemeldetIn ? `für das ${gemeldetIn} ` : ''}gemeldet. Korrigiert wird mit einem Storno der Buchung „${belegnummer}“; danach lässt sich das Jahr hier freigeben und neu übernehmen.`
    case 'Festgeschrieben':
      return ' Das Jahr ist festgeschrieben; die Übernahme bleibt, wie sie ist.'
  }
}

/** The button text for a transfer that can be taken back or released. */
export const ruecknahmeKnopf = (ruecknahme: Ruecknahme) => (ruecknahme === 'Freigeben' ? 'Jahr wieder freigeben' : 'Übernahme zurücknehmen')

/**
 * Asks once before a transfer is taken back or released. Taking back removes the Buchung (its generated PDF stays among
 * the discarded Belege); releasing after a Storno only opens the year again, Buchung and Storno stay.
 */
export function UebernahmeZuruecknehmenDialog({
  ruecknahme,
  belegnummer,
  danach,
  busy,
  onConfirm,
  onClose,
}: {
  ruecknahme: Ruecknahme
  belegnummer: string
  /** What can be done once it is taken back: „Die Fahrten lassen sich wieder ändern.“ */
  danach: string
  busy: boolean
  onConfirm: () => void
  onClose: () => void
}) {
  const freigeben = ruecknahme === 'Freigeben'
  return (
    <Dialog
      title={freigeben ? 'Jahr wieder freigeben?' : 'Übernahme zurücknehmen?'}
      description={
        freigeben
          ? `Die stornierte Buchung „${belegnummer}“ und ihr Storno bleiben stehen. ${danach}`
          : `Die Buchung „${belegnummer}“ wird entfernt; das von der Anwendung erstellte PDF bleibt unter den verworfenen Belegen, weitere Belege der Buchung gehen zurück in die Belegprüfung. ${danach}`
      }
      onClose={onClose}
    >
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" onClick={onConfirm} disabled={busy}>
          {freigeben ? 'Freigeben' : 'Zurücknehmen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
