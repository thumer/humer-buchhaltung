import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** Photographing a Beleg with the phone and sending it to the Eingang. Placeholder until the screen is built. */
export function BelegAufnehmenPage() {
  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Beleg aufnehmen" lead="Fotografieren und abschicken, der Rest passiert am Schreibtisch." />
      <p className="mt-6 text-ink-muted">Hier lässt sich bald ein Beleg mit dem Handy fotografieren und abschicken, mit dem Stand der zuletzt geschickten.</p>
    </>
  )
}
