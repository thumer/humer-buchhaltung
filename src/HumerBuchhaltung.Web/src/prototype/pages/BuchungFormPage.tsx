import { useQueries, useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { NotFoundPage } from '../../app/AppShell.tsx'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { PageHeader, SplitView } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BelegBereich, type LokaleDatei } from '../buchung/BelegBereich.tsx'
import { BuchungForm, type SpeicherWeise } from '../buchung/BuchungForm.tsx'
import { StornoDialog } from '../buchung/StornoDialog.tsx'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { sicherheitAusErkannt, summe } from '../buchung/werte.ts'
import { belegStatus, eingabeAusVorlage, jahrVon, meldezeitraumIdVon, stichtag, stornoZu } from '../calc.ts'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { heute } from '../fixtures.ts'
import type { Beleg, BuchungArt, BuchungEingabe, Meldezeitraum } from '../model.ts'
import {
  belegpruefungQuery,
  belegQuery,
  buchungenQuery,
  buchungQuery,
  eingangQuery,
  meldezeitraeumeQuery,
  prototypStammdatenQuery,
  useAttachBeleg,
  useCreateBuchung,
  useStornoBuchung,
  useUpdateBuchung,
  vorlagenQuery,
} from '../queries.ts'
import { prototypRoutes } from '../routes.ts'

/**
 * Entering a Buchung by hand (buchungen/neu, optionally from a Vorlage, a Beleg or as Einnahme)
 * and looking at or changing an existing one (buchungen/<ID>). The form is BuchungForm; this page
 * adds the document beside it, the way in and out, and the Storno.
 */
export function BuchungFormPage() {
  const { buchungId } = useParams({ strict: false })
  const search = useSearch({ strict: false })

  return (
    <>
      <PrototypeNotice />
      {buchungId ? (
        <BestehendeBuchung key={buchungId} buchungId={buchungId} />
      ) : (
        // A new start (another Vorlage or Beleg in the address) begins with a fresh form.
        <NeueBuchung key={`${search.vorlage ?? ''}|${search.beleg ?? ''}|${search.art ?? ''}`} />
      )}
    </>
  )
}

function ZurListe() {
  const mandantId = useMandantId()
  return (
    <p className="no-print mb-3">
      <Link to="/m/$mandantId/buchungen" params={{ mandantId }} className="-ml-1 inline-flex min-h-11 items-center gap-1 rounded-control pr-2 no-underline hover:underline">
        <ChevronLeft aria-hidden="true" className="size-5" />
        Buchungen
      </Link>
    </p>
  )
}

/** The periods of this year and of the year looked at, for the early warning about reported periods. */
function useMeldezeitraeume(mandantId: string, jahre: readonly number[]): Meldezeitraum[] {
  return useQueries({
    queries: [...new Set(jahre)].map((jahr) => meldezeitraeumeQuery(mandantId, jahr)),
    combine: (results) => results.flatMap((result) => result.data ?? []),
  })
}

function leereEingabe(art: BuchungArt): BuchungEingabe {
  return { art, partnerId: '', belegnummer: '', belegdatum: heute, zahlungsweg: 'Bank', herkunft: 'Manuell', positionen: [] }
}

/** For a pile of receipts: what usually stays the same from one to the next. */
function naechsteEingabe(vorige: BuchungEingabe): BuchungEingabe {
  return { ...leereEingabe(vorige.art), belegdatum: vorige.belegdatum, zahlungsweg: vorige.zahlungsweg, anlageId: vorige.anlageId }
}

/** What a Beleg already says: the recognised proposal, or at least number and dates. */
function eingabeAusBeleg(beleg: Beleg, art: BuchungArt): BuchungEingabe {
  if (beleg.vorschlag) return { ...beleg.vorschlag, belegId: beleg.id }
  return { ...leereEingabe(art), belegnummer: beleg.nummer, belegdatum: beleg.datum, leistungsdatum: beleg.leistungsdatum, herkunft: beleg.quelle, belegId: beleg.id }
}

// --- New ----------------------------------------------------------------------------------------

