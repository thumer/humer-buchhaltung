import { useQueries, useQuery } from '@tanstack/react-query'
import { FileText, ListChecks } from 'lucide-react'
import { useEffect, useRef, useState, type Ref } from 'react'
import { errorText } from '../../api/queries.ts'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatEuro } from '../../ui/format.ts'
import { Kbd, useHotkey } from '../../ui/Keyboard.tsx'
import { PageHeader, SplitView } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BuchungForm } from '../buchung/BuchungForm.tsx'
import { summe } from '../buchung/werte.ts'
import { jahrVon } from '../calc.ts'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import { SicherheitBadge } from '../components/StatusBadge.tsx'
import { heute } from '../fixtures.ts'
import type { Beleg, BuchungEingabe, Meldezeitraum, PrototypStammdaten } from '../model.ts'
import { belegpruefungQuery, meldezeitraeumeQuery, prototypStammdatenQuery, useBookBeleg } from '../queries.ts'
import { prototypRoutes } from '../routes.ts'
import { AllesGeprueft } from './belege/AllesGeprueft.tsx'
import { BelegOriginal } from './belege/BelegOriginal.tsx'
import { NichtOffen } from './belege/NichtOffen.tsx'
import { StapelKopf } from './belege/StapelKopf.tsx'
import { belegName, naechster, startVon, tastenWeiter, tastenZurueck, type Zuletzt } from './belege/stapel.ts'
import { ZuordnenDialog } from './belege/ZuordnenDialog.tsx'

/** The Beleg being booked or attached, kept on screen with its place until the next one is chosen. */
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
 * The Beleg shown lives in the address (`?beleg=`), so that reload and back work.
 */
