import { useQueries, useQuery } from '@tanstack/react-query'
import { FileText, ListChecks } from 'lucide-react'
import { useEffect, useRef, useState, type Ref } from 'react'
import { errorText } from '../../api/queries.ts'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatEuro } from '../../ui/format.ts'
import { Kbd, useHotkey } from '../../ui/Keyboard.tsx'
import { PageHeader, SplitView, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BuchungForm } from '../buchung/BuchungForm.tsx'
import type { BuchungEntwurf } from '../buchung/werte.ts'
import { jahrVon, summeBuchung } from '../calc.ts'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import { SicherheitBadge } from '../components/StatusBadge.tsx'
import { heute } from '../heute.ts'
import type { Beleg, BuchungEingabe, Meldezeitraum, PrototypStammdaten, Rueckgaengig } from '../model.ts'
import { belegpruefungQuery, meldezeitraeumeQuery, prototypStammdatenQuery, useBookBeleg, useDatenstand, useRejectBeleg, useUndo } from '../queries.ts'
import { prototypRoutes } from '../routes.ts'
import { AllesGeprueft } from './belege/AllesGeprueft.tsx'
import { BelegOriginal } from './belege/BelegOriginal.tsx'
import { NichtOffen } from './belege/NichtOffen.tsx'
import { StapelKopf } from './belege/StapelKopf.tsx'
import { belegName, naechster, startVon, tastenWeiter, tastenZurueck, type Zuletzt } from './belege/stapel.ts'
import { ZuordnenDialog } from './belege/ZuordnenDialog.tsx'

/** The Beleg being booked, laid to a Buchung or discarded, kept on screen with its place until the next one is chosen. */
interface Laufend {
  beleg: Beleg
  nummer: number
  anzahl: number
}

/**
 * The Belegprüfung: uploaded or photographed Belege that are not yet a Buchung wait here, oldest
 * first. The original stands large on the left, the Buchung form pre-filled from the recognition
 * on the right; „Buchen und weiter“ (Mod+Enter) books and brings up the next one, J and K move
 * through the pile without booking. On a phone the original comes first and the fields below.
 * The Beleg shown lives in the address (`?beleg=`), so that reload and back work. What was
 * changed in a form is kept per Beleg until it is booked; „Daten zurücksetzen“ drops it all.
 */
export function BelegpruefungPage() {
  return <Belegpruefung key={useDatenstand() ?? 0} />
}