function NeueBuchung() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const search = prototypRoutes.buchungNeu.useSearch()
  const navigate = useNavigate()
  const toast = useToast()

  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const vorlagen = useQuery({ ...vorlagenQuery(mandantId), enabled: search.vorlage !== undefined })
  const beleg = useQuery({ ...belegQuery(mandantId, search.beleg ?? ''), enabled: search.beleg !== undefined, retry: false })
  const eingang = useQuery({ ...eingangQuery(mandantId), enabled: search.beleg !== undefined })
  const meldezeitraeume = useMeldezeitraeume(mandantId, [jahrVon(heute), jahr])
  const create = useCreateBuchung(mandantId)

  // After „Speichern und nächste erfassen“ the next form starts from what stays the same.
  const [folge, setFolge] = useState<{ nummer: number; eingabe: BuchungEingabe } | null>(null)
  const [lokal, setLokal] = useState<LokaleDatei | null>(null)
  useEffect(() => () => (lokal ? URL.revokeObjectURL(lokal.url) : undefined), [lokal])

  const laedt =
    stammdaten.isPending || (search.vorlage !== undefined && vorlagen.isPending) || (search.beleg !== undefined && (beleg.isPending || eingang.isPending))

  const kopf = (
    <>
      <ZurListe />
      <PageHeader title="Buchung erfassen" lead="Was auf dem Beleg steht. Meist genügt der Bruttobetrag – Netto und Steuer rechnen sich selbst." />
    </>
  )

  if (laedt) {
    return (
      <>
        {kopf}
        <Loading className="mt-8" />
      </>
    )
  }
  if (!stammdaten.data) {
    return (
      <>
        {kopf}
        <Notice kind="error" className="mt-8">
          {errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const art = search.art ?? 'Ausgabe'
  const vorlage = search.vorlage ? vorlagen.data?.find((entry) => entry.id === search.vorlage) : undefined
  const belegDaten = beleg.data
  const status = belegDaten && eingang.data ? belegStatus(belegDaten, eingang.data) : undefined
  const belegFrei = belegDaten !== undefined && status === 'ZuPruefen'

  const start: BuchungEingabe = folge
    ? folge.eingabe
    : vorlage
      ? eingabeAusVorlage(vorlage, heute)
      : belegDaten && belegFrei
        ? eingabeAusBeleg(belegDaten, art)
        : leereEingabe(art)
  const sicherheit = belegDaten && belegFrei && !folge ? sicherheitAusErkannt(belegDaten.erkannteFelder, start.positionen.length) : undefined

  const hinweise: ReactNode[] = []
  if (search.vorlage && !vorlage) hinweise.push('Diese Vorlage gibt es nicht (mehr). Das Formular beginnt leer.')
  if (vorlage && !folge) hinweise.push(`Aus der Vorlage „${vorlage.bezeichnung}“. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen.`)
  if (search.beleg && !belegDaten) hinweise.push('Diesen Beleg gibt es nicht (mehr). Das Formular beginnt leer.')
  if (belegDaten && !belegFrei) {
    hinweise.push(
      status === 'Gebucht' && belegDaten.buchungId ? (
        <>
          Dieser Beleg ist schon gebucht.{' '}
          <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: belegDaten.buchungId }}>
            Zur Buchung
          </Link>
        </>
      ) : status === 'ImEingang' ? (
        <>
          Dieser Beleg wartet schon im Eingang und wird dort bestätigt. <Link to="/m/$mandantId/eingang" params={{ mandantId }}>Zum Eingang</Link>
        </>
      ) : (
        'Dieser Beleg wurde im Eingang verworfen. Das Formular beginnt deshalb ohne ihn.'
      ),
    )
  }

  async function speichern(eingabe: BuchungEingabe, weise: SpeicherWeise) {
    const buchung = await create.mutateAsync(eingabe)
    const partner = stammdaten.data?.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
    toast({ text: `${eingabe.art} gespeichert: ${partner}, ${formatEuro(summe(eingabe.positionen).brutto)}.` })
    setLokal(null)
    if (weise === 'weiter') {
      if (search.vorlage || search.beleg) await navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: { art: eingabe.art }, replace: true })
      else setFolge((vorher) => ({ nummer: (vorher?.nummer ?? 0) + 1, eingabe: naechsteEingabe(eingabe) }))
      return
    }
    // Into the list, at the quarter the new Buchung belongs to.
    const tag = stichtag(buchung)
    await navigate({ to: '/m/$mandantId/buchungen', params: { mandantId }, search: { jahr: jahrVon(tag), zeitraum: meldezeitraumIdVon(tag) } })
  }

  return (
    <>
      {kopf}
      {hinweise.length > 0 ? (
        <div className="mt-6 grid gap-2">
          {hinweise.map((hinweis, index) => (
            <Notice key={index}>{hinweis}</Notice>
          ))}
        </div>
      ) : null}
      <div className="mt-8">
        <SplitView
          ratio="2:3"
          first={
            belegDaten ? (
              <BelegBereich art="beleg" beleg={belegDaten} />
            ) : (
              <BelegBereich
                art="neu"
                lokal={lokal}
                onLokal={(datei) =>
                  setLokal(datei ? { url: URL.createObjectURL(datei), name: datei.name, groesse: datei.size, bild: datei.type.startsWith('image/') } : null)
                }
              />
            )
          }
          second={
            <BuchungForm
              key={folge?.nummer ?? 0}
              initial={start}
              stammdaten={stammdaten.data}
              sicherheit={sicherheit}
              meldezeitraeume={meldezeitraeume}
              autoFocus
              submitLabel="Speichern"
              weiterLabel="Speichern und nächste erfassen"
              onSubmit={speichern}
              onCancel={() => void navigate({ to: '/m/$mandantId/buchungen', params: { mandantId } })}
            />
          }
        />
      </div>
    </>
  )
}

