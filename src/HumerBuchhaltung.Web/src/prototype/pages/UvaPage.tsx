import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** The UVA of a Meldezeitraum. Placeholder until the screen is built. */
export function UvaPage() {
  return (
    <>
      <PrototypeNotice />
      <PageHeader title="UVA" lead="Umsatzsteuervoranmeldung je Quartal." />
      <p className="mt-6 text-ink-muted">Hier stehen bald die Kennzahlen in der Reihenfolge von FinanzOnline, das Ergebnis als Zahllast oder Guthaben und die Belege dahinter.</p>
    </>
  )
}
