import { useQueries, useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import { useRef, useState, type ReactNode } from 'react'
import { belegeDerBuchungQuery, belegQuery as echterBelegQuery } from '../../api/belege.ts'
import { buchungQuery, useCreateBuchung, useStornoBuchung, useUpdateBuchung } from '../../api/buchungen.ts'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { buchungAusVorlageQuery } from '../../api/vorlagen.ts'
import { NotFoundPage } from '../../app/AppShell.tsx'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { PageHeader, SplitView, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BelegeDerBuchung } from '../buchung/BelegeDerBuchung.tsx'
import { BuchungForm, type SpeicherWeise } from '../buchung/BuchungForm.tsx'
import { EchteDatenHinweis } from '../buchung/EchteDatenHinweis.tsx'
import { eingabeAusVorlage, heuteEcht, useEchteStammdaten, useGemeldeteZeitraeume, zuApiEingabe, zuBuchung, type EchteBuchung } from '../buchung/echteDaten.ts'
import { StornoDialog } from '../buchung/StornoDialog.tsx'
import { useBuchungZuruecknehmen } from '../buchung/useBuchungZuruecknehmen.ts'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { sicherheitAusErkannt } from '../buchung/werte.ts'
import { jahrVon, meldezeitraumIdVon, summeBuchung } from '../calc.ts'
import { BelegPreview } from '../components/BelegPreview.tsx'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { heute } from '../heute.ts'
import type { BuchungArt, BuchungEingabe, Eingangsvorgang, Meldezeitraum } from '../model.ts'
import { belegQuery, eingangQuery, meldezeitraeumeQuery, prototypStammdatenQuery, useConfirmEingang, useUndoEingang } from '../queries.ts'
import { prototypRoutes } from '../routes.ts'

/**
 * Entering a Buchung by hand (buchungen/neu: empty, as Einnahme, from a Vorlage, also for a missing
 * period, or with a Beleg that waits in the Belegprüfung) and looking at, changing or cancelling an
 * existing one (buchungen/<ID>), each with its Belege beside the form. Everything is read and
 * written through the server; only a Vorgang of the Eingang (`?vorgang=`) is still the prototype's
 * and is confirmed in its store, never as a Buchung of the server (NeueBuchungAusEingang).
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
      {/* A Vorgang of the Eingang is confirmed in the prototype, not entered as a Buchung: the title says so too. */}
      <PageHeader title={eingang ? 'Vorgang bestätigen (Entwurf)' : 'Buchung erfassen'} lead={lead} />
    </>
  )
}

const leadNeu = 'Was auf dem Beleg steht. Meist genügt der Bruttobetrag – Netto und Steuer rechnen sich selbst.'

function Laedt({ lead, eingang }: { lead: ReactNode; eingang?: string }) {
  return (
    <>
      <Kopf lead={lead} eingang={eingang} />
      <Loading className="mt-8" />
    </>
  )
}

// --- New ----------------------------------------------------------------------------------------

/**
 * Loads what the new Buchung starts from – the Vorlage prepared by the server, a Beleg named in the
 * address – and says in a calm sentence what became of it.
 */