export function BelegpruefungPage() {
  const mandantId = useMandantId()
  const { beleg: gewaehltId } = prototypRoutes.belege.useSearch()
  const navigate = prototypRoutes.belege.useNavigate()
  const toast = useToast()

  const pruefung = useQuery(belegpruefungQuery(mandantId))
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const book = useBookBeleg(mandantId)

  const [laufend, setLaufend] = useState<Laufend>()
  // Done in this visit, so that „2 von 5“ keeps counting while the pile gets smaller.
  const [erledigtIds, setErledigtIds] = useState<readonly string[]>([])
  // Belege looked at before: their forms stay (hidden), so corrections survive skipping and coming back.
  const [besucht, setBesucht] = useState<readonly string[]>([])
  // Part of every form's key: a new round (after the data were reset) starts every form afresh.
  const [runde, setRunde] = useState(0)
  const [gross, setGross] = useState(false)
  const [zuletzt, setZuletzt] = useState<Zuletzt | null>(null)
  const [zuordnen, setZuordnen] = useState(false)

  const order = pruefung.data ?? []
  // A Beleg done in this visit waits again: the data were reset. The visit starts over.
  if (erledigtIds.some((id) => order.some((beleg) => beleg.id === id))) {
    setErledigtIds([])
    setBesucht([])
    setZuletzt(null)
    setRunde((alt) => alt + 1)
  }
  const erledigt = erledigtIds.length
  const imStapel = gewaehltId ? order.find((beleg) => beleg.id === gewaehltId) : order[0]
  const aktuell = imStapel ?? (laufend && laufend.beleg.id === gewaehltId ? laufend.beleg : undefined)
  const index = aktuell ? order.findIndex((beleg) => beleg.id === aktuell.id) : -1
  const nummer = index >= 0 ? erledigt + index + 1 : (laufend?.nummer ?? 1)
  const anzahl = index >= 0 ? erledigt + order.length : (laufend?.anzahl ?? order.length)
  const nichtOffen = gewaehltId !== undefined && aktuell === undefined && !laufend
  const beschaeftigt = laufend !== undefined

  // The forms on the page: the current one and those looked at before that still wait.
  const formBelege = [...new Set([...besucht, ...(aktuell ? [aktuell.id] : [])])].flatMap((id) => {
    const beleg = order.find((entry) => entry.id === id) ?? (laufend?.beleg.id === id ? laufend.beleg : undefined)
    return beleg ? [beleg] : []
  })
  // For the form's early warning about reported periods: this year and every year a Beleg on the page falls into.
  const jahre = [...new Set([jahrVon(heute), ...formBelege.map((beleg) => jahrVon(startVon(beleg).eingabe.belegdatum))])]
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
    // One turn later: a closing dialog hands the focus back on a timer of its own.
    window.setTimeout(() => {
      ziel.focus({ preventScroll: true })
      if (scrollen) ziel.scrollIntoView({ block: 'start' })
    }, 0)
  })

  function zuAbschnitt(heading: HTMLHeadingElement | null) {
    heading?.scrollIntoView({ block: 'start' })
    heading?.focus({ preventScroll: true })
  }

  // --- Moving through the pile --------------------------------------------------------------------

  function merkeBesucht(id: string | undefined) {
    if (id) setBesucht((alt) => (alt.includes(id) ? alt : [...alt, id]))
  }

  function blaettern(schritt: 1 | -1) {
    if (!aktuell || beschaeftigt) return
    const ziel = naechster(order, aktuell.id, schritt)
    if (!ziel) return
    merkeBesucht(aktuell.id)
    fokus.current = 'wechsel'
    void navigate({ search: (previous) => ({ ...previous, beleg: ziel.id }) })
  }

  function zumStapel() {
    fokus.current = 'wechsel'
    void navigate({ search: (previous) => ({ ...previous, beleg: undefined }) })
  }

  /** After booking or attaching: count it, say so, and bring up the next Beleg in its place. */
  async function weiter(beleg: Beleg, ziel: Beleg | undefined, text: string, buchungId: string) {
    setErledigtIds((alt) => [...alt, beleg.id])
    setBesucht((alt) => alt.filter((id) => id !== beleg.id))
    setZuletzt({ text, buchungId })
    toast({ text })
    fokus.current = 'wechsel'
    await navigate({ search: (previous) => ({ ...previous, beleg: ziel?.id }), replace: true })
    setLaufend(undefined)
  }

  function partnerName(eingabe: Pick<BuchungEingabe, 'partnerId'>) {
    return stammdaten.data?.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  async function buchen(beleg: Beleg, eingabe: BuchungEingabe) {
    const ziel = naechster(order, beleg.id)
    setLaufend({ beleg, nummer, anzahl })
    let buchungId: string
    try {
      buchungId = (await book.mutateAsync({ belegId: beleg.id, eingabe })).id
    } catch (error) {
      // The form shows the refusal at its fields or above its actions.
      setLaufend(undefined)
      throw error
    }
    await weiter(beleg, ziel, `Gebucht: ${partnerName(eingabe)}, ${formatEuro(summe(eingabe.positionen).brutto)}.`, buchungId)
  }

  // --- Keys ---------------------------------------------------------------------------------------

  const bereit = aktuell !== undefined && stammdaten.data !== undefined && !zuordnen
  useHotkey(tastenWeiter, () => blaettern(1), { enabled: bereit && order.length > 1 && !beschaeftigt })
  useHotkey(tastenZurueck, () => blaettern(-1), { enabled: bereit && order.length > 1 && !beschaeftigt })

  // --- Page ---------------------------------------------------------------------------------------

  const geladen = pruefung.data !== undefined && stammdaten.data !== undefined
  const fehler = pruefung.error ?? stammdaten.error

  return (
    <>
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
                  {formBelege.map((beleg) => (
                    <div key={`${runde}-${beleg.id}`} hidden={beleg.id !== aktuell.id}>
                      <Angaben
                        beleg={beleg}
                        aktiv={beleg.id === aktuell.id && !zuordnen}
                        stammdaten={stammdaten.data}
                        meldezeitraeume={meldezeitraeume}
                        submitLabel={order.length > 1 ? 'Buchen und weiter' : 'Buchen'}
                        headingRef={beleg.id === aktuell.id ? angabenHeading : undefined}
                        onBuchen={(eingabe) => buchen(beleg, eingabe)}
                      />
                    </div>
                  ))}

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
                      Privat, doppelt oder gar nicht von diesem Betrieb? Verwerfen lässt sich ein Beleg im Entwurf noch nicht; bis dahin mit „Überspringen“ liegen lassen.
                    </p>
                  </div>
                </div>
              }
            />
          </div>

          <p className="mt-8 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm text-ink-muted pointer-coarse:hidden" aria-hidden="true">
            <span className="inline-flex items-center gap-2">
              <Kbd combo="Mod+Enter" /> {order.length > 1 ? 'buchen und weiter' : 'buchen'}
            </span>
            {order.length > 1 ? (
              <>
                <span className="inline-flex items-center gap-2">
                  <Kbd combo="j" /> nächster Beleg
                </span>
                <span className="inline-flex items-center gap-2">
                  <Kbd combo="k" /> vorheriger
                </span>
                <span className="inline-flex items-center gap-2">
                  in einem Feld mit <Kbd combo="Alt" />
                </span>
              </>
            ) : null}
          </p>

          {zuordnen ? (
            <ZuordnenDialog
              beleg={aktuell}
              stammdaten={stammdaten.data}
              onClose={() => setZuordnen(false)}
              onZugeordnet={(buchung) => {
                const beleg = aktuell
                const ziel = naechster(order, beleg.id)
                setLaufend({ beleg, nummer, anzahl })
                setZuordnen(false)
                void weiter(beleg, ziel, `Beleg zur Buchung ${buchung.belegnummer} von ${partnerName(buchung)} gelegt.`, buchung.id)
              }}
            />
          ) : null}
        </section>
      )}
    </>
  )
}

/**
 * The fields of one Beleg: what the marks mean, then the Buchung form pre-filled from the
 * recognition. Only the form of the Beleg shown listens to the keys.
 */
function Angaben({
  beleg,
  aktiv,
  stammdaten,
  meldezeitraeume,
  submitLabel,
  headingRef,
  onBuchen,
}: {
  beleg: Beleg
  aktiv: boolean
  stammdaten: PrototypStammdaten
  meldezeitraeume: readonly Meldezeitraum[]
  submitLabel: string
  headingRef?: Ref<HTMLHeadingElement>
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
        key={beleg.id}
        initial={eingabe}
        stammdaten={stammdaten}
        sicherheit={sicherheit}
        meldezeitraeume={meldezeitraeume}
        hotkeys={aktiv}
        submitLabel={submitLabel}
        onSubmit={(werte) => onBuchen(werte)}
      />
    </div>
  )
}
