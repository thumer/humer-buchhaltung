import { useQueries, useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useRef, useState, type ReactNode } from 'react'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { NotFoundPage } from '../../app/AppShell.tsx'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { PageHeader, SplitView, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BelegBereich } from '../buchung/BelegBereich.tsx'
import { BuchungForm, type SpeicherWeise } from '../buchung/BuchungForm.tsx'
import { StornoDialog } from '../buchung/StornoDialog.tsx'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { sicherheitAusErkannt } from '../buchung/werte.ts'
import { belegStatus, eingabeAusVorlage, jahrVon, meldezeitraumIdVon, stichtag, summeBuchung } from '../calc.ts'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { useLokaleDatei } from '../components/useLokaleDatei.ts'
import { heute } from '../heute.ts'
import type { Beleg, Buchung, BuchungArt, BuchungEingabe, Meldezeitraum } from '../model.ts'
import {
  belegpruefungQuery,
  belegQuery,
  buchungQuery,
  eingangQuery,
  meldezeitraeumeQuery,
  prototypStammdatenQuery,
  useAttachBeleg,
  useConfirmEingang,
  useCreateBuchung,
  useStornoBuchung,
  useUndo,
  useUndoEingang,
  useUpdateBuchung,
  vorlagenQuery,
} from '../queries.ts'
import { prototypRoutes } from '../routes.ts'

/**
 * Entering a Buchung by hand (buchungen/neu: from a Vorlage, also for a missing period, from a
 * Beleg, from a Vorgang of the Eingang, or as Einnahme) and looking at or changing an existing
 * one (buchungen/<ID>). The form is BuchungForm; this page adds the document beside it, the way
 * in and out, and the Storno.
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
        // A new start (another Vorlage, Beleg or Vorgang in the address) begins with a fresh form.
        <NeueBuchung key={[search.vorlage, search.leistungsdatum, search.beleg, search.vorgang, search.art].join('|')} />
      )}
    </>
  )
}

function ZurueckZu({ eingang }: { eingang?: string }) {
  const mandantId = useMandantId()
  const klassen = '-ml-1 inline-flex min-h-11 items-center gap-1 rounded-control pr-2 no-underline hover:underline'
  return (
    <p className="no-print mb-3">
      {eingang ? (
        <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: eingang }} className={klassen}>
          <ChevronLeft aria-hidden="true" className="size-5" />
          Eingang
        </Link>
      ) : (
        <Link to="/m/$mandantId/buchungen" params={{ mandantId }} className={klassen}>
          <ChevronLeft aria-hidden="true" className="size-5" />
          Buchungen
        </Link>
      )}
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

/** Into the list, at the quarter the Buchung belongs to, with the Buchung marked. */
function useZurListe() {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  return (buchung: Pick<Buchung, 'id' | 'belegdatum' | 'leistungsdatum'>) => {
    const tag = stichtag(buchung)
    void navigate({ to: '/m/$mandantId/buchungen', params: { mandantId }, search: { jahr: jahrVon(tag), zeitraum: meldezeitraumIdVon(tag), markiert: buchung.id } })
  }
}

// --- New ----------------------------------------------------------------------------------------

