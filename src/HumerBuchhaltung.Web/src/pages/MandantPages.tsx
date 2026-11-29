import { useQuery } from '@tanstack/react-query'
import { Link, Outlet, useNavigate, useRouteContext } from '@tanstack/react-router'
import { useEffect } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText, mandantQuery, ownMandantenQuery } from '../api/queries.ts'
import { rememberMandant, useJahr, useMandantId } from '../app/mandantContext.ts'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { Card, PageHeader, RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'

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

/** Start page of a Mandant. "What is to do?" follows with stage 1; until then it shows where things are. */
export function MandantHomePage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { data: mandant } = useQuery(mandantQuery(mandantId))

  return (
    <>
      <PageHeader title={mandant?.name ?? ''} lead={`${mandant?.type ?? ''} · Jahr ${jahr}`} />

      <Section title="Was ist zu tun?">
        <Card className="px-5 py-6">
          <p className="font-semibold">Hier steht bald, was offen ist.</p>
          <p className="mt-1 max-w-prose text-ink-muted">
            Offene Belege, fehlende Buchungen, die nächste Frist und der Stand des laufenden Quartals folgen mit den
            nächsten Arbeitspaketen.
          </p>
        </Card>
      </Section>

      <Section title="Schon vorhanden">
        <ul className="grid gap-3 sm:grid-cols-2">
          <li>
            <Link
              to="/m/$mandantId/stammdaten"
              params={{ mandantId }}
              className="block rounded-card border border-line bg-surface px-5 py-4 text-ink no-underline hover:border-line-strong hover:bg-sunken"
            >
              <span className="font-semibold">Stammdaten</span>
              <span className="mt-1 block text-ink-muted">Personen, Steuerprofil, Bankkonten, Geschäftspartner, Standorte und Kategorien.</span>
            </Link>
          </li>
          <li>
            <Link
              to="/m/$mandantId/protokoll"
              params={{ mandantId }}
              className="block rounded-card border border-line bg-surface px-5 py-4 text-ink no-underline hover:border-line-strong hover:bg-sunken"
            >
              <span className="font-semibold">Änderungsprotokoll</span>
              <span className="mt-1 block text-ink-muted">Wer hat wann was erfasst oder geändert.</span>
            </Link>
          </li>
        </ul>
      </Section>
    </>
  )
}
