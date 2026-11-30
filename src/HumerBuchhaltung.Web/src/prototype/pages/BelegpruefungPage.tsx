import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Camera, FileText, ListChecks } from 'lucide-react'
import { useEffect, useRef, useState, type Ref } from 'react'
import { belegeQuery, useDiscardBeleg, useRestoreBeleg, useUnlinkBeleg, type Beleg } from '../../api/belege.ts'
import { useCreateBuchung, type BuchungView } from '../../api/buchungen.ts'
import { errorText } from '../../api/queries.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { BelegHochladen } from '../../belege/BelegHochladen.tsx'
import { belegName } from '../../belege/belegTexte.ts'
import { Button, buttonLook, TextButton } from '../../ui/Button.tsx'
import { cx } from '../../ui/cx.ts'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatEuro } from '../../ui/format.ts'
import { Kbd, useHotkey } from '../../ui/Keyboard.tsx'
import { PageHeader, SplitView, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BuchungForm } from '../buchung/BuchungForm.tsx'
import { EchteDatenHinweis } from '../buchung/EchteDatenHinweis.tsx'
import { heuteEcht, useEchteStammdaten, useGemeldeteZeitraeume, zuApiEingabe, zuBuchung, type EchteStammdaten } from '../buchung/echteDaten.ts'
import { useBuchungZuruecknehmen } from '../buchung/useBuchungZuruecknehmen.ts'
import type { BuchungEntwurf } from '../buchung/werte.ts'
import { jahrVon, summeBuchung } from '../calc.ts'
import type { BuchungEingabe, Meldezeitraum } from '../model.ts'
import { prototypRoutes } from '../routes.ts'
import { AllesGeprueft } from './belege/AllesGeprueft.tsx'
import { BelegOriginal } from './belege/BelegOriginal.tsx'
import { NichtOffen } from './belege/NichtOffen.tsx'
import { StapelKopf } from './belege/StapelKopf.tsx'
import { naechster, startVon, tastenWeiter, tastenZurueck, type Zuletzt } from './belege/stapel.ts'
import { ZuordnenDialog } from './belege/ZuordnenDialog.tsx'

/** The Beleg being booked, laid to a Buchung or discarded, kept on screen with its place until the next one is chosen. */
interface Laufend {
  beleg: Beleg
  nummer: number
  anzahl: number
}

/**
 * The Belegprüfung: stored Belege that prove no Buchung yet and are not discarded wait here, oldest
 * first. The original stands large on the left, the Buchung form on the right; „Buchen und weiter“
 * (Mod+Enter) books it with the Beleg and brings up the next one, J and K move through the pile
 * without booking. On a phone the original comes first and the fields below. The Beleg shown lives
 * in the address (`?beleg=`), so that reload and back work. What was typed into the form of a Beleg
 * is kept while moving through the pile, until it is booked. New files are uploaded right here.
 */
export function BelegpruefungPage() {
  return (
    <>
      <EchteDatenHinweis />
      <Belegpruefung />
    </>
  )
}

