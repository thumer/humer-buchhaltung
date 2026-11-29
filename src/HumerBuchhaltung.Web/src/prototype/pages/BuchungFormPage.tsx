import { useQueries, useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useRef, useState, type ReactNode } from 'react'
import { buchungQuery, istDoppelterBeleg, useCreateBuchung, useDeleteBuchung, useStornoBuchung, useUpdateBuchung, type BuchungView } from '../../api/buchungen.ts'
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
import { ausPrototyp, heuteEcht, useEchteStammdaten, useGemeldeteZeitraeume, zuApiEingabe, zuBuchung, type EchteBuchung } from '../buchung/echteDaten.ts'
import { StornoDialog } from '../buchung/StornoDialog.tsx'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { sicherheitAusErkannt } from '../buchung/werte.ts'
import { belegStatus, eingabeAusVorlage, jahrVon, meldezeitraumIdVon, summeBuchung } from '../calc.ts'
import { EchteDatenHinweis } from '../buchung/EchteDatenHinweis.tsx'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { useLokaleDatei } from '../components/useLokaleDatei.ts'
import { heute } from '../heute.ts'
import type { Beleg, BuchungArt, BuchungEingabe, Eingangsvorgang, Meldezeitraum } from '../model.ts'
import { belegQuery, eingangQuery, meldezeitraeumeQuery, prototypStammdatenQuery, useConfirmEingang, useUndoEingang, vorlagenQuery } from '../queries.ts'
import { prototypRoutes } from '../routes.ts'

/**
 * Entering a Buchung by hand (buchungen/neu: empty, as Einnahme, from a Vorlage, also for a missing
 * period, or from a Beleg) and looking at, changing or cancelling an existing one (buchungen/<ID>).
 * Buchungen are read and written through the server. Vorlagen, Belege and the Eingang still live
 * in the prototype store: a Vorlage or Beleg only fills the form, and a Vorgang of the Eingang is
 * still booked there (NeueBuchungAusEingang) until those packages have their API.
 */
