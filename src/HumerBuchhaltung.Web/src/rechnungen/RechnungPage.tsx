import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import type { ReactNode } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { rechnungQuery, rechnungseinstellungenQuery } from '../api/rechnungen.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { PageHeader } from '../ui/Layout.tsx'
import { EntwurfForm } from './EntwurfForm.tsx'
import { RechnungAnsicht } from './RechnungAnsicht.tsx'
import { istDatum } from './texte.ts'

const rechnungRoute = getRouteApi('/m/$mandantId/rechnungen/$rechnungId')
const neuRoute = getRouteApi('/m/$mandantId/rechnungen/neu')

/** Invoice date and due date of a draft, from the address: they are not stored with it. */
export function validateEntwurfSuche(search: Record<string, unknown>): {
  datum?: string
  faellig?: string
} {
  const datum = typeof search['datum'] === 'string' && istDatum(search['datum']) ? search['datum'] : undefined
  const faellig = typeof search['faellig'] === 'string' && istDatum(search['faellig']) ? search['faellig'] : undefined
  return { datum, faellig }
}

export function validateRechnungSuche(search: Record<string, unknown>): {
  datum?: string
  faellig?: string
  ausgestellt?: boolean
} {
  return {
    ...validateEntwurfSuche(search),
    ausgestellt: search['ausgestellt'] === true || search['ausgestellt'] === 'true' ? true : undefined,
  }
}

/** The way back to the list, above every page of an invoice. */
export function ZurListe({ children = 'Alle Rechnungen' }: { children?: ReactNode }) {
  const mandantId = useMandantId()
  return (
    <Link
      to="/m/$mandantId/rechnungen"
      params={{ mandantId }}
      search={(vorher) => ({ jahr: vorher.jahr })}
      className="mb-4 inline-flex items-center gap-1 text-sm"
    >
      <ChevronLeft aria-hidden="true" className="size-4" />
      {children}
    </Link>
  )
}

/** What the draft form needs before it can start: the settings (default Kategorie) and the lists. */
function useGrundlagen(mandantId: string) {
  const einstellungen = useQuery(rechnungseinstellungenQuery(mandantId))
  const partner = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const kategorien = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const alle = [einstellungen, partner, kategorien]
  return {
    pending: alle.some((query) => query.isPending),
    error: alle.find((query) => query.isError)?.error ?? null,
  }
}

export function NeueRechnungPage() {
  const mandantId = useMandantId()
  const suche = neuRoute.useSearch()
  const grundlagen = useGrundlagen(mandantId)
  return (
    <>
      <ZurListe />
      <PageHeader title="Neue Rechnung" lead="Ein Entwurf: Er hat noch keine Nummer und lässt sich ändern, bis er ausgestellt ist." />
      {grundlagen.pending ? (
        <Loading className="mt-8">Einen Moment …</Loading>
      ) : grundlagen.error ? (
        <Notice kind="error" className="mt-8">
          {errorText(grundlagen.error)}
        </Notice>
      ) : (
        <EntwurfForm mandantId={mandantId} entwurf={null} startDatum={suche.datum} startFaellig={suche.faellig} />
      )}
    </>
  )
}

/** One invoice: a draft opens as the form, anything issued as it is. */
export function RechnungPage() {
  const mandantId = useMandantId()
  const { rechnungId } = rechnungRoute.useParams()
  const suche = rechnungRoute.useSearch()
  const rechnung = useQuery(rechnungQuery(mandantId, rechnungId))
  const grundlagen = useGrundlagen(mandantId)

  if (rechnung.isPending || (rechnung.data?.status === 'Entwurf' && grundlagen.pending)) {
    return (
      <>
        <ZurListe />
        <Loading>Die Rechnung wird geladen …</Loading>
      </>
    )
  }

  if (rechnung.isError) {
    return (
      <>
        <ZurListe />
        <PageHeader title="Rechnung" />
        <Notice kind="error" className="mt-6">
          {rechnung.error instanceof ApiError && rechnung.error.status === 404
            ? 'Diese Rechnung gibt es in diesem Mandanten nicht (mehr). Ein gelöschter Entwurf ist weg; ausgestellte Rechnungen bleiben immer.'
            : `Die Rechnung konnte nicht geladen werden. ${errorText(rechnung.error)}`}
        </Notice>
      </>
    )
  }

  const daten = rechnung.data
  if (daten.status === 'Entwurf') {
    return (
      <>
        <ZurListe />
        <PageHeader title="Entwurf" lead="Noch ohne Nummer; ändern geht, bis er ausgestellt ist." />
        {grundlagen.error ? (
          <Notice kind="error" className="mt-8">
            {errorText(grundlagen.error)}
          </Notice>
        ) : (
          <EntwurfForm key={daten.id} mandantId={mandantId} entwurf={daten} startDatum={suche.datum} startFaellig={suche.faellig} />
        )}
      </>
    )
  }

  return (
    <>
      <ZurListe />
      <RechnungAnsicht mandantId={mandantId} rechnung={daten} geradeAusgestellt={suche.ausgestellt === true} />
    </>
  )
}