function Belegpruefung() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const { beleg: gewaehltId } = prototypRoutes.belege.useSearch()
  const navigate = prototypRoutes.belege.useNavigate()
  const toast = useToast()

  const pruefung = useQuery(belegeQuery(mandantId, 'Offen'))
  const stammdaten = useEchteStammdaten(mandantId, jahr)
  const meldezeitraeume = useGemeldeteZeitraeume(mandantId, [jahrVon(heuteEcht()), jahr])
  const create = useCreateBuchung(mandantId)
  const zuruecknehmenBuchung = useBuchungZuruecknehmen(mandantId)
  const unlink = useUnlinkBeleg(mandantId)
  const discard = useDiscardBeleg(mandantId)
  const restore = useRestoreBeleg(mandantId)

  const [laufend, setLaufend] = useState<Laufend>()
  // Done in this visit, so that „2 von 5“ keeps counting while the pile gets smaller.
  const [erledigtIds, setErledigtIds] = useState<readonly string[]>([])
  // What was changed in the form of each Beleg looked at, so that skipping and coming back keeps it.
  const [entwuerfe, setEntwuerfe] = useState<Readonly<Record<string, BuchungEntwurf>>>({})
  const [gross, setGross] = useState(false)
  const [zuletzt, setZuletzt] = useState<Zuletzt | null>(null)
  const [zuordnen, setZuordnen] = useState(false)

  const order = pruefung.data ?? []
  const erledigt = erledigtIds.length
  const imStapel = gewaehltId ? order.find((beleg) => beleg.id === gewaehltId) : order[0]
  const aktuell = imStapel ?? (laufend && laufend.beleg.id === gewaehltId ? laufend.beleg : undefined)
  const index = aktuell ? order.findIndex((beleg) => beleg.id === aktuell.id) : -1
  const nummer = index >= 0 ? erledigt + index + 1 : (laufend?.nummer ?? 1)
  const anzahl = index >= 0 ? erledigt + order.length : (laufend?.anzahl ?? order.length)
  const nichtOffen = gewaehltId !== undefined && aktuell === undefined && !laufend
  const beschaeftigt = laufend !== undefined

  // --- Focus --------------------------------------------------------------------------------------

  // Whichever heading leads the page right now: the Beleg, „Alles geprüft“ or the sentence about a Beleg that does not wait.
  const hauptHeading = useRef<HTMLHeadingElement>(null)
  const originalHeading = useRef<HTMLHeadingElement>(null)
  const angabenHeading = useRef<HTMLHeadingElement>(null)
  // On arrival the heading takes the focus without moving the page; after a change the page also scrolls to it.
  const fokus = useRef<'ankunft' | 'wechsel' | null>('ankunft')
  // What the page shows; when back or forward replaces it, the focus must not be left on nothing.
  const ansicht = pruefung.data === undefined ? 'laden' : nichtOffen ? `nicht-offen-${gewaehltId}` : aktuell ? `beleg-${aktuell.id}` : 'fertig'
  const vorherigeAnsicht = useRef(ansicht)
  const gemountet = useRef(false)

  useEffect(() => {
    gemountet.current = true
    return () => {
      gemountet.current = false
    }
  }, [])

  useEffect(() => {
    if (vorherigeAnsicht.current !== ansicht) {
      vorherigeAnsicht.current = ansicht
      const verloren = document.activeElement === null || document.activeElement === document.body
      if (fokus.current === null && verloren) fokus.current = 'wechsel'
    }
    if (fokus.current === null || beschaeftigt) return
    const ziel = hauptHeading.current
    if (!ziel) return
    const scrollen = fokus.current === 'wechsel'
    fokus.current = null
    ziel.focus({ preventScroll: true })
    if (scrollen) ziel.scrollIntoView({ block: 'start' })
  })

  function zuAbschnitt(heading: HTMLHeadingElement | null) {
    heading?.scrollIntoView({ block: 'start' })
    heading?.focus({ preventScroll: true })
  }

  // --- Moving through the pile --------------------------------------------------------------------

  function blaettern(schritt: 1 | -1) {
    if (!aktuell || beschaeftigt) return
    const ziel = naechster(order, aktuell.id, schritt)
    if (!ziel) return
    fokus.current = 'wechsel'
    void navigate({ search: (previous) => ({ ...previous, beleg: ziel.id }) })
  }

  function zumStapel() {
    fokus.current = 'wechsel'
    void navigate({ search: (previous) => ({ ...previous, beleg: undefined }) })
  }

  function partnerName(eingabe: Pick<BuchungEingabe, 'partnerId'>) {
    return stammdaten.data?.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  /** After booking, laying to a Buchung or discarding: count it, say so with „Rückgängig“, and bring up the next Beleg. */
  async function weiter(beleg: Beleg, text: string, rueckgaengig: () => Promise<unknown>, buchungId?: string) {
    const ziel = naechster(order, beleg.id)
    setErledigtIds((alt) => [...alt, beleg.id])
    setEntwuerfe((alt) => Object.fromEntries(Object.entries(alt).filter(([id]) => id !== beleg.id)))
    setZuletzt({ text, buchungId })
    toast({ text, undo: () => void zuruecknehmen(beleg, rueckgaengig) })
    fokus.current = 'wechsel'
    await navigate({ search: (previous) => ({ ...previous, beleg: ziel?.id }), replace: true })
    setLaufend(undefined)
  }

  /** Takes back what was done to a Beleg: it waits in the pile again and comes up. */
  async function zuruecknehmen(beleg: Beleg, rueckgaengig: () => Promise<unknown>) {
    try {
      await rueckgaengig()
    } catch (error) {
      toast({ text: errorText(error) })
      return
    }
    toast({ text: 'Rückgängig gemacht – der Beleg wartet wieder.' })
    if (!gemountet.current) return
    setErledigtIds((alt) => alt.filter((id) => id !== beleg.id))
    setZuletzt(null)
    fokus.current = 'wechsel'
    await navigate({ search: (previous) => ({ ...previous, beleg: beleg.id }) })
  }

  /** Books the Beleg: the Buchung is saved with it in one step; „Rückgängig“ takes the Beleg off and the Buchung back. */
  async function buchen(beleg: Beleg, eingabe: BuchungEingabe, trotzdemSpeichern: boolean) {
    setLaufend({ beleg, nummer, anzahl })
    let gespeichert: BuchungView
    try {
      gespeichert = await create.mutateAsync(zuApiEingabe(eingabe, { trotzdemSpeichern, belegIds: [beleg.id] }))
    } catch (error) {
      // The form shows the refusal at its fields, at the Belegnummer or above its actions.
      setLaufend(undefined)
      throw error
    }
    const summe = summeBuchung(zuBuchung(gespeichert)).brutto
    await weiter(beleg, `Gebucht: ${partnerName(eingabe)}, ${formatEuro(summe)}.`, () => zuruecknehmenBuchung(gespeichert), gespeichert.id)
  }

  async function verwerfen(beleg: Beleg) {
    if (beschaeftigt) return
    setLaufend({ beleg, nummer, anzahl })
    try {
      await discard.mutateAsync(beleg.id)
    } catch (error) {
      setLaufend(undefined)
      toast({ text: errorText(error) })
      return
    }
    await weiter(beleg, `Verworfen: „${belegName(beleg)}“. Er wird nicht gebucht.`, () => restore.mutateAsync(beleg.id))
  }

  // --- Keys ---------------------------------------------------------------------------------------

  const bereit = aktuell !== undefined && stammdaten.data !== undefined && !zuordnen
  useHotkey(tastenWeiter, () => blaettern(1), { enabled: bereit && order.length > 1 && !beschaeftigt })
  useHotkey(tastenZurueck, () => blaettern(-1), { enabled: bereit && order.length > 1 && !beschaeftigt })

  // --- Page ---------------------------------------------------------------------------------------

  const geladen = pruefung.data !== undefined && stammdaten.data !== undefined
  const fehler = pruefung.error ?? stammdaten.error

  return (
    <WidePage>
      <PageHeader
        title="Belegprüfung"
        lead={
          <>
            {pruefung.data ? (order.length === 1 ? 'Ein Beleg wartet. ' : order.length > 1 ? `${order.length} Belege warten. ` : '') : ''}
            Das Original ansehen, die Angaben eintragen und buchen – der nächste Beleg kommt von selbst.
          </>
        }
      />

      {fehler && !geladen ? (
        <Notice kind="error" className="mt-8">
          {errorText(fehler, 'Die Belegprüfung lässt sich gerade nicht laden. Bitte die Seite neu laden.')}
        </Notice>
      ) : stammdaten.ohneRegelwerk ? (
        <Notice className="mt-8">Für {jahr} gibt es noch kein Regelwerk mit Steuerschlüsseln. Bitte oben ein anderes Jahr wählen.</Notice>
      ) : !geladen || !stammdaten.data ? (
        <Loading className="mt-8" />
      ) : nichtOffen && gewaehltId ? (
        <NichtOffen
          belegId={gewaehltId}
          offen={order.length}
          headingRef={hauptHeading}
          onZumStapel={zumStapel}
          onWiederhergestellt={() => {
            fokus.current = 'wechsel'
          }}
        />
      ) : !aktuell ? (
        <AllesGeprueft erledigt={erledigt} headingRef={hauptHeading} />
      ) : (
        <section aria-label="Beleg prüfen" className="mt-8">
          <StapelKopf
            beleg={aktuell}
            nummer={nummer}
            anzahl={anzahl}
            zuletzt={zuletzt}
            blaettern={order.length > 1}
            beschaeftigt={beschaeftigt}
            headingRef={hauptHeading}
            onBlaettern={blaettern}
          />

          {/* On a phone the original comes first; this bar keeps both parts one tap away. */}
          <nav
            aria-label="Teile des Belegs"
            className="sticky top-14 z-20 -mx-4 mt-5 flex gap-2 border-b border-line bg-canvas px-4 py-2 sm:-mx-6 sm:px-6 lg:hidden [&>button]:flex-1"
          >
            <Button size="sm" variant="ghost" onClick={() => zuAbschnitt(originalHeading.current)}>
              <FileText aria-hidden="true" className="size-4" />
              Original
            </Button>
            <Button size="sm" variant="ghost" onClick={() => zuAbschnitt(angabenHeading.current)}>
              <ListChecks aria-hidden="true" className="size-4" />
              Angaben
            </Button>
          </nav>

          <div className="mt-5 lg:mt-8">
            <SplitView
              ratio="1:1"
              first={<BelegOriginal beleg={aktuell} gross={gross} onGrossChange={setGross} headingRef={originalHeading} />}
              second={
                <div className="grid gap-6">
                  <Angaben
                    key={aktuell.id}
                    beleg={aktuell}
                    aktiv={!zuordnen}
                    stammdaten={stammdaten.data}
                    regelwerkJahr={jahr}
                    meldezeitraeume={meldezeitraeume}
                    submitLabel={order.length > 1 ? 'Buchen und weiter' : 'Buchen'}
                    headingRef={angabenHeading}
                    entwurf={entwuerfe[aktuell.id]}
                    onEntwurfChange={(entwurf) => setEntwuerfe((alt) => ({ ...alt, [aktuell.id]: entwurf }))}
                    onBuchen={(eingabe, trotzdemSpeichern) => buchen(aktuell, eingabe, trotzdemSpeichern)}
                  />

                  <div className="grid gap-2 border-t border-line pt-5 text-ink-muted">
                    <h3 className="text-base text-ink">Kein Beleg zum Buchen?</h3>
                    <p>
                      Gehört er zu einer Buchung, die schon ohne Beleg erfasst ist, etwa weil die Rechnung später kam:{' '}
                      <TextButton disabled={beschaeftigt} onClick={() => setZuordnen(true)}>
                        zu dieser Buchung legen
                      </TextButton>
                      .
                    </p>
                    <p>
                      Privat, doppelt oder gar nicht von diesem Betrieb?{' '}
                      <TextButton disabled={beschaeftigt} onClick={() => void verwerfen(aktuell)}>
                        Kein Beleg für diese Firma – verwerfen
                      </TextButton>
                      . Er wird nicht gebucht; gleich danach lässt sich das rückgängig machen.
                    </p>
                  </div>
                </div>
              }
            />
          </div>

          {/* Mod+Enter stands in the form's own legend. */}
          {order.length > 1 ? (
            <p className="mt-8 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm text-ink-muted pointer-coarse:hidden" aria-hidden="true">
              <span className="inline-flex items-center gap-2">
                <Kbd combo="j" /> nächster Beleg
              </span>
              <span className="inline-flex items-center gap-2">
                <Kbd combo="k" /> vorheriger
              </span>
              <span className="inline-flex items-center gap-2">
                in einem Feld mit <Kbd combo="Alt" />
              </span>
            </p>
          ) : null}

          {zuordnen ? (
            <ZuordnenDialog
              beleg={aktuell}
              jahr={jahr}
              onClose={() => setZuordnen(false)}
              onZugeordnet={(buchung) => {
                const beleg = aktuell
                setLaufend({ beleg, nummer, anzahl })
                setZuordnen(false)
                void weiter(beleg, `Beleg zur Buchung ${buchung.belegnummer} von ${buchung.partnerName} gelegt.`, () => unlink.mutateAsync(beleg.id), buchung.id)
              }}
            />
          ) : null}
        </section>
      )}

      {geladen ? <NeueBelege mandantId={mandantId} /> : null}
    </WidePage>
  )
}

