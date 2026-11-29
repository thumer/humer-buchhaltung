import { useParams } from '@tanstack/react-router'
import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** Entering a new Buchung (buchungen/neu) or showing one (buchungen/<ID>). Placeholder until the screen is built. */
export function BuchungFormPage() {
  const { buchungId } = useParams({ strict: false })

  return (
    <>
      <PrototypeNotice />
      <PageHeader title={buchungId ? 'Buchung' : 'Buchung erfassen'} lead="Partner, Daten und Positionen, bei Bedarf mit Begründung und Privatanteil." />
      <p className="mt-6 text-ink-muted">Hier steht bald das Formular für eine Buchung.</p>
    </>
  )
}
