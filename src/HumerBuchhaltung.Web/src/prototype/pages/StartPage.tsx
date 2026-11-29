import { useQuery } from '@tanstack/react-query'
import { mandantQuery } from '../../api/queries.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'

/** Start of a Mandant in the prototype: "What is to do?". Placeholder until the screen is built. */
export function StartPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { data: mandant } = useQuery(mandantQuery(mandantId))

  return (
    <>
      <PrototypeNotice />
      <PageHeader title={mandant?.name ?? ''} lead={`${mandant?.type ?? ''} · Jahr ${jahr}`} />
      <p className="mt-6 text-ink-muted">Hier steht bald, was zu tun ist: offene Vorgänge, die nächste Frist und der Stand des laufenden Quartals.</p>
    </>
  )
}
