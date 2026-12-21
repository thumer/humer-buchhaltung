import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { rechnungQuery, rechnungseinstellungenQuery } from '../api/rechnungen.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { PageHeader } from '../ui/Layout.tsx'
import { EntwurfForm, type Sofort } from './EntwurfForm.tsx'
import { RechnungAnsicht } from './RechnungAnsicht.tsx'
const rechnungRoute = getRouteApi('/m/$mandantId/rechnungen/$rechnungId')

/** A new draft has nothing in the address: its dates are kept with the draft itself. */
export function validateEntwurfSuche(): Record<string, never> {
  return {}
}

/**
 * `ausgestellt`: the invoice was just issued (its notice shows once); `ausstellen`: the new draft just saved is to be
 * issued, its confirmation opens at once; `vorschau`: the same for its preview. All leave the address once read.
 */
export function validateRechnungSuche(search: Record<string, unknown>): { ausgestellt?: boolean; ausstellen?: boolean; vorschau?: boolean } {
  const ja = (wert: unknown) => (wert === true || wert === 'true' ? true : undefined)
  return { ausgestellt: ja(search['ausgestellt']), ausstellen: ja(search['ausstellen']), vorschau: ja(search['vorschau']) }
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
        <EntwurfForm mandantId={mandantId} entwurf={null} />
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
  const navigate = rechnungRoute.useNavigate()
  // Read once when the page opens; the address forgets them, so that a reload or a link does not repeat them.
  // Per invoice: moving to another invoice (a Stornorechnung just issued) starts anew; a flag arriving later for the
  // same invoice (the draft on screen was just issued) is taken too.
  const [merker, setMerker] = useState({ id: rechnungId, ausgestellt: false, ausstellen: false, vorschau: false })
  const andere = merker.id !== rechnungId
  const jetzt = {
    id: rechnungId,
    ausgestellt: (!andere && merker.ausgestellt) || suche.ausgestellt === true,
    ausstellen: (!andere && merker.ausstellen) || suche.ausstellen === true,
    vorschau: (!andere && merker.vorschau) || suche.vorschau === true,
  }
  if (andere || jetzt.ausgestellt !== merker.ausgestellt || jetzt.ausstellen !== merker.ausstellen || jetzt.vorschau !== merker.vorschau) setMerker(jetzt)
  const geradeAusgestellt = jetzt.ausgestellt
  const sofort: Sofort | undefined = jetzt.ausstellen ? 'ausstellen' : jetzt.vorschau ? 'vorschau' : undefined
  const adresseAufraeumen = useCallback(() => {
    void navigate({ to: '.', search: (vorher) => ({ jahr: vorher.jahr }), replace: true })
  }, [navigate])
  useEffect(() => {
    if (suche.ausgestellt) adresseAufraeumen()
  }, [suche.ausgestellt, adresseAufraeumen])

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
            ? 'Diese Rechnung gibt es in diesem Mandanten nicht (mehr). Ein gelöschter Entwurf oder eine zurückgenommene Übernahme ist weg; ausgestellte Rechnungen bleiben immer.'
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
          <EntwurfForm key={daten.id} mandantId={mandantId} entwurf={daten} sofort={sofort} onSofortGelesen={adresseAufraeumen} />
        )}
      </>
    )
  }

  return (
    <>
      <ZurListe />
      <RechnungAnsicht mandantId={mandantId} rechnung={daten} geradeAusgestellt={geradeAusgestellt} />
    </>
  )
}