function NeueBuchung() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const search = prototypRoutes.buchungNeu.useSearch()
  const navigate = useNavigate()
  const toast = useToast()
  const zurListe = useZurListe()

  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const vorlagen = useQuery({ ...vorlagenQuery(mandantId), enabled: search.vorlage !== undefined })
  const eingang = useQuery({ ...eingangQuery(mandantId), enabled: search.beleg !== undefined || search.vorgang !== undefined })
  const vorgang = search.vorgang ? eingang.data?.find((entry) => entry.id === search.vorgang) : undefined
  const offenerVorgang = vorgang?.status === 'Offen' ? vorgang : undefined
  const belegId = search.beleg ?? offenerVorgang?.belegId
  const beleg = useQuery({ ...belegQuery(mandantId, belegId ?? ''), enabled: belegId !== undefined, retry: false })
  const meldezeitraeume = useMeldezeitraeume(mandantId, [jahrVon(heute), jahr])
  const create = useCreateBuchung(mandantId)
  const confirm = useConfirmEingang(mandantId)
  const undo = useUndo(mandantId)
  const undoEingang = useUndoEingang(mandantId)
  const lokal = useLokaleDatei()

  // After „Speichern und nächste erfassen“ the next form starts from what stays the same.
  const [folge, setFolge] = useState<{ nummer: number; eingabe: BuchungEingabe } | null>(null)

  const laedt =
    stammdaten.isPending ||
    (search.vorlage !== undefined && vorlagen.isPending) ||
    ((search.beleg !== undefined || search.vorgang !== undefined) && eingang.isPending) ||
    (belegId !== undefined && beleg.isPending)

  const kopf = (
    <>
      <ZurueckZu eingang={offenerVorgang?.id} />
      <PageHeader
        title="Buchung erfassen"
        lead={
          offenerVorgang
            ? `„${offenerVorgang.titel}“ aus dem Eingang, mit allen Feldern. Gespeichert ist der Vorgang damit gebucht.`
            : 'Was auf dem Beleg steht. Meist genügt der Bruttobetrag – Netto und Steuer rechnen sich selbst.'
        }
      />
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
  // A Beleg can be booked from here while it waits in the Belegprüfung, or with the Vorgang that carries it.
  const belegFrei = belegDaten !== undefined && (offenerVorgang !== undefined || status === 'ZuPruefen')

  const start: BuchungEingabe = folge
    ? folge.eingabe
    : offenerVorgang
      ? { ...offenerVorgang.vorschlag, belegId: offenerVorgang.belegId }
      : vorlage
        ? eingabeAusVorlage(vorlage, heute, vorlage.erwartetBrutto, search.leistungsdatum)
        : belegDaten && belegFrei
          ? eingabeAusBeleg(belegDaten, art)
          : leereEingabe(art)
  const sicherheit = belegDaten && belegFrei && !folge ? sicherheitAusErkannt(belegDaten.erkannteFelder, start.positionen.length) : undefined

  const hinweise: ReactNode[] = []
  if (search.vorlage && !vorlage) hinweise.push('Diese Vorlage gibt es nicht (mehr). Das Formular beginnt leer.')
  if (vorlage && !folge) {
    hinweise.push(
      search.leistungsdatum
        ? `Aus der Vorlage „${vorlage.bezeichnung}“, für die Leistung bis ${formatDate(search.leistungsdatum)}. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen.`
        : `Aus der Vorlage „${vorlage.bezeichnung}“. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen.`,
    )
  }
  if (search.vorgang && !offenerVorgang) {
    hinweise.push(
      vorgang?.buchungId ? (
        <>
          Dieser Vorgang ist schon gebucht.{' '}
          <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: vorgang.buchungId }}>
            Zur Buchung
          </Link>
        </>
      ) : vorgang ? (
        'Dieser Vorgang wurde im Eingang abgelehnt. Das Formular beginnt deshalb leer.'
      ) : (
        'Diesen Vorgang gibt es nicht (mehr). Das Formular beginnt leer.'
      ),
    )
  }
  if (search.beleg && !belegDaten) hinweise.push('Diesen Beleg gibt es nicht (mehr). Das Formular beginnt leer.')
  if (search.beleg && belegDaten && !belegFrei) {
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
        'Dieser Beleg ist verworfen. Das Formular beginnt deshalb ohne ihn.'
      ),
    )
  }

  function partnerName(eingabe: BuchungEingabe) {
    return stammdaten.data?.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  async function speichern(eingabe: BuchungEingabe, weise: SpeicherWeise) {
    const text = `${eingabe.art} gespeichert: ${partnerName(eingabe)}, ${formatEuro(summeBuchung(eingabe).brutto)}.`

    if (offenerVorgang) {
      // Saving completes the Vorgang: it is confirmed with what the form holds.
      const rueckgaengig = await confirm.mutateAsync({ vorgangIds: [offenerVorgang.id], geaendert: { [offenerVorgang.id]: eingabe } })
      toast({ text: `„${offenerVorgang.titel}“ ist gebucht.`, undo: () => void undoEingang.mutateAsync(rueckgaengig).catch((error: unknown) => toast({ text: errorText(error) })) })
      await navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })
      return
    }

    // A file chosen here becomes the Beleg of the Buchung; from then on that Beleg shows it.
    const datei = belegDaten ? null : lokal.abgeben()
    let buchung: Buchung
    try {
      buchung = await create.mutateAsync({ eingabe, datei: datei ?? undefined })
    } catch (error) {
      lokal.zuruecknehmen()
      throw error
    }
    lokal.waehlen(null)
    toast({ text, undo: () => void undo.mutateAsync({ aktion: 'Gebucht', buchungId: buchung.id }).catch((error: unknown) => toast({ text: errorText(error) })) })

    if (weise === 'weiter') {
      if (search.vorlage || search.beleg) await navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: { art: eingabe.art }, replace: true })
      else setFolge((vorher) => ({ nummer: (vorher?.nummer ?? 0) + 1, eingabe: naechsteEingabe(eingabe) }))
      return
    }
    zurListe(buchung)
  }

  const mitBeleg = belegDaten !== undefined || lokal.datei !== null
  const inhalt = (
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
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={
            belegDaten && belegFrei ? (
              <BelegBereich art="beleg" beleg={belegDaten} />
            ) : offenerVorgang ? (
              <p className="text-ink-muted">Dieser Vorgang kam ohne Beleg. Kommt er nach, lässt er sich in der Buchung zuordnen.</p>
            ) : (
              <BelegBereich art="neu" datei={lokal.datei} onDatei={lokal.waehlen} />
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
              submitLabel={offenerVorgang ? 'Buchen' : 'Speichern'}
              weiterLabel={offenerVorgang ? undefined : 'Speichern und nächste erfassen'}
              onSubmit={speichern}
              onCancel={() =>
                void (offenerVorgang
                  ? navigate({ to: '/m/$mandantId/eingang', params: { mandantId }, search: { vorgang: offenerVorgang.id } })
                  : navigate({ to: '/m/$mandantId/buchungen', params: { mandantId } }))
              }
            />
          }
        />
      </div>
    </>
  )
  return <WidePage wide={mitBeleg}>{inhalt}</WidePage>
}