/** Uploading right here: new files join the end of the pile. On a phone the way to „Beleg aufnehmen“ comes first. */
function NeueBelege({ mandantId }: { mandantId: string }) {
  return (
    <section aria-labelledby="neue-belege" className="mt-12 grid gap-4 border-t border-line pt-8">
      <div className="grid gap-1">
        <h2 id="neue-belege" className="text-xl">
          Neue Belege
        </h2>
        <p className="text-ink-muted">Was hier hochgeladen wird, kommt hinten in den Stapel.</p>
      </div>
      <p className="hidden pointer-coarse:block">
        <Link to="/m/$mandantId/beleg-aufnehmen" params={{ mandantId }} className={cx(buttonLook(), 'max-sm:w-full')}>
          <Camera aria-hidden="true" className="size-5" />
          Beleg aufnehmen
        </Link>
      </p>
      <BelegHochladen mandantId={mandantId} />
    </section>
  )
}

/**
 * The fields of one Beleg: one calm sentence that nothing is recognised yet, then the Buchung form –
 * empty apart from sensible defaults, or as it was left when the Beleg comes up again.
 */
function Angaben({
  beleg,
  aktiv,
  stammdaten,
  regelwerkJahr,
  meldezeitraeume,
  submitLabel,
  headingRef,
  entwurf,
  onEntwurfChange,
  onBuchen,
}: {
  beleg: Beleg
  aktiv: boolean
  stammdaten: NonNullable<EchteStammdaten['data']>
  regelwerkJahr: number
  meldezeitraeume: readonly Meldezeitraum[]
  submitLabel: string
  headingRef?: Ref<HTMLHeadingElement>
  entwurf?: BuchungEntwurf
  onEntwurfChange: (entwurf: BuchungEntwurf) => void
  onBuchen: (eingabe: BuchungEingabe, trotzdemSpeichern: boolean) => Promise<void>
}) {
  const mandantId = useMandantId()
  return (
    <div className="grid gap-6">
      <div className="grid gap-3">
        <h3 ref={headingRef} tabIndex={-1} className="scroll-mt-32 text-lg">
          Angaben
        </h3>
        <p className="rounded-card bg-sunken px-4 py-3 text-[0.9375rem]">
          Erkannt wird auf dem Beleg noch nichts: Partner, Belegnummer, Datum und Betrag bitte vom Original übernehmen. Es zählt erst, was gebucht ist.
        </p>
      </div>
      <BuchungForm
        initial={startVon(beleg)}
        stammdaten={stammdaten}
        regelwerkJahr={regelwerkJahr}
        meldezeitraeume={meldezeitraeume}
        istbesteuerung
        hotkeys={aktiv}
        dublettenHinweise={{ mandantId }}
        submitLabel={submitLabel}
        entwurf={entwurf}
        onEntwurfChange={onEntwurfChange}
        onSubmit={(eingabe, _weise, { trotzdemSpeichern }) => onBuchen(eingabe, trotzdemSpeichern)}
      />
    </div>
  )
}
