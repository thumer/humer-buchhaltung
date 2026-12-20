import type { Ruecknahme } from '../api/buchungen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'

/**
 * The sentence beside a transfer that cannot be taken back here, or null when it can. While its year is open it can be
 * taken back, also when its Buchung is reported (docs/AENDERN-STATT-STORNO.md); only a closed year keeps it.
 */
export function ruecknahmeSatz(ruecknahme: Ruecknahme): string | null {
  switch (ruecknahme) {
    case 'Zuruecknehmen':
    case 'Freigeben':
      return null
    // No longer sent by the server; kept for older answers.
    case 'Gemeldet':
      return ' Die Übernahme lässt sich hier gerade nicht zurücknehmen.'
    case 'Festgeschrieben':
      return ' Das Jahr ist abgeschlossen; die Übernahme bleibt, wie sie ist.'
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