export function BuchungFormPage() {
  const { buchungId } = useParams({ strict: false })
  const search = useSearch({ strict: false })

  return (
    <>
      <EchteDatenHinweis />
      {buchungId ? (
        <BestehendeBuchung key={buchungId} buchungId={buchungId} />
      ) : search.vorgang ? (
        <AusDemEingang key={search.vorgang} vorgangId={search.vorgang} />
      ) : (
        // A new start (another Vorlage or Beleg in the address) begins with a fresh form.
        <NeueBuchung key={[search.vorlage, search.leistungsdatum, search.beleg, search.art].join('|')} />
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

function leereEingabe(art: BuchungArt): BuchungEingabe {
  return { art, partnerId: '', belegnummer: '', belegdatum: heuteEcht(), zahlungsweg: 'Bank', herkunft: 'Manuell', positionen: [] }
}

/** For a pile of receipts: what usually stays the same from one to the next. */
function naechsteEingabe(vorige: BuchungEingabe): BuchungEingabe {
  return { ...leereEingabe(vorige.art), belegdatum: vorige.belegdatum, zahlungsdatum: vorige.zahlungsdatum, zahlungsweg: vorige.zahlungsweg, anlageId: vorige.anlageId }
}

/** What a Beleg already says: the recognised proposal, or at least number and dates. */
function eingabeAusBeleg(beleg: Beleg, art: BuchungArt): BuchungEingabe {
  if (beleg.vorschlag) return { ...beleg.vorschlag, belegId: beleg.id }
  return { ...leereEingabe(art), belegnummer: beleg.nummer, belegdatum: beleg.datum, leistungsdatum: beleg.leistungsdatum, herkunft: beleg.quelle, belegId: beleg.id }
}

/** Into the list, at the year and quarter of the server's Stichtag, with the Buchung marked. */
function useZurListe() {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  return (buchung: Pick<EchteBuchung, 'id' | 'stichtag'>) => {
    void navigate({
      to: '/m/$mandantId/buchungen',
      params: { mandantId },
      search: { jahr: jahrVon(buchung.stichtag), zeitraum: meldezeitraumIdVon(buchung.stichtag), markiert: buchung.id },
    })
  }
}

function Kopf({ lead, eingang }: { lead: ReactNode; eingang?: string }) {
  return (
    <>
      <ZurueckZu eingang={eingang} />
      <PageHeader title="Buchung erfassen" lead={lead} />
    </>
  )
}

const leadNeu = 'Was auf dem Beleg steht. Meist genügt der Bruttobetrag – Netto und Steuer rechnen sich selbst.'

// --- New ----------------------------------------------------------------------------------------

function NeueBuchung({ hinweis }: { hinweis?: ReactNode }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const search = prototypRoutes.buchungNeu.useSearch()
  const navigate = useNavigate()
  const toast = useToast()
  const zurListe = useZurListe()

  const stammdaten = useEchteStammdaten(mandantId, jahr)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrVon(heuteEcht()), jahr])
  const create = useCreateBuchung(mandantId)
  const remove = useDeleteBuchung(mandantId)
  const lokal = useLokaleDatei()

  // Vorlagen and Belege are still the prototype's: they only fill the form.
  const ausEntwurf = search.vorlage !== undefined || search.beleg !== undefined
  const prototyp = useQuery({ ...prototypStammdatenQuery(mandantId), enabled: ausEntwurf })
  const vorlagen = useQuery({ ...vorlagenQuery(mandantId), enabled: search.vorlage !== undefined })
  const eingang = useQuery({ ...eingangQuery(mandantId), enabled: search.beleg !== undefined })
  const beleg = useQuery({ ...belegQuery(mandantId, search.beleg ?? ''), enabled: search.beleg !== undefined, retry: false })

  // After „Speichern und nächste erfassen“ the next form starts from what stays the same.
  const [folge, setFolge] = useState<{ nummer: number; eingabe: BuchungEingabe } | null>(null)
  // The server found the same Beleg booked already; saving again books it anyway.
  const [dublette, setDublette] = useState<{ eingabe: BuchungEingabe; weise: SpeicherWeise } | null>(null)
  const [dublettenFehler, setDublettenFehler] = useState<string | null>(null)
  const [trotzdemLaeuft, setTrotzdemLaeuft] = useState(false)

  const laedt =
    stammdaten.isPending ||
    (ausEntwurf && prototyp.isPending) ||
    (search.vorlage !== undefined && vorlagen.isPending) ||
    (search.beleg !== undefined && (eingang.isPending || beleg.isPending))

  if (laedt) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Loading className="mt-8" />
      </>
    )
  }
  if (stammdaten.ohneRegelwerk) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Notice className="mt-8">Für {jahr} gibt es noch kein Regelwerk mit Steuerschlüsseln. Bitte oben ein anderes Jahr wählen.</Notice>
      </>
    )
  }
  if (!stammdaten.data) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Notice kind="error" className="mt-8">
          {errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }
  const echt = stammdaten.data

  const art = search.art ?? 'Ausgabe'
  const vorlage = search.vorlage ? vorlagen.data?.find((entry) => entry.id === search.vorlage) : undefined
  const belegDaten = beleg.data
  const status = belegDaten && eingang.data ? belegStatus(belegDaten, eingang.data) : undefined
  // A Beleg can be booked from here while it waits in the Belegprüfung.
  const belegFrei = belegDaten !== undefined && status === 'ZuPruefen'
  const uebersetzt = (eingabe: BuchungEingabe) => (prototyp.data ? ausPrototyp(eingabe, prototyp.data, echt) : eingabe)

  const start: BuchungEingabe = folge
    ? folge.eingabe
    : vorlage
      ? uebersetzt(eingabeAusVorlage(vorlage, heuteEcht(), vorlage.erwartetBrutto, search.leistungsdatum))
      : belegDaten && belegFrei
        ? uebersetzt(eingabeAusBeleg(belegDaten, art))
        : leereEingabe(art)
  const sicherheit = belegDaten && belegFrei && !folge ? sicherheitAusErkannt(belegDaten.erkannteFelder, start.positionen.length) : undefined

  const hinweise: ReactNode[] = hinweis ? [hinweis] : []
  if (search.vorlage && !vorlage) hinweise.push('Diese Vorlage gibt es nicht (mehr). Das Formular beginnt leer.')
  if (vorlage && !folge) {
    hinweise.push(
      search.leistungsdatum
        ? `Aus der Vorlage „${vorlage.bezeichnung}“, für die Leistung bis ${formatDate(search.leistungsdatum)}. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen.`
        : `Aus der Vorlage „${vorlage.bezeichnung}“. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen.`,
    )
  }
  if (search.beleg && !belegDaten) hinweise.push('Diesen Beleg gibt es nicht (mehr). Das Formular beginnt leer.')
  if (search.beleg && belegDaten && !belegFrei) {
    hinweise.push(
      status === 'ImEingang' ? (
        <>
          Dieser Beleg wartet schon im Eingang und wird dort bestätigt. <Link to="/m/$mandantId/eingang" params={{ mandantId }}>Zum Eingang</Link>
        </>
      ) : status === 'Gebucht' ? (
        'Dieser Beleg ist im Entwurf schon gebucht. Das Formular beginnt deshalb ohne ihn.'
      ) : (
        'Dieser Beleg ist verworfen. Das Formular beginnt deshalb ohne ihn.'
      ),
    )
  }

  function partnerName(eingabe: BuchungEingabe) {
    return echt.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  async function speichern(eingabe: BuchungEingabe, weise: SpeicherWeise, trotzdemSpeichern = false) {
    let gespeichert: BuchungView
    try {
      gespeichert = await create.mutateAsync(zuApiEingabe(eingabe, { trotzdemSpeichern }))
    } catch (error) {
      setDublette(istDoppelterBeleg(error) ? { eingabe, weise } : null)
      throw error
    }
    setDublette(null)
    lokal.waehlen(null)
    toast({
      text: `${eingabe.art} gespeichert: ${partnerName(eingabe)}, ${formatEuro(summeBuchung(eingabe).brutto)}.`,
      undo: () => void remove.mutateAsync({ id: gespeichert.id, version: gespeichert.version }).catch((error: unknown) => toast({ text: errorText(error) })),
    })

    if (weise === 'weiter') {
      if (search.vorlage || search.beleg) await navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: { art: eingabe.art }, replace: true })
      else setFolge((vorher) => ({ nummer: (vorher?.nummer ?? 0) + 1, eingabe: naechsteEingabe(eingabe) }))
      return
    }
    zurListe(zuBuchung(gespeichert))
  }

  function trotzdemSpeichern() {
    if (!dublette) return
    setTrotzdemLaeuft(true)
    setDublettenFehler(null)
    speichern(dublette.eingabe, dublette.weise, true)
      .catch((error: unknown) => setDublettenFehler(errorText(error, 'Das konnte nicht gespeichert werden. Bitte noch einmal versuchen.')))
      .finally(() => setTrotzdemLaeuft(false))
  }

  const mitBeleg = (belegDaten !== undefined && belegFrei) || lokal.datei !== null
  return (
    <WidePage wide={mitBeleg}>
      <Kopf lead={leadNeu} />
      {hinweise.length > 0 ? (
        <div className="mt-6 grid gap-2">
          {hinweise.map((text, index) => (
            <Notice key={index}>{text}</Notice>
          ))}
        </div>
      ) : null}
      {dublette ? (
        <div className="mt-6 grid gap-3 rounded-card border border-line bg-surface p-4">
          <Notice kind="warning">Beleg „{dublette.eingabe.belegnummer}“ schon gebucht? Ist es wirklich ein anderer Beleg, lässt er sich trotzdem speichern.</Notice>
          {dublettenFehler ? <Notice kind="error">{dublettenFehler}</Notice> : null}
          <div>
            <Button onClick={trotzdemSpeichern} disabled={trotzdemLaeuft}>
              {trotzdemLaeuft ? 'Wird gespeichert …' : 'Trotzdem speichern'}
            </Button>
          </div>
        </div>
      ) : null}
      <div className="mt-8">
        <SplitView
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={
            belegDaten && belegFrei ? (
              <div className="grid gap-3">
                <BelegBereich art="beleg" beleg={belegDaten} />
                <p className="text-sm text-ink-muted">Der Beleg kommt aus der Belegprüfung des Entwurfs; mit der Buchung verbunden wird er erst mit der Belegablage.</p>
              </div>
            ) : (
              <div className="grid gap-3">
                <BelegBereich art="neu" datei={lokal.datei} onDatei={lokal.waehlen} />
                {lokal.datei ? <p className="text-sm text-ink-muted">Die Datei wird hier nur angezeigt und noch nicht gespeichert; das kommt mit der Belegablage.</p> : null}
              </div>
            )
          }
          second={
            <BuchungForm
              key={folge?.nummer ?? 0}
              initial={start}
              stammdaten={echt}
              sicherheit={sicherheit}
              meldezeitraeume={meldezeitraeume}
              istbesteuerung
              autoFocus
              submitLabel="Speichern"
              weiterLabel="Speichern und nächste erfassen"
              onSubmit={(eingabe, weise) => speichern(eingabe, weise)}
              onCancel={() => void navigate({ to: '/m/$mandantId/buchungen', params: { mandantId } })}
            />
          }
        />
      </div>
    </WidePage>
  )
}