function Belegpruefung() {
  const mandantId = useMandantId()
  const { beleg: gewaehltId } = prototypRoutes.belege.useSearch()
  const navigate = prototypRoutes.belege.useNavigate()
  const toast = useToast()

  const pruefung = useQuery(belegpruefungQuery(mandantId))
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const book = useBookBeleg(mandantId)
  const reject = useRejectBeleg(mandantId)
  const undo = useUndo(mandantId)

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

  // For the form's early warning about reported periods: this year and the year the Beleg falls into.
  const jahre = [...new Set([jahrVon(heute), ...(aktuell ? [jahrVon(startVon(aktuell).eingabe.belegdatum)] : [])])]
  const meldezeitraeume = useQueries({
    queries: jahre.map((jahr) => meldezeitraeumeQuery(mandantId, jahr)),
    combine: (results) => results.flatMap((result) => result.data ?? []),
  })

  // --- Focus --------------------------------------------------------------------------------------

  // Whichever heading leads the page right now: the Beleg, „Alles geprüft“ or the sentence about a Beleg that does not wait.
  const hauptHeading = useRef<HTMLHeadingElement>(null)
  const originalHeading = useRef<HTMLHeadingElement>(null)
  const angabenHeading = useRef<HTMLHeadingElement>(null)
  // On arrival the heading takes the focus without moving the page; after a change the page also scrolls to it.
  const fokus = useRef<'ankunft' | 'wechsel' | null>('ankunft')
  // What the page shows; when back or forward replaces it, the focus must not be left on nothing.
  const ansicht = pruefung.data === undefined ? 'laden' : nichtOffen ? `nicht-offen-${gewaehltId}` : aktuell ? 'beleg' : 'fertig'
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
  async function weiter(beleg: Beleg, text: string, rueckgaengig: Rueckgaengig, buchungId?: string) {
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
  async function zuruecknehmen(beleg: Beleg, rueckgaengig: Rueckgaengig) {
    try {
      await undo.mutateAsync(rueckgaengig)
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

  async function buchen(beleg: Beleg, eingabe: BuchungEingabe) {
    setLaufend({ beleg, nummer, anzahl })
    let buchungId: string
    try {
      buchungId = (await book.mutateAsync({ belegId: beleg.id, eingabe })).id
    } catch (error) {
      // The form shows the refusal at its fields or above its actions.
      setLaufend(undefined)
      throw error
    }
    await weiter(beleg, `Gebucht: ${partnerName(eingabe)}, ${formatEuro(summeBuchung(eingabe).brutto)}.`, { aktion: 'Gebucht', buchungId }, buchungId)
  }

  async function verwerfen(beleg: Beleg) {
    if (beschaeftigt || !stammdaten.data) return
    const name = belegName(beleg, stammdaten.data)
    setLaufend({ beleg, nummer, anzahl })
    try {
      await weiter(beleg, `Verworfen: ${name}. Er wird nicht gebucht.`, await reject.mutateAsync(beleg.id))
    } catch (error) {
      setLaufend(undefined)
      toast({ text: errorText(error) })
    }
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
      <PrototypeNotice />
      <PageHeader
        title="Belegprüfung"
        lead={
          <>
            {pruefung.data ? (order.length === 1 ? 'Ein Beleg wartet. ' : order.length > 1 ? `${order.length} Belege warten. ` : '') : ''}
            Vergleichen, was erkannt wurde, mit dem Original, bei Bedarf korrigieren und buchen – der nächste Beleg kommt von selbst.
          </>
        }
      />

      {fehler && !geladen ? (
        <Notice kind="error" className="mt-8">
          {errorText(fehler, 'Die Belegprüfung lässt sich gerade nicht laden. Bitte die Seite neu laden.')}
        </Notice>
      ) : !geladen || !stammdaten.data ? (
        <Loading className="mt-8" />
      ) : nichtOffen && gewaehltId ? (
        <NichtOffen belegId={gewaehltId} offen={order.length} headingRef={hauptHeading} onZumStapel={zumStapel} />
      ) : !aktuell ? (
        <AllesGeprueft erledigt={erledigt} headingRef={hauptHeading} />
      ) : (
        <section aria-label="Beleg prüfen" className="mt-8">
          <StapelKopf
            beleg={aktuell}
            name={belegName(aktuell, stammdaten.data)}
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
                    meldezeitraeume={meldezeitraeume}
                    submitLabel={order.length > 1 ? 'Buchen und weiter' : 'Buchen'}
                    headingRef={angabenHeading}
                    entwurf={entwuerfe[aktuell.id]}
                    onEntwurfChange={(entwurf) => setEntwuerfe((alt) => ({ ...alt, [aktuell.id]: entwurf }))}
                    onBuchen={(eingabe) => buchen(aktuell, eingabe)}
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
              stammdaten={stammdaten.data}
              onClose={() => setZuordnen(false)}
              onZugeordnet={(buchung) => {
                const beleg = aktuell
                setLaufend({ beleg, nummer, anzahl })
                setZuordnen(false)
                void weiter(
                  beleg,
                  `Beleg zur Buchung ${buchung.belegnummer} von ${partnerName(buchung)} gelegt.`,
                  { aktion: 'Zugeordnet', buchungId: buchung.id, belegId: beleg.id },
                  buchung.id,
                )
              }}
            />
          ) : null}
        </section>
      )}
    </WidePage>
  )
}

/**
 * The fields of one Beleg: what the marks mean, then the Buchung form pre-filled from the
 * recognition, or as it was left when the Beleg comes up again.
 */
function Angaben({
  beleg,
  aktiv,
  stammdaten,
  meldezeitraeume,
  submitLabel,
  headingRef,
  entwurf,
  onEntwurfChange,
  onBuchen,
}: {
  beleg: Beleg
  aktiv: boolean
  stammdaten: PrototypStammdaten
  meldezeitraeume: readonly Meldezeitraum[]
  submitLabel: string
  headingRef?: Ref<HTMLHeadingElement>
  entwurf?: BuchungEntwurf
  onEntwurfChange: (entwurf: BuchungEntwurf) => void
  onBuchen: (eingabe: BuchungEingabe) => Promise<void>
}) {
  const { eingabe, sicherheit } = startVon(beleg)
  const stufen = new Set(Object.values(sicherheit ?? {}))

  return (
    <div className="grid gap-6">
      <div className="grid gap-3">
        <h3 ref={headingRef} tabIndex={-1} className="scroll-mt-32 text-lg">
          Angaben
        </h3>
        <div className="grid gap-2 rounded-card bg-sunken px-4 py-3 text-[0.9375rem]">
          {beleg.vorschlag ? (
            <p>Vorgeschlagen aus dem, was auf dem Beleg erkannt wurde. Es zählt erst, was gebucht ist.</p>
          ) : (
            <p>Auf diesem Beleg wurde nichts erkannt. Bitte Partner, Belegnummer und Betrag vom Original übernehmen. Es zählt erst, was gebucht ist.</p>
          )}
          {stufen.has('Mittel') ? (
            <p className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
              <SicherheitBadge sicherheit="Mittel" />
              <span className="min-w-0 flex-1 basis-48">Wahrscheinlich richtig gelesen – kurz mit dem Original vergleichen.</span>
            </p>
          ) : null}
          {stufen.has('Niedrig') ? (
            <p className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
              <SicherheitBadge sicherheit="Niedrig" />
              <span className="min-w-0 flex-1 basis-48">Schlecht lesbar – genau vergleichen und bei Bedarf ausbessern.</span>
            </p>
          ) : null}
          {stufen.has('Mittel') || stufen.has('Niedrig') ? (
            <p className="text-ink-muted">Die Markierung verschwindet, sobald das Feld geändert ist. Stimmt der Wert, einfach stehen lassen.</p>
          ) : null}
        </div>
      </div>
      <BuchungForm
        initial={eingabe}
        stammdaten={stammdaten}
        sicherheit={sicherheit}
        meldezeitraeume={meldezeitraeume}
        hotkeys={aktiv}
        submitLabel={submitLabel}
        entwurf={entwurf}
        onEntwurfChange={onEntwurfChange}
        onSubmit={(werte) => onBuchen(werte)}
      />
    </div>
  )
}
