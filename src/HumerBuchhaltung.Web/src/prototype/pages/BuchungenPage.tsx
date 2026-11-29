import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** The Buchungsliste with filters and sums. Placeholder until the screen is built. */
export function BuchungenPage() {
  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Buchungen" lead="Alle Einnahmen und Ausgaben des Jahres." />
      <p className="mt-6 text-ink-muted">Hier steht bald die Liste der Buchungen mit Filtern und Summen; ein Klick auf eine Summe zeigt die Einzelposten.</p>
    </>
  )
}