function NeueBuchung({ hinweis }: { hinweis?: ReactNode }) {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const search = prototypRoutes.buchungNeu.useSearch()

  const vorlage = useQuery({ ...buchungAusVorlageQuery(mandantId, search.vorlage ?? '', search.leistungsdatum), enabled: search.vorlage !== undefined, retry: false })
  const beleg = useQuery({ ...echterBelegQuery(mandantId, search.beleg ?? ''), enabled: search.beleg !== undefined, retry: false })
  // The Steuerschlüssel of the year the Vorlage's amounts were split by; otherwise of the year chosen above.
  const regelJahr = vorlage.data?.jahr ?? jahr
  const stammdaten = useEchteStammdaten(mandantId, regelJahr)

  if (stammdaten.isPending || (search.vorlage !== undefined && vorlage.isPending) || (search.beleg !== undefined && beleg.isPending)) return <Laedt lead={leadNeu} />
  if (stammdaten.ohneRegelwerk) {
    return (
      <>
        <Kopf lead={leadNeu} />
        <Notice className="mt-8">Für {regelJahr} gibt es noch kein Regelwerk mit Steuerschlüsseln. Bitte oben ein anderes Jahr wählen.</Notice>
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

  const hinweise: ReactNode[] = hinweis ? [hinweis] : []
  if (search.vorlage && vorlage.data) {
    const { bezeichnung, buchung, steuerschluesselBekannt } = vorlage.data
    hinweise.push(
      `Aus der Vorlage „${bezeichnung}“${buchung.leistungsdatum ? `, für die Leistung bis ${formatDate(buchung.leistungsdatum)}` : ''}. Betrag und Datum bitte mit dem Beleg vergleichen und die Belegnummer ergänzen; ein anderer Betrag wird beim Tippen neu aufgeteilt.`,
    )
    if (!steuerschluesselBekannt) {
      hinweise.push(`Den Steuerschlüssel der Vorlage gibt es im Regelwerk ${regelJahr} nicht. Bitte einen wählen; der Betrag wird dann aufgeteilt.`)
    }
  } else if (search.vorlage) {
    hinweise.push(
      vorlage.error instanceof ApiError && vorlage.error.status === 404
        ? 'Diese Vorlage gibt es nicht (mehr). Das Formular beginnt leer.'
        : `${errorText(vorlage.error, 'Die Vorlage ließ sich nicht laden.')} Das Formular beginnt leer.`,
    )
  }
  const belegWartet = beleg.data?.zustand === 'Offen'
  if (search.beleg && !beleg.data) hinweise.push('Diesen Beleg gibt es nicht (mehr). Das Formular beginnt ohne ihn.')
  if (beleg.data?.zustand === 'Zugeordnet' && beleg.data.buchungId) {
    hinweise.push(
      <>
        Dieser Beleg gehört schon zu einer Buchung; das Formular beginnt deshalb ohne ihn.{' '}
        <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: beleg.data.buchungId }}>
          Zur Buchung
        </Link>
      </>,
    )
  }
  if (beleg.data?.zustand === 'Verworfen') hinweise.push('Dieser Beleg ist verworfen; das Formular beginnt deshalb ohne ihn. In der Belegprüfung lässt er sich wiederherstellen.')

  const art = search.art ?? 'Ausgabe'
  return (
    <NeueBuchungFormular
      start={vorlage.data ? eingabeAusVorlage(vorlage.data) : leereEingabe(art)}
      ausVorlage={vorlage.data !== undefined}
      startBelege={belegWartet && beleg.data ? [beleg.data.id] : []}
      stammdaten={stammdaten.data}
      regelJahr={regelJahr}
      hinweise={hinweise}
    />
  )
}

