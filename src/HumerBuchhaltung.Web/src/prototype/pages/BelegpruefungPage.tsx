import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** Reviewing uploaded Belege: original on the left, fields on the right. Placeholder until the screen is built. */
export function BelegpruefungPage() {
  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Belegprüfung" lead="Belege, die noch niemand angesehen hat." />
      <p className="mt-6 text-ink-muted">Hier steht bald links der Beleg und rechts, was daraus gelesen wurde, mit „Weiter zum nächsten“.</p>
    </>
  )
}
