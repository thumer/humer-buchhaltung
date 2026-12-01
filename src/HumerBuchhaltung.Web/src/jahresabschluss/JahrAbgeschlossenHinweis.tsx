import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { jahresabschlussQuery } from '../api/jahresabschluss.ts'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate } from '../ui/format.ts'

/**
 * A quiet line on an evaluation of a closed year (Einnahmen-Ausgaben-Rechnung, UVA, Export): the year is closed, since when,
 * and where it says more. Nothing while the year is open or the answer is not there yet.
 */
export function JahrAbgeschlossenHinweis({ mandantId, jahr, className }: { mandantId: string; jahr: number; className?: string }) {
  const { data } = useQuery({ ...jahresabschlussQuery(mandantId, jahr), staleTime: 60_000 })
  if (!data?.abschluss) return null

  return (
    <Notice className={className}>
      Das Jahr {jahr} ist seit {formatDate(data.abschluss.abgeschlossenAm)} abgeschlossen; seine Zahlen ändern sich nicht mehr.{' '}
      <Link to="/m/$mandantId/abschluss" params={{ mandantId }} search={{ jahr }}>
        Zum Abschluss
      </Link>
    </Notice>
  )
}
