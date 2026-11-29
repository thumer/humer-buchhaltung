import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** Prepared Vorgänge waiting for confirmation. Placeholder until the screen is built. */
export function EingangPage() {
  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Eingang" lead="Was hereingekommen und schon vorbereitet ist." />
      <p className="mt-6 text-ink-muted">Hier stehen bald die vorbereiteten Vorgänge, zu bestätigen mit einer Taste, auch mehrere auf einmal.</p>
    </>
  )
}
