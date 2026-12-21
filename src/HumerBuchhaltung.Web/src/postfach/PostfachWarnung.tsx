import { useQuery } from '@tanstack/react-query'
import { Link, useLocation } from '@tanstack/react-router'
import { postfachVerwaltungQuery } from '../api/postfach.ts'
import { Notice } from '../ui/Feedback.tsx'

/**
 * Tells administrators on every page when a mailbox with folders has to be connected again: until then nothing arrives
 * from it, and nobody notices otherwise. Asked only for administrators, and only now and then.
 */
export function PostfachWarnung({ isAdmin }: { isAdmin: boolean }) {
  const aufDerSeite = useLocation({ select: (location) => location.pathname.startsWith('/verwaltung/postfach') })
  const { data: stand } = useQuery({ ...postfachVerwaltungQuery, enabled: isAdmin, staleTime: 5 * 60_000, refetchInterval: 15 * 60_000 })
  if (!stand?.verfuegbar || !stand.gestoert || aufDerSeite) return null

  return (
    <Notice kind="warning" className="no-print mb-6">
      Ein Postfach muss neu verbunden werden. Bis dahin kommt aus ihm nichts an. <Link to="/verwaltung/postfach">Zum Postfach</Link>
    </Notice>
  )
}