// --- From the Eingang (still the prototype's) ---------------------------------------------------------

/** Opens an open Vorgang of the Eingang; one that is booked, rejected or gone starts an empty form with a hint. */
function AusDemEingang({ vorgangId }: { vorgangId: string }) {
  const mandantId = useMandantId()
  const eingang = useQuery(eingangQuery(mandantId))

  if (eingang.isPending) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Loading className="mt-8" />
      </>
    )
  }

  const vorgang = eingang.data?.find((entry) => entry.id === vorgangId)
  if (vorgang?.status === 'Offen') return <NeueBuchungAusEingang vorgang={vorgang} />

  const hinweis = vorgang?.buchungId ? (
    <>
      Dieser Vorgang ist im Entwurf schon gebucht. <Link to="/m/$mandantId/eingang" params={{ mandantId }}>Zum Eingang</Link>
    </>
  ) : vorgang ? (
    'Dieser Vorgang wurde im Eingang abgelehnt. Das Formular beginnt deshalb leer.'
  ) : (
    'Diesen Vorgang gibt es nicht (mehr). Das Formular beginnt leer.'
  )
  return <NeueBuchung hinweis={hinweis} />
}

/** The periods of the prototype store, for the early warning while booking a Vorgang there. */
function usePrototypMeldezeitraeume(mandantId: string, jahre: readonly number[]): Meldezeitraum[] {
  return useQueries({
    queries: [...new Set(jahre)].map((jahr) => meldezeitraeumeQuery(mandantId, jahr)),
    combine: (results) => results.flatMap((result) => result.data ?? []),
  })
}

