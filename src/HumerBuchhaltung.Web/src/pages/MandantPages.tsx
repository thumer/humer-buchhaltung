import { useQuery } from '@tanstack/react-query'
import { Link, Outlet, useNavigate, useRouteContext } from '@tanstack/react-router'
import { useEffect } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText, mandantQuery, ownMandantenQuery } from '../api/queries.ts'
import { rememberMandant, useMandantId } from '../app/mandantContext.ts'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { PageHeader, RowButton, RowList, RowTitle } from '../ui/Layout.tsx'

/** Frame of all pages of one Mandant: makes sure the Mandant exists and may be opened. */
export function MandantLayout() {
  const mandantId = useMandantId()
  const { isPending, error } = useQuery(mandantQuery(mandantId))

  useEffect(() => {
    if (!isPending && !error) rememberMandant(mandantId)
  }, [mandantId, isPending, error])

  if (isPending) {
    return <Loading />
  }

  if (error) {
    return error instanceof ApiError && error.status === 404 ? (
      <>
        <PageHeader
          title="Mandant nicht gefunden"
          lead="Diesen Mandanten gibt es nicht, oder er ist diesem Zugang nicht zugeordnet. Zuordnungen vergibt ein Administrator."
        />
        <p className="mt-6">
          <Link to="/mandanten">Zu meinen Mandanten</Link>
        </p>
      </>
    ) : (
      <Notice kind="error">{errorText(error)}</Notice>
    )
  }

  return <Outlet />
}

/** All Mandanten the signed-in person may work in. */
export function MandantChooserPage() {
  const { user } = useRouteContext({ from: '__root__' })
  const navigate = useNavigate()
  const { data: mandanten, isPending, error } = useQuery(ownMandantenQuery)

  return (
    <>
      <PageHeader title="Meine Mandanten" lead="Ein Mandant ist ein eigener Bereich mit eigenen Büchern: ein Betrieb oder eine Person." />
      <div className="mt-8">
        {isPending ? (
          <Loading>Mandanten werden geladen …</Loading>
        ) : error ? (
          <Notice kind="error">{errorText(error)}</Notice>
        ) : mandanten.length === 0 ? (
          <EmptyState title="Noch kein Mandant zugeordnet">
            {user.isAdmin ? (
              <>
                Unter <Link to="/verwaltung/mandanten">Verwaltung → Mandanten</Link> lassen sich Mandanten anlegen und Zugänge zuordnen.
              </>
            ) : (
              'Die Zuordnung erledigt ein Administrator.'
            )}
          </EmptyState>
        ) : (
          <RowList>
            {mandanten.map((mandant) => (
              <RowButton key={mandant.id} onClick={() => void navigate({ to: '/m/$mandantId', params: { mandantId: mandant.id } })}>
                <RowTitle title={mandant.name} sub={mandant.type} />
                <span aria-hidden="true" className="text-ink-faint">
                  →
                </span>
              </RowButton>
            ))}
          </RowList>
        )}
      </div>
    </>
  )
}

