import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** Asset register and depreciation plans. Placeholder until the screen is built. */
export function AnlagenPage() {
  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Anlagen" lead="Anlagenverzeichnis und Abschreibung." />
      <p className="mt-6 text-ink-muted">Hier steht bald das Anlagenverzeichnis mit dem Abschreibungsplan über die Jahre.</p>
    </>
  )
}