/**
 * Booking a Vorgang of the Eingang. The Eingang has no server yet, so this still books in the
 * prototype store, with its Stammdaten; the result appears in the Eingang, not in the Buchungsliste.
 */
function NeueBuchungAusEingang({ vorgang }: { vorgang: Eingangsvorgang }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = useNavigate()
  const toast = useToast()
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const beleg = useQuery({ ...belegQuery(mandantId, vorgang.belegId ?? ''), enabled: vorgang.belegId !== undefined, retry: false })
  const meldezeitraeume = usePrototypMeldezeitraeume(mandantId, [jahrVon(heute), jahr])
  const confirm = useConfirmEingang(mandantId)
  const undoEingang = useUndoEingang(mandantId)

  const lead = `„${vorgang.titel}“ aus dem Eingang, mit allen Feldern. Gespeichert ist der Vorgang damit gebucht.`
  if (stammdaten.isPending || (vorgang.belegId !== undefined && beleg.isPending)) {
    return (
      <>
        <Kopf lead={lead} eingang={vorgang.id} />
        <Loading className="mt-8" />
      </>
    )
  }
  if (!stammdaten.data) {
    return (
      <>
        <Kopf lead={lead} eingang={vorgang.id} />
        <Notice kind="error" className="mt-8">
          {errorText(stammdaten.error, 'Die Stammdaten konnten nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const start: BuchungEingabe = { ...vorgang.vorschlag, belegId: vorgang.belegId }
  const sicherheit = beleg.data ? sicherheitAusErkannt(beleg.data.erkannteFelder, start.positionen.length) : undefined

  async function buchen(eingabe: BuchungEingabe) {
    // Saving completes the Vorgang: it is confirmed with what the form holds.
    const rueckgaengig = await confirm.mutateAsync({ vorgangIds: [vorgang.id], geaendert: { [vorgang.id]: eingabe } })
    toast({ text: `„${vorgang.titel}“ ist gebucht.`, undo: () => void undoEingang.mutateAsync(rueckgaengig).catch((error: unknown) => toast({ text: errorText(error) })) })
    await navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })
  }

  return (
    <WidePage wide={beleg.data !== undefined}>
      <Kopf lead={lead} eingang={vorgang.id} />
      <Notice className="mt-6">Der Eingang ist noch ein Entwurf: Was hier gebucht wird, bleibt im Entwurf und erscheint noch nicht in der Buchungsliste.</Notice>
      <div className="mt-8">
        <SplitView
          ratio={beleg.data ? '1:1' : '2:3'}
          first={
            beleg.data ? (
              <BelegBereich art="beleg" beleg={beleg.data} />
            ) : (
              <p className="text-ink-muted">Dieser Vorgang kam ohne Beleg. Kommt er nach, lässt er sich in der Buchung zuordnen.</p>
            )
          }
          second={
            <BuchungForm
              initial={start}
              stammdaten={stammdaten.data}
              sicherheit={sicherheit}
              meldezeitraeume={meldezeitraeume}
              autoFocus
              submitLabel="Buchen"
              onSubmit={buchen}
              onCancel={() => void navigate({ to: '/m/$mandantId/eingang', params: { mandantId }, search: { vorgang: vorgang.id } })}
            />
          }
        />
      </div>
    </WidePage>
  )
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
  // The version of the last save, until the reloaded Buchung brings it.
  const [gespeicherteVersion, setGespeicherteVersion] = useState<number | null>(null)

  const abfrage = useQuery({ ...buchungQuery(mandantId, buchungId), retry: false })
  const buchung = abfrage.data ? zuBuchung(abfrage.data) : undefined
  const jahrDerBuchung = buchung ? jahrVon(buchung.stichtag) : jahr
  const stammdaten = useEchteStammdaten(mandantId, jahrDerBuchung)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrDerBuchung, jahrVon(heuteEcht())])
  const update = useUpdateBuchung(mandantId)
  const storno = useStornoBuchung(mandantId)
  const remove = useDeleteBuchung(mandantId)

  if (abfrage.error instanceof ApiError && abfrage.error.status === 404) return <NotFoundPage />

  if (abfrage.isPending || stammdaten.isPending) {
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
          {errorText(abfrage.error ?? stammdaten.error, 'Die Buchung konnte nicht geladen werden. Bitte die Seite neu laden.')}
        </Notice>
      </>
    )
  }

  const { storniertDurch, original } = buchung
  const gemeldet = meldezeitraeume.find((entry) => entry.bezeichnung === buchung.gemeldetIn)
  const nurAnsehen = buchung.gesperrt || Boolean(buchung.stornoVonId) || Boolean(storniertDurch)
  const stornierbar = !buchung.stornoVonId && !storniertDurch && buchung.status !== 'Vorschlag'
  const titel = buchung.stornoVonId ? `Storno ${buchung.belegnummer}` : `${buchung.art} ${buchung.belegnummer}`
  const version = gespeicherteVersion !== null && gespeicherteVersion > buchung.version ? gespeicherteVersion : buchung.version

  async function aendern(eingabe: BuchungEingabe) {
    const gespeichert = await update.mutateAsync({ id: buchungId, eingabe: zuApiEingabe(eingabe, { version }) })
    setGespeicherteVersion(gespeichert.version)
    toast({ text: 'Änderungen gespeichert.' })
  }

  async function stornieren(begruendung?: string) {
    const gegenbuchung = zuBuchung(await storno.mutateAsync({ id: buchungId, begruendung }))
    setStornoOffen(false)
    const quartal = `${Math.floor((Number(gegenbuchung.stichtag.slice(5, 7)) - 1) / 3) + 1}. Quartal ${jahrVon(gegenbuchung.stichtag)}`
    toast({
      text: `Storniert. Die Gegenbuchung steht im ${quartal}.`,
      undo: () => void remove.mutateAsync({ id: gegenbuchung.id, version: gegenbuchung.version }).catch((error: unknown) => toast({ text: errorText(error) })),
    })
    // The button that opened the dialog is gone; the notice that says what happened takes the focus.
    fokusDanach(() => statusHinweis.current?.focus())
  }

  const sperrText =
    buchung.status === 'Festgeschrieben'
      ? 'Mit der Jahreserklärung festgeschrieben. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno.'
      : `In der UVA für das ${buchung.gemeldetIn ?? 'Quartal'} gemeldet${gemeldet?.gemeldetAm ? ` (am ${formatDate(gemeldet.gemeldetAm)})` : ''}. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno.`

  return (
    <WidePage wide={false}>
      <ZurueckZu />
      <PageHeader
        title={buchung.partnerName || titel}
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
        {buchung.gesperrt ? <Notice>{sperrText}</Notice> : null}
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
        {buchung.stichtagVorlaeufig && !buchung.stornoVonId ? (
          <Notice>Noch nicht bezahlt: In welches Quartal die Buchung fällt, entscheidet erst das Zahlungsdatum.</Notice>
        ) : null}
      </div>

      <div className="mt-8">
        <SplitView
          ratio="2:3"
          first={
            <div className="grid gap-3">
              <h2 className="text-xl">Beleg</h2>
              <p className="text-ink-muted">
                {buchung.belegIds.length > 0
                  ? 'Zu dieser Buchung ist ein Beleg abgelegt. Angezeigt wird er, sobald die Belegablage fertig ist.'
                  : buchung.stornoVonId
                    ? 'Ein Storno hat keinen eigenen Beleg; er gehört zur ursprünglichen Buchung.'
                    : 'Zu dieser Buchung gibt es noch keinen Beleg. Belege zuordnen kommt mit der Belegablage.'}
              </p>
            </div>
          }
          second={
            nurAnsehen ? (
              <BuchungForm readOnly initial={buchung} stammdaten={stammdaten.data} />
            ) : (
              <BuchungForm
                initial={buchung}
                stammdaten={stammdaten.data}
                meldezeitraeume={meldezeitraeume}
                istbesteuerung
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
    </WidePage>
  )
}
