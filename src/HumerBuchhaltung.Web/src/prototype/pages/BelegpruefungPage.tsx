import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Archive, ArrowLeft, FileText, Link2, ListChecks, Upload } from 'lucide-react'
import { useEffect, useRef, useState, type Ref } from 'react'
import { belegeQuery, useDiscardBeleg, useLinkBeleg, useRestoreBeleg, useUnlinkBeleg, type Beleg } from '../../api/belege.ts'
import { belegErkennungQuery, belegerkennungKeys, belegerkennungStatusQuery, istErsetzbar, useBelegErkennen } from '../../api/belegerkennung.ts'
import { buchungenKeys, useCreateBuchung, type BuchungView, type GeschaeftsfallTreffer } from '../../api/buchungen.ts'
import { errorText } from '../../api/queries.ts'
import { useRejectVorschlaege, vorschlagQuery } from '../../api/vorschlaege.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { BelegHochladen } from '../../belege/BelegHochladen.tsx'
import { belegName } from '../../belege/belegTexte.ts'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatEuro } from '../../ui/format.ts'
import { Kbd, useHotkey } from '../../ui/Keyboard.tsx'
import { PageHeader, SplitView, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { BuchungForm } from '../buchung/BuchungForm.tsx'
import { useEchteStammdaten, zuApiEingabe, zuBuchung, type EchteStammdaten } from '../buchung/echteDaten.ts'
import { betragSatz, type NeuEingegeben, type Zusammenlegen } from '../buchung/SchonGebucht.tsx'
import { useBuchungZuruecknehmen } from '../buchung/useBuchungZuruecknehmen.ts'
import type { BuchungEntwurf } from '../buchung/werte.ts'
import { summeBuchung } from '../calc.ts'
import type { BuchungEingabe } from '../model.ts'
import { prototypRoutes } from '../routes.ts'
import { BelegLoeschen } from '../../belege/BelegLoeschen.tsx'
import { AusDemPostfach } from '../../postfach/AusDemPostfach.tsx'
import { BelegHinweis, BelegVerschieben, type Verschiebung } from '../../postfach/BelegVerschieben.tsx'
import { AllesGeprueft } from './belege/AllesGeprueft.tsx'
import { BelegOriginal } from './belege/BelegOriginal.tsx'
import { eingabeAusErkennung, ErkennungErgebnis, ErkennungLeiste, ImEingang, sicherheitAusErkennung } from './belege/Erkennung.tsx'
import { NichtOffen } from './belege/NichtOffen.tsx'
import { StapelKopf } from './belege/StapelKopf.tsx'
import { naechster, startVon, tastenWeiter, tastenZurueck, type Zuletzt } from './belege/stapel.ts'
import { VerworfeneBelege } from './belege/VerworfeneBelege.tsx'
import { WartendeBelege } from './belege/WartendeBelege.tsx'
import { ZuordnenDialog } from './belege/ZuordnenDialog.tsx'

/** The Beleg being booked, laid to a Buchung or discarded, kept on screen with its place until the next one is chosen. */
interface Laufend {
  beleg: Beleg
  nummer: number
  anzahl: number
}

/**
 * The Belegprüfung: stored Belege that prove no Buchung yet and are not discarded wait here, oldest
 * first. Without a Beleg in the address the page lists them all („noch nicht gebucht“) with what the
 * Belegerkennung read and the actions „Prüfen“, „Verwerfen“ and „Löschen …“; „Der Reihe nach prüfen“
 * opens the oldest. A Beleg opened by itself shows the original stands large on the left, the Buchung form on the right; „Buchen und weiter“
 * (Mod+Enter) books it with the Beleg and brings up the next one, J and K move through the pile
 * without booking. On a phone the original comes first and the fields below. The Beleg shown lives
 * in the address (`?beleg=`), so that reload and back work. What was typed into the form of a Beleg
 * is kept while moving through the pile, until it is booked. New files are uploaded right here.
 */
export function BelegpruefungPage() {
  // A Beleg moved to another Mandant links there; what was counted and typed here does not go along.
  const mandantId = useMandantId()
  return (
    <>
      <Belegpruefung key={mandantId} />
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
  const create = useCreateBuchung(mandantId)
  const zuruecknehmenBuchung = useBuchungZuruecknehmen(mandantId)
  const unlink = useUnlinkBeleg(mandantId)
  const link = useLinkBeleg(mandantId)
  const discard = useDiscardBeleg(mandantId)
  const restore = useRestoreBeleg(mandantId)

  const [laufend, setLaufend] = useState<Laufend>()
  // Recognised and handed to the Eingang as a Vorschlag: no longer in the pile, but kept on screen with its result.
  const [erkannt, setErkannt] = useState<Laufend>()
  const queryClient = useQueryClient()
  const rejectVorschlag = useRejectVorschlaege(mandantId)
  // Done in this visit, so that „2 von 5“ keeps counting while the pile gets smaller.
  const [erledigtIds, setErledigtIds] = useState<readonly string[]>([])
  // What was changed in the form of each Beleg looked at, so that skipping and coming back keeps it.
  const [entwuerfe, setEntwuerfe] = useState<Readonly<Record<string, BuchungEntwurf>>>({})
  const [gross, setGross] = useState(false)
  const [zuletzt, setZuletzt] = useState<Zuletzt | null>(null)
  const [zuordnen, setZuordnen] = useState(false)
  // The last Beleg moved to another Mandant, for the list (the single view says it in its head).
  const [verschiebung, setVerschiebung] = useState<{ text: string; mandantId: string; belegId: string } | null>(null)

  const order = pruefung.data ?? []
  const erledigt = erledigtIds.length
  // Without a Beleg in the address the page lists all that wait; a Beleg named there is shown alone.
  const imStapel = gewaehltId ? order.find((beleg) => beleg.id === gewaehltId) : undefined
  const aktuell =
    imStapel ??
    (laufend && laufend.beleg.id === gewaehltId ? laufend.beleg : undefined) ??
    (erkannt && erkannt.beleg.id === gewaehltId ? erkannt.beleg : undefined)
  const index = aktuell ? order.findIndex((beleg) => beleg.id === aktuell.id) : -1
  const nummer = index >= 0 ? erledigt + index + 1 : (laufend?.nummer ?? erkannt?.nummer ?? 1)
  const anzahl = index >= 0 ? erledigt + order.length : (laufend?.anzahl ?? erkannt?.anzahl ?? order.length)
  const erkennung = useQuery({ ...belegErkennungQuery(mandantId, aktuell?.id ?? ''), enabled: aktuell !== undefined })
  // The Beleg waits in the Eingang with its Vorschlag; it is confirmed or corrected there.
  const imEingang = aktuell !== undefined && index < 0 && Boolean(erkennung.data?.vorschlagOffen)
  const nichtOffen = gewaehltId !== undefined && aktuell === undefined && !laufend
  const beschaeftigt = laufend !== undefined

  // --- Focus --------------------------------------------------------------------------------------

  // Whichever heading leads the page right now: the list, the Beleg, „Alles geprüft“ or the sentence about a Beleg that does not wait.
  const hauptHeading = useRef<HTMLHeadingElement>(null)
  const originalHeading = useRef<HTMLHeadingElement>(null)
  const angabenHeading = useRef<HTMLHeadingElement>(null)
  // On arrival the heading takes the focus without moving the page; after a change the page also scrolls to it.
  const fokus = useRef<'ankunft' | 'wechsel' | null>('ankunft')
  // What the page shows; when back or forward replaces it, the focus must not be left on nothing.
  const ansicht =
    pruefung.data === undefined ? 'laden' : nichtOffen ? `nicht-offen-${gewaehltId}` : aktuell ? `beleg-${aktuell.id}` : order.length > 0 ? 'liste' : 'fertig'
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

  function zurListe() {
    fokus.current = 'wechsel'
    void navigate({ search: (previous) => ({ ...previous, beleg: undefined }) })
  }

  /** Opens one Beleg by itself; back in the browser returns to the list. */
  function pruefen(beleg: Beleg) {
    fokus.current = 'wechsel'
    void navigate({ search: (previous) => ({ ...previous, beleg: beleg.id }) })
  }

  const neueBelegeHeading = useRef<HTMLHeadingElement>(null)

  function partnerName(eingabe: Pick<BuchungEingabe, 'partnerId'>) {
    return stammdaten.data?.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? ''
  }

  /** After booking, laying to a Buchung or discarding: count it, say so with „Rückgängig“, and bring up the next Beleg. */
  async function weiter(beleg: Beleg, text: string, rueckgaengig: () => Promise<unknown>, buchungId?: string, vorschlagId?: string) {
    const ziel = naechster(order, beleg.id)
    setErledigtIds((alt) => [...alt, beleg.id])
    setEntwuerfe((alt) => Object.fromEntries(Object.entries(alt).filter(([id]) => id !== beleg.id)))
    setZuletzt({ text, buchungId, vorschlagId })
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

  /**
   * „Gehört zusammen“ after booking stopped: the Beleg goes to the Buchung that exists already – the same call as „Zu
   * bestehender Buchung legen“ – and what was typed is discarded. „Rückgängig“ takes the Beleg off again.
   */
  async function zusammenlegen(beleg: Beleg, treffer: GeschaeftsfallTreffer) {
    setLaufend({ beleg, nummer, anzahl })
    try {
      await link.mutateAsync({ belegId: beleg.id, buchungId: treffer.buchung.id })
    } catch (error) {
      setLaufend(undefined)
      throw error
    }
    void queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
    await weiter(
      beleg,
      `Beleg zur Buchung ${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName} gelegt.`,
      async () => {
        await unlink.mutateAsync(beleg.id)
        await queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
      },
      treffer.buchung.id,
    )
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

  /**
   * Moved to another Mandant: here it is gone as after deleting it – counted as done, the next Beleg comes up – and the
   * page says where it lies now, with the way there.
   */
  async function verschoben({ beleg, ziel: zielMandant, verschoben: dort }: Verschiebung) {
    const ziel = naechster(order, beleg.id)
    setErledigtIds((alt) => [...alt, beleg.id])
    setEntwuerfe((alt) => Object.fromEntries(Object.entries(alt).filter(([id]) => id !== beleg.id)))
    setErkannt(undefined)
    const text = `„${belegName(beleg)}“ liegt jetzt bei ${zielMandant.name}.`
    const verschobenNach = { mandantId: zielMandant.id, belegId: dort.belegId }
    setZuletzt({ text, verschoben: verschobenNach })
    setVerschiebung({ text, ...verschobenNach })
    fokus.current = 'wechsel'
    await navigate({ search: (previous) => ({ ...previous, beleg: ziel?.id }), replace: true })
  }

  /** Deleted for good: counted as done, said once – there is no „Rückgängig“ – and the next Beleg comes up. */
  async function geloescht(beleg: Beleg) {
    const ziel = naechster(order, beleg.id)
    setErledigtIds((alt) => [...alt, beleg.id])
    setEntwuerfe((alt) => Object.fromEntries(Object.entries(alt).filter(([id]) => id !== beleg.id)))
    setErkannt(undefined)
    const text = `„${belegName(beleg)}“ ist endgültig gelöscht.`
    setZuletzt({ text })
    toast({ text })
    fokus.current = 'wechsel'
    await navigate({ search: (previous) => ({ ...previous, beleg: ziel?.id }), replace: true })
  }

  // --- Recognition --------------------------------------------------------------------------------

  /** The recognition handed in a Vorschlag: the Beleg left the pile, its result stays on screen until „Nächster Beleg“. */
  function imEingangZeigen(beleg: Beleg) {
    setErkannt({ beleg, nummer, anzahl })
    setEntwuerfe((alt) => Object.fromEntries(Object.entries(alt).filter(([id]) => id !== beleg.id)))
    void navigate({ search: (previous) => ({ ...previous, beleg: beleg.id }), replace: true })
  }

  /** Takes the Vorschlag of a recognition back: the Beleg waits in the pile again, with the recognised values for the form. */
  async function vorschlagZuruecknehmen(beleg: Beleg, vorschlagId: string) {
    const vorschlag = await queryClient.fetchQuery({ ...vorschlagQuery(mandantId, vorschlagId), staleTime: 0 })
    await rejectVorschlag.mutateAsync([{ id: vorschlagId, version: vorschlag.buchung.version }])
    await queryClient.invalidateQueries({ queryKey: belegerkennungKeys.ergebnis(mandantId, beleg.id) })
  }

  async function hierBearbeiten(beleg: Beleg, vorschlagId: string) {
    setLaufend({ beleg, nummer, anzahl })
    try {
      await vorschlagZuruecknehmen(beleg, vorschlagId)
    } catch (error) {
      toast({ text: errorText(error) })
      return
    } finally {
      setLaufend(undefined)
    }
    setErkannt(undefined)
  }

  async function alsVorschlagWeiter(beleg: Beleg, vorschlagId: string) {
    setErkannt(undefined)
    setLaufend({ beleg, nummer, anzahl })
    await weiter(beleg, `Als Vorschlag im Eingang: „${belegName(beleg)}“.`, () => vorschlagZuruecknehmen(beleg, vorschlagId), undefined, vorschlagId)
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
          gewaehltId ? (
            <>
              {pruefung.data ? (order.length === 1 ? 'Ein Beleg wartet. ' : order.length > 1 ? `${order.length} Belege warten. ` : '') : ''}
              Das Original ansehen, die Angaben eintragen und buchen – der nächste Beleg kommt von selbst.
            </>
          ) : (
            'Hier liegen die Belege, die noch nicht gebucht sind. Sie zählen nirgends – weder in der UVA noch in der Einnahmen-Ausgaben-Rechnung –, bis sie gebucht sind.'
          )
        }
        actions={
          !gewaehltId && geladen && order.length > 0 ? (
            <>
              <Button onClick={() => zuAbschnitt(neueBelegeHeading.current)}>
                <Upload aria-hidden="true" className="size-4" />
                Hochladen
              </Button>
              <Button variant="primary" onClick={() => order[0] && pruefen(order[0])}>
                Der Reihe nach prüfen
              </Button>
            </>
          ) : undefined
        }
      />

      {verschiebung && !gewaehltId ? (
        <Notice kind="success" className="mt-8">
          {verschiebung.text}{' '}
          <Link to="/m/$mandantId/belege" params={{ mandantId: verschiebung.mandantId }} search={{ beleg: verschiebung.belegId }}>
            Dort ansehen
          </Link>
        </Notice>
      ) : null}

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
          onZumStapel={zurListe}
          onWiederhergestellt={() => {
            fokus.current = 'wechsel'
          }}
        />
      ) : !aktuell ? (
        order.length === 0 ? (
          <AllesGeprueft erledigt={erledigt} headingRef={hauptHeading} />
        ) : (
          <WartendeBelege belege={order} headingRef={hauptHeading} onPruefen={pruefen} />
        )
      ) : (
        <section aria-label="Beleg prüfen" className="mt-8">
          <Link
            to="/m/$mandantId/belege"
            params={{ mandantId }}
            search={(previous) => ({ ...previous, beleg: undefined })}
            onClick={() => {
              fokus.current = 'wechsel'
            }}
            className="mb-4 inline-flex items-center gap-1.5"
          >
            <ArrowLeft aria-hidden="true" className="size-4" />
            Zur Liste
          </Link>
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

          {aktuell.postfach?.hinweis ? (
            <div className="mt-5">
              <BelegHinweis
                key={aktuell.id}
                mandantId={mandantId}
                beleg={aktuell}
                disabled={beschaeftigt}
                onVerschoben={(verschiebung) => void verschoben(verschiebung)}
              />
            </div>
          ) : null}

          {/* The other ways with this Beleg, above the form, so that they need no scrolling also on a phone. */}
          <div className="mt-5 grid gap-2">
            <div role="group" aria-label="Statt buchen" className="flex flex-wrap gap-2 max-sm:grid max-sm:grid-cols-2 max-sm:[&>button:first-child]:col-span-2">
              {imEingang ? null : (
                <>
                  <Button disabled={beschaeftigt} onClick={() => setZuordnen(true)}>
                    <Link2 aria-hidden="true" className="size-4" />
                    Zu bestehender Buchung legen
                  </Button>
                  <Button variant="ghost" disabled={beschaeftigt} onClick={() => void verwerfen(aktuell)}>
                    <Archive aria-hidden="true" className="size-4" />
                    Verwerfen
                  </Button>
                </>
              )}
              <BelegLoeschen
                mandantId={mandantId}
                beleg={aktuell}
                knopf={{ size: 'md' }}
                disabled={beschaeftigt}
                onGeloescht={(beleg) => void geloescht(beleg)}
              />
              <BelegVerschieben
                mandantId={mandantId}
                beleg={aktuell}
                disabled={beschaeftigt}
                className="max-sm:col-span-2"
                onVerschoben={(verschiebung) => void verschoben(verschiebung)}
              />
            </div>
            {imEingang ? null : (
              <p className="max-w-prose text-sm text-ink-muted">
                Schon als Buchung erfasst, etwa von der Bank? Dann zur bestehenden Buchung legen. Privat, doppelt oder nicht von diesem Betrieb? Verwerfen – er
                bleibt aufbewahrt und lässt sich wiederherstellen. Löschen nur für Testscans und Versehen.
              </p>
            )}
          </div>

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
                    beschaeftigt={beschaeftigt}
                    imEingang={imEingang}
                    stammdaten={stammdaten.data}
                    regelwerkJahr={jahr}
                    submitLabel={order.length > 1 ? 'Buchen und weiter' : 'Buchen'}
                    headingRef={angabenHeading}
                    entwurf={entwuerfe[aktuell.id]}
                    onEntwurfChange={(entwurf) => setEntwuerfe((alt) => ({ ...alt, [aktuell.id]: entwurf }))}
                    onNeuesErgebnis={(vorschlag) => {
                      if (vorschlag) imEingangZeigen(aktuell)
                      else setEntwuerfe((alt) => Object.fromEntries(Object.entries(alt).filter(([id]) => id !== aktuell.id)))
                    }}
                    onWeiter={(vorschlagId) => void alsVorschlagWeiter(aktuell, vorschlagId)}
                    onHierBearbeiten={(vorschlagId) => void hierBearbeiten(aktuell, vorschlagId)}
                    onBuchen={(eingabe, trotzdemSpeichern) => buchen(aktuell, eingabe, trotzdemSpeichern)}
                    zusammen={{ satz: zusammenSatz, ausfuehren: (treffer) => zusammenlegen(aktuell, treffer) }}
                  />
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

      {/* What came by e-mail and was not taken over, and „Jetzt abholen“; only beside the list, only with a folder. */}
      {geladen && !gewaehltId ? <AusDemPostfach mandantId={mandantId} /> : null}

      {geladen ? (
        <VerworfeneBelege
          mandantId={mandantId}
          onAnsehen={(belegId) => {
            fokus.current = 'wechsel'
            void navigate({ search: (previous) => ({ ...previous, beleg: belegId }) })
          }}
        />
      ) : null}

      {geladen ? <NeueBelege mandantId={mandantId} headingRef={neueBelegeHeading} /> : null}
    </WidePage>
  )
}

/** What „Gehört zusammen“ does in the Belegprüfung, in words. */
function zusammenSatz(treffer: GeschaeftsfallTreffer, neu: NeuEingegeben): string {
  return (
    `Der Beleg kommt zur bestehenden Buchung ${treffer.buchung.belegnummer} von ${treffer.buchung.partnerName}; es entsteht keine zweite Buchung. Was im Formular steht, wird verworfen.` +
    betragSatz(treffer, neu) +
    (treffer.buchung.hatBeleg ? ' Die Buchung hat schon einen Beleg; dieser kommt dazu.' : '')
  )
}

/** Uploading or scanning right here: new Belege join the end of the pile. On a phone scanning comes first. */
function NeueBelege({ mandantId, headingRef }: { mandantId: string; headingRef: Ref<HTMLHeadingElement> }) {
  return (
    <section aria-labelledby="neue-belege" className="mt-12 grid gap-4 border-t border-line pt-8">
      <div className="grid gap-1">
        <h2 id="neue-belege" ref={headingRef} tabIndex={-1} className="scroll-mt-24 text-xl">
          Neue Belege
        </h2>
        <p className="text-ink-muted">Was hier hochgeladen oder gescannt wird, kommt hinten in die Liste.</p>
      </div>
      <BelegHochladen mandantId={mandantId} scanZweck="belegpruefung" />
    </section>
  )
}

/**
 * The fields of one Beleg: the Belegerkennung (one calm action beside the heading; „Buchen“ stays the
 * one primary action), then the Buchung form – prepared from the kept recognition with its marks, or
 * empty apart from sensible defaults, or as it was left when the Beleg comes up again. When the
 * recognition handed in a Vorschlag, the Eingang takes over: here only its result and the way there.
 */
function Angaben({
  beleg,
  aktiv,
  beschaeftigt,
  imEingang,
  stammdaten,
  regelwerkJahr,
  submitLabel,
  headingRef,
  entwurf,
  onEntwurfChange,
  onNeuesErgebnis,
  onWeiter,
  onHierBearbeiten,
  onBuchen,
  zusammen,
}: {
  beleg: Beleg
  aktiv: boolean
  beschaeftigt: boolean
  imEingang: boolean
  stammdaten: NonNullable<EchteStammdaten['data']>
  regelwerkJahr: number
  submitLabel: string
  headingRef?: Ref<HTMLHeadingElement>
  entwurf?: BuchungEntwurf
  onEntwurfChange: (entwurf: BuchungEntwurf) => void
  /** A new result arrived; with a Vorschlag it went to the Eingang, without one it fills the form anew. */
  onNeuesErgebnis: (vorschlag: boolean) => void
  onWeiter: (vorschlagId: string) => void
  onHierBearbeiten: (vorschlagId: string) => void
  onBuchen: (eingabe: BuchungEingabe, trotzdemSpeichern: boolean) => Promise<void>
  /** „Gehört zusammen“ when booking stops because the business case seems booked already: the Beleg goes to that Buchung. */
  zusammen: Zusammenlegen
}) {
  const mandantId = useMandantId()
  const status = useQuery(belegerkennungStatusQuery(mandantId))
  const ergebnis = useQuery(belegErkennungQuery(mandantId, beleg.id))
  const erkennen = useBelegErkennen(mandantId)
  const daten = ergebnis.data

  async function starten(ersetzen: boolean) {
    try {
      const neu = await erkennen.mutateAsync({ belegId: beleg.id, ersetzen })
      onNeuesErgebnis(neu.vorschlagId !== null)
    } catch {
      // Shown beside the action, in words.
    }
  }

  return (
    <div className="grid gap-6">
      <div className="grid gap-3">
        <h3 ref={headingRef} tabIndex={-1} className="scroll-mt-32 text-lg">
          Angaben
        </h3>
        {imEingang ? null : (
          <ErkennungLeiste
            status={status.data}
            ergebnis={daten}
            laeuft={erkennen.isPending}
            fehler={erkennen.error}
            schonErkannt={istErsetzbar(erkennen.error)}
            gesperrt={!aktiv || beschaeftigt}
            onErkennen={(ersetzen) => void starten(ersetzen)}
          />
        )}
      </div>
      {imEingang && daten?.vorschlagId ? (
        <ImEingang
          mandantId={mandantId}
          ergebnis={daten}
          beschaeftigt={beschaeftigt}
          onWeiter={() => onWeiter(daten.vorschlagId!)}
          onHierBearbeiten={() => onHierBearbeiten(daten.vorschlagId!)}
        />
      ) : ergebnis.isPending ? (
        <Loading />
      ) : (
        <>
          {daten ? <ErkennungErgebnis ergebnis={daten} /> : null}
          <BuchungForm
            key={daten?.erkanntAm ?? 'ohne-erkennung'}
            initial={daten ? eingabeAusErkennung(daten, beleg) : startVon(beleg)}
            sicherheit={daten ? sicherheitAusErkennung(daten) : undefined}
            neuerPartner={daten?.neuerPartner}
            onPartnerNachlesen={daten?.partnerNachlesen && status.data?.verfuegbar && aktiv && !beschaeftigt && !erkennen.isPending ? () => void starten(true) : undefined}
            stammdaten={stammdaten}
            regelwerkJahr={regelwerkJahr}
            hotkeys={aktiv && !erkennen.isPending}
            dublettenHinweise={{ mandantId, hatBeleg: true, herkunft: 'aus Beleg' }}
            zusammen={zusammen}
            submitLabel={submitLabel}
            entwurf={entwurf}
            onEntwurfChange={onEntwurfChange}
            onSubmit={(eingabe, _weise, { trotzdemSpeichern }) => onBuchen(eingabe, trotzdemSpeichern)}
          />
        </>
      )}
    </div>
  )
}