// --- Existing -----------------------------------------------------------------------------------

function BestehendeBuchung({ buchungId }: { buchungId: string }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const toast = useToast()
  const fokusDanach = useFokusDanach()
  const zurListe = useZurListe()
  const statusHinweis = useRef<HTMLDivElement>(null)
  const [stornoOffen, setStornoOffen] = useState(false)
  const [belegFokus, setBelegFokus] = useState(false)

  const buchungAbfrage = useQuery({ ...buchungQuery(mandantId, buchungId), retry: false })
  const buchung = buchungAbfrage.data
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const jahrDerBuchung = buchung ? jahrVon(stichtag(buchung)) : jahr
  const meldezeitraeume = useMeldezeitraeume(mandantId, [jahrDerBuchung, jahrVon(heute)])
  const beleg = useQuery({ ...belegQuery(mandantId, buchung?.belegId ?? ''), enabled: Boolean(buchung?.belegId) })
  const zuPruefen = useQuery({ ...belegpruefungQuery(mandantId), enabled: buchung !== undefined && !buchung.belegId })
  const update = useUpdateBuchung(mandantId)
  const storno = useStornoBuchung(mandantId)
  const attach = useAttachBeleg(mandantId)
  const undo = useUndo(mandantId)

  if (buchungAbfrage.error instanceof ApiError && buchungAbfrage.error.status === 404) return <NotFoundPage />

  if (buchungAbfrage.isPending || stammdaten.isPending) {
    return (
      <>
        <ZurueckZu />
        <PageHeader title="Buchung" />
        <Loading className="mt-8" />
      </>
    )
  }
  if (!buchung || !stammdaten.data) {
    return (
      <>
        <ZurueckZu />
        <PageHeader title="Buchung" />
        <Notice kind="error" className="mt-8">
          {errorText(buchungAbfrage.error ?? stammdaten.error, 'Die Buchung konnte nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const partner = stammdaten.data.partner.find((entry) => entry.id === buchung.partnerId)
  const { storniertDurch, original } = buchung
  const zeitraum = meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(buchung)))
  const gesperrt = buchung.status === 'Gemeldet' || buchung.status === 'Festgeschrieben'
  const nurAnsehen = gesperrt || Boolean(buchung.stornoVonId) || Boolean(storniertDurch)
  const stornierbar = !buchung.stornoVonId && !storniertDurch
  const titel = buchung.stornoVonId ? `Storno ${buchung.belegnummer}` : `${buchung.art} ${buchung.belegnummer}`

  async function aendern(eingabe: BuchungEingabe) {
    await update.mutateAsync({ buchungId, eingabe })
    toast({ text: 'Änderungen gespeichert.' })
  }

  async function stornieren(begruendung?: string) {
    const gegenbuchung = await storno.mutateAsync({ buchungId, begruendung })
    setStornoOffen(false)
    const quartal = meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(gegenbuchung)))
    toast({ text: `Storniert. Die Gegenbuchung steht im ${quartal?.bezeichnung ?? 'laufenden Quartal'}.` })
    // The button that opened the dialog is gone; the notice that says what happened takes the focus.
    fokusDanach(() => statusHinweis.current?.focus())
  }

  async function zuordnen(belegId: string) {
    await attach.mutateAsync({ buchungId, belegId })
    toast({
      text: 'Beleg zugeordnet.',
      undo: () => void undo.mutateAsync({ aktion: 'Zugeordnet', buchungId, belegId }).catch((error: unknown) => toast({ text: errorText(error) })),
    })
    // The choice disappears; the document that replaces it takes the focus.
    setBelegFokus(true)
  }

  const inhalt = (
    <>
      <ZurueckZu />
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
        {original ? (
          <Notice>
            Storno zu{' '}
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: original.id }}>
              {original.belegnummer} vom {formatDate(original.datum)}
            </Link>
            . Ein Storno hebt deren Beträge mit umgekehrtem Vorzeichen auf und lässt sich nicht ändern.
          </Notice>
        ) : null}
        {storniertDurch ? (
          <Notice>
            Storniert durch das{' '}
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: storniertDurch.id }}>
              Storno vom {formatDate(storniertDurch.datum)}
            </Link>
            . Die Buchung bleibt stehen, zählt zusammen mit dem Storno aber nicht mehr.
          </Notice>
        ) : null}
      </div>

      <div className="mt-8">
        <SplitView
          ratio={buchung.belegId ? '1:1' : '2:3'}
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
              <BelegBereich art="zuordnen" belege={zuPruefen.data} onZuordnen={zuordnen} />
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
                onCancel={() => zurListe(buchung)}
              />
            )
          }
        />
      </div>

      {stornoOffen ? <StornoDialog titel={titel} onClose={() => setStornoOffen(false)} onStorno={stornieren} /> : null}
    </>
  )
  return <WidePage wide={Boolean(buchung.belegId)}>{inhalt}</WidePage>
}