// --- Existing -----------------------------------------------------------------------------------

function BestehendeBuchung({ buchungId }: { buchungId: string }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = useNavigate()
  const toast = useToast()
  const fokusDanach = useFokusDanach()
  const statusHinweis = useRef<HTMLDivElement>(null)
  const [stornoOffen, setStornoOffen] = useState(false)
  const [belegFokus, setBelegFokus] = useState(false)

  const buchungAbfrage = useQuery({ ...buchungQuery(mandantId, buchungId), retry: false })
  const buchung = buchungAbfrage.data
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const jahrDerBuchung = buchung ? jahrVon(stichtag(buchung)) : jahr
  // A Storno is dated today, so it may lie in another year than the Buchung it cancels.
  const alle = useQueries({
    queries: [...new Set([jahrDerBuchung, jahrVon(heute)])].map((entry) => buchungenQuery(mandantId, entry)),
    combine: (results) => results.flatMap((result) => result.data ?? []),
  })
  const original = useQuery({ ...buchungQuery(mandantId, buchung?.stornoVonId ?? ''), enabled: Boolean(buchung?.stornoVonId) })
  const meldezeitraeume = useMeldezeitraeume(mandantId, [jahrDerBuchung, jahrVon(heute)])
  const beleg = useQuery({ ...belegQuery(mandantId, buchung?.belegId ?? ''), enabled: Boolean(buchung?.belegId) })
  const zuPruefen = useQuery({ ...belegpruefungQuery(mandantId), enabled: buchung !== undefined && !buchung.belegId })
  const update = useUpdateBuchung(mandantId)
  const storno = useStornoBuchung(mandantId)
  const attach = useAttachBeleg(mandantId)

  if (buchungAbfrage.error instanceof ApiError && buchungAbfrage.error.status === 404) return <NotFoundPage />

  if (buchungAbfrage.isPending || stammdaten.isPending) {
    return (
      <>
        <ZurListe />
        <PageHeader title="Buchung" />
        <Loading className="mt-8" />
      </>
    )
  }
  if (!buchung || !stammdaten.data) {
    return (
      <>
        <ZurListe />
        <PageHeader title="Buchung" />
        <Notice kind="error" className="mt-8">
          {errorText(buchungAbfrage.error ?? stammdaten.error, 'Die Buchung konnte nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const partner = stammdaten.data.partner.find((entry) => entry.id === buchung.partnerId)
  const stornoDazu = stornoZu(buchung, alle)
  const zeitraum = meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(buchung)))
  const gesperrt = buchung.status === 'Gemeldet' || buchung.status === 'Festgeschrieben'
  const nurAnsehen = gesperrt || Boolean(buchung.stornoVonId) || Boolean(stornoDazu)
  const stornierbar = !buchung.stornoVonId && !stornoDazu
  const titel = buchung.stornoVonId ? `Storno ${buchung.belegnummer}` : `${buchung.art} ${buchung.belegnummer}`

  const zurListe = () => {
    const tag = stichtag(buchung)
    void navigate({ to: '/m/$mandantId/buchungen', params: { mandantId }, search: { jahr: jahrVon(tag), zeitraum: meldezeitraumIdVon(tag) } })
  }

  async function aendern(eingabe: BuchungEingabe) {
    await update.mutateAsync({ buchungId, eingabe })
    toast({ text: 'Änderungen gespeichert.' })
  }

  async function stornieren(begruendung?: string) {
    const gegenbuchung = await storno.mutateAsync({ buchungId, begruendung })
    setStornoOffen(false)
    const quartal = meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(gegenbuchung)))
    toast({ text: `Storniert. Die Gegenbuchung steht im ${quartal?.bezeichnung ?? 'laufenden Quartal'}.` })
    // The button that opened the dialog is gone; the dialog hands the focus back on a timer, so this waits one turn longer.
    fokusDanach(() => window.setTimeout(() => statusHinweis.current?.focus(), 0))
  }

  return (
    <>
      <ZurListe />
      <PageHeader
        title={partner?.name ?? titel}
        lead={
          <span className="inline-flex flex-wrap items-center gap-x-3 gap-y-1">
            <StatusBadge status={buchung.status} />
            <span>
              {buchung.stornoVonId ? 'Storno' : buchung.art} · {buchung.belegnummer} · {formatDate(buchung.belegdatum)}
            </span>
          </span>
        }
        actions={stornierbar ? <Button onClick={() => setStornoOffen(true)}>Stornieren</Button> : undefined}
      />

      <div ref={statusHinweis} tabIndex={-1} className="mt-6 grid gap-2 empty:hidden">
        {gesperrt ? (
          <Notice>
            {buchung.status === 'Gemeldet'
              ? `In der UVA für das ${zeitraum?.bezeichnung ?? 'Quartal'} gemeldet${zeitraum?.gemeldetAm ? ` (am ${formatDate(zeitraum.gemeldetAm)})` : ''}. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno.`
              : 'Mit der Jahreserklärung festgeschrieben. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno.'}
          </Notice>
        ) : null}
        {buchung.stornoVonId ? (
          <Notice>
            Storno zu{' '}
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: buchung.stornoVonId }}>
              {original.data ? `${original.data.belegnummer} vom ${formatDate(original.data.belegdatum)}` : 'der ursprünglichen Buchung'}
            </Link>
            . Ein Storno hebt deren Beträge mit umgekehrtem Vorzeichen auf und lässt sich nicht ändern.
          </Notice>
        ) : null}
        {stornoDazu ? (
          <Notice>
            Storniert durch das{' '}
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: stornoDazu.id }}>
              Storno vom {formatDate(stornoDazu.belegdatum)}
            </Link>
            . Die Buchung bleibt stehen, zählt zusammen mit dem Storno aber nicht mehr.
          </Notice>
        ) : null}
      </div>

      <div className="mt-8">
        <SplitView
          ratio="2:3"
          first={
            buchung.belegId ? (
              beleg.data ? (
                <BelegBereich art="beleg" beleg={beleg.data} fokus={belegFokus} />
              ) : (
                <Loading>Beleg wird geladen …</Loading>
              )
            ) : buchung.stornoVonId ? (
              <p className="text-ink-muted">Ein Storno hat keinen eigenen Beleg; er gehört zur ursprünglichen Buchung.</p>
            ) : (
              <BelegBereich
                art="zuordnen"
                belege={zuPruefen.data}
                onZuordnen={async (belegId) => {
                  await attach.mutateAsync({ buchungId, belegId })
                  toast({ text: 'Beleg zugeordnet.' })
                  // The choice disappears; the document that replaces it takes the focus.
                  setBelegFokus(true)
                }}
              />
            )
          }
          second={
            nurAnsehen ? (
              <BuchungForm readOnly initial={buchung} stammdaten={stammdaten.data} />
            ) : (
              <BuchungForm
                initial={buchung}
                stammdaten={stammdaten.data}
                meldezeitraeume={meldezeitraeume}
                nurWennGeaendert
                submitLabel="Änderungen speichern"
                onSubmit={aendern}
                cancelLabel="Zur Liste"
                onCancel={zurListe}
              />
            )
          }
        />
      </div>

      {stornoOffen ? <StornoDialog titel={titel} onClose={() => setStornoOffen(false)} onStorno={stornieren} /> : null}
    </>
  )
}