function NeueBuchungFormular({
  start,
  ausVorlage,
  startBelege,
  stammdaten,
  regelJahr,
  hinweise,
}: {
  start: BuchungEingabe
  ausVorlage: boolean
  startBelege: string[]
  stammdaten: NonNullable<ReturnType<typeof useEchteStammdaten>['data']>
  regelJahr: number
  hinweise: ReactNode[]
}) {
  const mandantId = useMandantId()
  const search = prototypRoutes.buchungNeu.useSearch()
  const navigate = useNavigate()
  const toast = useToast()
  const zurListe = useZurListe()
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrVon(heuteEcht()), regelJahr])
  const create = useCreateBuchung(mandantId)
  const zuruecknehmen = useBuchungZuruecknehmen(mandantId)

  // After „Speichern und nächste erfassen“ the next form starts from what stays the same, without Belege.
  const [folge, setFolge] = useState<{ nummer: number; eingabe: BuchungEingabe } | null>(null)
  const [belegIds, setBelegIds] = useState<string[]>(startBelege)

  function partnerName(eingabe: BuchungEingabe) {
    return stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  async function speichern(eingabe: BuchungEingabe, weise: SpeicherWeise, { trotzdemSpeichern }: { trotzdemSpeichern: boolean }) {
    const gespeichert = await create.mutateAsync(zuApiEingabe(eingabe, { trotzdemSpeichern, belegIds }))
    const belege = gespeichert.belegIds.length
    toast({
      text: `${eingabe.art} gespeichert: ${partnerName(eingabe)}, ${formatEuro(summeBuchung(zuBuchung(gespeichert)).brutto)}${belege === 1 ? ', mit Beleg' : belege > 1 ? `, mit ${belege} Belegen` : ''}.`,
      undo: () => void zuruecknehmen(gespeichert).catch((error: unknown) => toast({ text: errorText(error) })),
    })

    if (weise === 'weiter') {
      setBelegIds([])
      if (search.vorlage || search.beleg) await navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: { art: eingabe.art }, replace: true })
      else setFolge((vorher) => ({ nummer: (vorher?.nummer ?? 0) + 1, eingabe: naechsteEingabe(eingabe) }))
      return
    }
    zurListe(zuBuchung(gespeichert))
  }

  const mitBeleg = belegIds.length > 0
  return (
    <WidePage wide={mitBeleg}>
      <Kopf lead={leadNeu} />
      {hinweise.length > 0 && !folge ? (
        <div className="mt-6 grid gap-2">
          {hinweise.map((text, index) => (
            <Notice key={index}>{text}</Notice>
          ))}
        </div>
      ) : null}
      <div className="mt-8">
        <SplitView
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={<BelegeDerBuchung key={folge?.nummer ?? 0} art="neu" mandantId={mandantId} belegIds={belegIds} onBelegIdsChange={setBelegIds} />}
          second={
            <BuchungForm
              key={folge?.nummer ?? 0}
              initial={folge ? folge.eingabe : start}
              stammdaten={stammdaten}
              regelwerkJahr={regelJahr}
              betraegeLautBeleg={!ausVorlage || folge !== null}
              meldezeitraeume={meldezeitraeume}
              istbesteuerung
              autoFocus
              dublettenHinweise={{ mandantId }}
              submitLabel="Speichern"
              weiterLabel="Speichern und nächste erfassen"
              onSubmit={speichern}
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

  if (eingang.isPending) return <Laedt lead={leadNeu} />

  const vorgang = eingang.data?.find((entry) => entry.id === vorgangId)
  if (vorgang?.status === 'Offen') return <NeueBuchungAusEingang vorgang={vorgang} />

  const hinweis = vorgang?.buchungId ? (
    <>
      Dieser Vorgang ist im Entwurf des Eingangs schon bestätigt. <Link to="/m/$mandantId/eingang" params={{ mandantId }}>Zum Eingang</Link>
    </>
  ) : vorgang ? (
    'Dieser Vorgang wurde im Eingang abgelehnt. Das Formular beginnt deshalb leer.'
  ) : (
    'Diesen Vorgang gibt es nicht (mehr). Das Formular beginnt leer.'
  )
  return <NeueBuchung hinweis={hinweis} />
}

/** The periods of the prototype store, for the early warning while confirming a Vorgang there. */
function usePrototypMeldezeitraeume(mandantId: string, jahre: readonly number[]): Meldezeitraum[] {
  return useQueries({
    queries: [...new Set(jahre)].map((jahr) => meldezeitraeumeQuery(mandantId, jahr)),
    combine: (results) => results.flatMap((result) => result.data ?? []),
  })
}

/**
 * A Vorgang of the Eingang in the full form. The Eingang has no server yet: saving confirms the
 * Vorgang in the prototype store, with its Stammdaten, and creates no Buchung of the server. The
 * page says so before, on the button and after, so that nobody takes it for a stored Buchung.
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

  const lead = `„${vorgang.titel}“ aus dem Eingang, mit allen Feldern.`
  if (stammdaten.isPending || (vorgang.belegId !== undefined && beleg.isPending)) return <Laedt lead={lead} eingang={vorgang.id} />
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

  async function bestaetigen(eingabe: BuchungEingabe) {
    // Saving completes the Vorgang in the prototype store: it is confirmed with what the form holds.
    const rueckgaengig = await confirm.mutateAsync({ vorgangIds: [vorgang.id], geaendert: { [vorgang.id]: eingabe } })
    toast({
      text: `„${vorgang.titel}“ ist im Entwurf des Eingangs bestätigt. Eine gespeicherte Buchung ist daraus nicht entstanden.`,
      undo: () => void undoEingang.mutateAsync(rueckgaengig).catch((error: unknown) => toast({ text: errorText(error) })),
    })
    await navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })
  }

  return (
    <WidePage wide={beleg.data !== undefined}>
      <Kopf lead={lead} eingang={vorgang.id} />
      <Notice kind="warning" className="mt-6">
        Der Eingang ist noch ein Entwurf mit erfundenen Daten. Was hier bestätigt wird, bleibt im Entwurf: Es wird keine Buchung gespeichert und erscheint nicht in der
        Buchungsliste.
      </Notice>
      <div className="mt-8">
        <SplitView
          ratio={beleg.data ? '1:1' : '2:3'}
          first={
            beleg.data ? (
              <div className="grid gap-3">
                <h2 className="text-xl">Beleg</h2>
                <BelegPreview beleg={beleg.data} />
              </div>
            ) : (
              <p className="text-ink-muted">Dieser Vorgang kam ohne Beleg.</p>
            )
          }
          second={
            <BuchungForm
              initial={start}
              stammdaten={stammdaten.data}
              regelwerkJahr={jahrVon(start.belegdatum)}
              sicherheit={sicherheit}
              meldezeitraeume={meldezeitraeume}
              autoFocus
              submitLabel="Im Entwurf bestätigen"
              onSubmit={bestaetigen}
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
  const belege = useQuery(belegeDerBuchungQuery(mandantId, buchungId))
  const buchung = abfrage.data ? zuBuchung(abfrage.data) : undefined
  const jahrDerBuchung = buchung ? jahrVon(buchung.stichtag) : jahr
  const stammdaten = useEchteStammdaten(mandantId, jahrDerBuchung)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrDerBuchung, jahrVon(heuteEcht())])
  const update = useUpdateBuchung(mandantId)
  const storno = useStornoBuchung(mandantId)
  const zuruecknehmen = useBuchungZuruecknehmen(mandantId)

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
  // A Buchung of a yearly transfer is changed or taken back where it came from; once reported, a Storno corrects it.
  const uebernahme = buchung.jahresuebernahme
  const nurAnsehen = buchung.gesperrt || Boolean(buchung.stornoVonId) || Boolean(storniertDurch) || Boolean(uebernahme)
  const stornierbar = !buchung.stornoVonId && !storniertDurch && buchung.status !== 'Vorschlag' && (!uebernahme || buchung.gesperrt)
  const titel = buchung.stornoVonId ? `Storno ${buchung.belegnummer}` : `${buchung.art} ${buchung.belegnummer}`
  const version = gespeicherteVersion !== null && gespeicherteVersion > buchung.version ? gespeicherteVersion : buchung.version
  const mitBeleg = (belege.data?.length ?? 0) > 0

  async function aendern(eingabe: BuchungEingabe) {
    const gespeichert = await update.mutateAsync({ id: buchungId, eingabe: zuApiEingabe(eingabe, { version }) })
    setGespeicherteVersion(gespeichert.version)
    toast({ text: 'Änderungen gespeichert.' })
  }

  async function stornieren(begruendung?: string) {
    const gegenbuchung = await storno.mutateAsync({ id: buchungId, begruendung })
    setStornoOffen(false)
    const stichtag = gegenbuchung.stichtag
    const quartal = `${Math.floor((Number(stichtag.slice(5, 7)) - 1) / 3) + 1}. Quartal ${jahrVon(stichtag)}`
    toast({
      text: `Storniert. Die Gegenbuchung steht im ${quartal}.`,
      undo: () => void zuruecknehmen(gegenbuchung).catch((error: unknown) => toast({ text: errorText(error) })),
    })
    // The button that opened the dialog is gone; the notice that says what happened takes the focus.
    fokusDanach(() => statusHinweis.current?.focus())
  }

  const sperrText =
    buchung.status === 'Festgeschrieben'
      ? 'Mit der Jahreserklärung festgeschrieben. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno.'
      : `In der UVA für das ${buchung.gemeldetIn ?? 'Quartal'} gemeldet${gemeldet?.gemeldetAm ? ` (am ${formatDate(gemeldet.gemeldetAm)})` : ''}. Deshalb lässt sie sich nicht mehr ändern; Korrekturen laufen als Storno. Belege lassen sich weiter zuordnen.`

  return (
    <WidePage wide={mitBeleg}>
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
        {uebernahme && !buchung.gesperrt ? (
          <Notice>
            Aus {uebernahme.art === 'Fahrtenliste' ? `der Fahrtenliste ${uebernahme.jahr}` : `der Berechnung „Eigenverbrauch ${uebernahme.jahr}“`} übernommen. Deshalb lässt sie sich
            hier nicht ändern;{' '}
            {uebernahme.art === 'Fahrtenliste' ? (
              <Link to="/m/$mandantId/fahrten" params={{ mandantId }} search={{ jahr: uebernahme.jahr }}>
                auf der Seite „Fahrten“
              </Link>
            ) : (
              <Link to="/m/$mandantId/eigenverbrauch" params={{ mandantId }} search={{ jahr: uebernahme.jahr }}>
                auf der Seite „Eigenverbrauch“
              </Link>
            )}{' '}
            lässt sich die Übernahme zurücknehmen, solange die Buchung nicht gemeldet ist.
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
        {buchung.stichtagVorlaeufig && !buchung.stornoVonId ? (
          <Notice>Noch nicht bezahlt: In welches Quartal die Buchung fällt, entscheidet erst das Zahlungsdatum.</Notice>
        ) : null}
      </div>

      <div className="mt-8">
        <SplitView
          ratio={mitBeleg ? '1:1' : '2:3'}
          first={<BelegeDerBuchung art="bestehend" mandantId={mandantId} buchungId={buchungId} storno={Boolean(buchung.stornoVonId)} />}
          second={
            nurAnsehen ? (
              <BuchungForm readOnly initial={buchung} stammdaten={stammdaten.data} />
            ) : (
              <BuchungForm
                initial={buchung}
                stammdaten={stammdaten.data}
                regelwerkJahr={jahrDerBuchung}
                meldezeitraeume={meldezeitraeume}
                istbesteuerung
                nurWennGeaendert
                dublettenHinweise={{ mandantId, ausserBuchungId: buchungId }}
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
