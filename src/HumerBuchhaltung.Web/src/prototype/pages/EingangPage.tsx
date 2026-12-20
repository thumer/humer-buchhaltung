import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useEffect, useRef, useState } from 'react'
import { ApiError } from '../../api/client.ts'
import type { BuchungEingabe, BuchungView, GeschaeftsfallTreffer } from '../../api/buchungen.ts'
import { errorText } from '../../api/queries.ts'
import { betraegeQuery } from '../../api/regelwerke.ts'
import {
  useConfirmVorschlaege,
  useRejectVorschlaege,
  useRestoreVorschlaege,
  useUnconfirmVorschlaege,
  vorschlaegeQuery,
  zurWiederherstellung,
  type VorschlagBestaetigung,
  type VorschlagView,
} from '../../api/vorschlaege.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { useHotkey } from '../../ui/Keyboard.tsx'
import { PageHeader, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { useMediaQuery, wideScreen } from '../../ui/useMediaQuery.ts'
import { useEchteStammdaten } from '../buchung/echteDaten.ts'
import { SchonGebucht, useFokusNachEntscheidung } from '../buchung/SchonGebucht.tsx'
import { prototypRoutes } from '../routes.ts'
import { neuAusVorschlag, stopBeimBestaetigen, useVorschlagZusammenlegen, zusammenMeldung, zusammenSatz, type RestZiel, type Zusammengelegt } from './eingang/zusammenlegen.ts'
import { AllesErledigt } from './eingang/AllesErledigt.tsx'
import type { BetragFokus } from './eingang/BuchungAnsicht.tsx'
import { VorgangDetail, type Aktion } from './eingang/VorgangDetail.tsx'
import { VorgangListe } from './eingang/VorgangListe.tsx'
import {
  alsFehler,
  betragsAnfrage,
  eingabeMitKorrektur,
  gleichartige,
  korrekturAus,
  naechster,
  regelJahrVon,
  reihenfolge,
  titelVon,
  type Fehler,
  type Korrektur,
} from './eingang/vorgang.ts'

/** Key of a refusal that belongs to the selection, not to one Vorschlag. */
const auswahlFehler = 'auswahl'

type Laufend = { aktion: Aktion | 'auswahl-bestaetigen' | 'auswahl-ablehnen'; vorschlag?: VorschlagView }

/** Where the focus goes once the page has drawn what an action changed. */
type FokusZiel = 'detail' | 'liste' | 'fertig'

/** What „Rückgängig“ takes back: the Buchungen a confirmation made, or the Vorschläge a rejection removed. */
type Rueckgaengig = { aktion: 'bestaetigt'; buchungen: BuchungView[] } | { aktion: 'abgelehnt'; vorschlaege: VorschlagView[] }

/**
 * Confirming stopped because the business case of a Vorschlag seems booked already: that Vorschlag (as it was when
 * stopped), the Buchungen found, and the step to repeat with `trotzdemSpeichern` for it. `offen` while the decision shows.
 */
interface Stop {
  vorschlag: VorschlagView
  titel: string
  treffer: GeschaeftsfallTreffer[]
  ids: readonly string[]
  aktion: Laufend['aktion']
  eingabe?: BuchungEingabe
  offen: boolean
}

function ohne<T>(record: Readonly<Record<string, T>>, keys: readonly string[]): Record<string, T> {
  return Object.fromEntries(Object.entries(record).filter(([key]) => !keys.includes(key)))
}

const idVon = (vorschlag: VorschlagView) => vorschlag.buchung.id

/**
 * The Eingang: Vorschläge an import prepared wait here until a person confirms or rejects them;
 * nothing counts before. Wide screens show the next Vorschlag with its Beleg on top and all waiting
 * ones below; on a phone the list comes first and a Vorschlag opens in its place. The opened one
 * lives in the address (`?vorgang=`), so that reload and back work. Corrections and the selection
 * stay in the page until the Vorschlag is done.
 */
export function EingangPage() {
  const mandantId = useMandantId()
  const jahrDerSeite = useJahr()
  const { vorgang: gewaehltId } = prototypRoutes.eingang.useSearch()
  const navigate = prototypRoutes.eingang.useNavigate()
  const breit = useMediaQuery(wideScreen)
  const toast = useToast()
  const queryClient = useQueryClient()

  const eingang = useQuery(vorschlaegeQuery(mandantId))
  const confirm = useConfirmVorschlaege(mandantId)
  const reject = useRejectVorschlaege(mandantId)
  const unconfirm = useUnconfirmVorschlaege(mandantId)
  const restore = useRestoreVorschlaege(mandantId)

  const [auswahl, setAuswahl] = useState<ReadonlySet<string>>(new Set())
  const [mitBlick, setMitBlick] = useState(false)
  const [korrekturen, setKorrekturen] = useState<Record<string, Korrektur>>({})
  const [fehler, setFehler] = useState<Record<string, Fehler>>({})
  const [betragFokus, setBetragFokus] = useState<BetragFokus>()
  const [laufend, setLaufend] = useState<Laufend>()
  const [stop, setStop] = useState<Stop | null>(null)
  // „Gehört zusammen“ rejected a Vorschlag but could not carry its Beleg or bank line over: what is left, and where.
  const [rest, setRest] = useState<{ text: string; ziel: RestZiel } | null>(null)
  const zusammenlegen = useVorschlagZusammenlegen(mandantId)
  // Confirming had disabled the button the focus came from; back from the decision it waits at the way into it.
  useFokusNachEntscheidung(stop?.offen ?? false, () => document.querySelector<HTMLElement>('[data-entscheiden]'))

  const order = reihenfolge(eingang.data ?? [])
  // While an action runs, the Vorschlag it is about stays on screen until the next one is chosen.
  const gewaehlt = order.find((vorschlag) => idVon(vorschlag) === gewaehltId) ?? (laufend?.vorschlag && idVon(laufend.vorschlag) === gewaehltId ? laufend.vorschlag : undefined)
  const nichtMehrDa = gewaehltId !== undefined && eingang.data !== undefined && !gewaehlt && !laufend
  const aktuell = gewaehlt ?? (breit ? order[0] : undefined)
  const aktuellId = aktuell ? idVon(aktuell) : undefined
  const nummer = Math.max(order.findIndex((vorschlag) => idVon(vorschlag) === aktuellId), 0) + 1
  const gruppe = aktuell ? gleichartige(order, aktuell) : []
  const beschaeftigt = laufend !== undefined

  // Names of Kategorien and Anlagen and the Steuerschlüssel of the year the Vorschlag belongs to.
  const stammdaten = useEchteStammdaten(mandantId, aktuell ? regelJahrVon(aktuell) : jahrDerSeite)

  // --- Focus --------------------------------------------------------------------------------------

  const detailHeading = useRef<HTMLHeadingElement>(null)
  const listeHeading = useRef<HTMLHeadingElement>(null)
  const fertigHeading = useRef<HTMLHeadingElement>(null)
  // On arrival the first Vorschlag gets the focus, so that Enter confirms it right away.
  const fokus = useRef<FokusZiel | null>('detail')
  const gemountet = useRef(false)

  useEffect(() => {
    gemountet.current = true
    return () => {
      gemountet.current = false
    }
  }, [])

  // After every drawing: if an action asked for the focus somewhere and that place exists now, go there.
  useEffect(() => {
    if (fokus.current === null || beschaeftigt) return
    const ziel = { detail: detailHeading, liste: listeHeading, fertig: fertigHeading }[fokus.current].current
    if (!ziel) return
    fokus.current = null
    if (!breit) window.scrollTo({ top: 0 })
    ziel.focus({ preventScroll: true })
    if (breit) ziel.scrollIntoView({ block: 'nearest' })
  })

  // --- Navigation ---------------------------------------------------------------------------------

  function oeffnen(id: string | undefined, replace = false) {
    return navigate({ search: (previous) => ({ ...previous, vorgang: id }), replace })
  }

  function zeigen(vorschlag: VorschlagView) {
    fokus.current = 'detail'
    setBetragFokus(undefined)
    void oeffnen(idVon(vorschlag))
  }

  function blaettern(schritt: 1 | -1) {
    const index = order.findIndex((vorschlag) => idVon(vorschlag) === aktuellId)
    const ziel = order[index + schritt]
    if (ziel) zeigen(ziel)
  }

  // --- Actions ------------------------------------------------------------------------------------

  /** After confirming or rejecting: tidy up, move on to the next Vorschlag, offer „Rückgängig“. */
  async function danach(ids: readonly string[], rueckgaengig: Rueckgaengig, titel: string, meldung?: { text: string; undo: () => void }) {
    setKorrekturen((current) => ohne(current, ids))
    setFehler((current) => ohne(current, [...ids, auswahlFehler]))
    setAuswahl((current) => new Set([...current].filter((id) => !ids.includes(id))))
    setMitBlick(false)

    if (aktuellId && ids.includes(aktuellId)) {
      const next = naechster(order, aktuellId, ids)
      fokus.current = next ? 'detail' : 'fertig'
      await oeffnen(next ? idVon(next) : undefined, true)
    } else {
      fokus.current = order.length > ids.length ? 'liste' : 'fertig'
    }
    setLaufend(undefined)

    if (meldung) {
      toast(meldung)
      return
    }
    const gebucht = rueckgaengig.aktion === 'bestaetigt'
    const belegZurueck = !gebucht && rueckgaengig.vorschlaege.some((vorschlag) => vorschlag.buchung.belegIds.length > 0)
    toast({
      text:
        (ids.length === 1 ? `„${titel}“ ist ${gebucht ? 'gebucht' : 'abgelehnt'}.` : `${ids.length} Vorschläge sind ${gebucht ? 'gebucht' : 'abgelehnt'}.`) +
        (belegZurueck ? ' Der Beleg wartet in der Belegprüfung.' : ''),
      undo: () => void zuruecknehmen(rueckgaengig),
    })
  }

  async function zuruecknehmen(rueckgaengig: Rueckgaengig) {
    try {
      const wieder =
        rueckgaengig.aktion === 'bestaetigt'
          ? await unconfirm.mutateAsync(rueckgaengig.buchungen.map((buchung) => ({ id: buchung.id, version: buchung.version })))
          : await restore.mutateAsync(rueckgaengig.vorschlaege.map(zurWiederherstellung))
      toast({ text: wieder.length === 1 ? 'Rückgängig gemacht – der Vorschlag wartet wieder.' : `Rückgängig gemacht – ${wieder.length} Vorschläge warten wieder.` })
      if (!gemountet.current || !wieder[0]) return
      fokus.current = 'detail'
      await oeffnen(idVon(wieder[0]))
    } catch (error) {
      toast({ text: errorText(error) })
    }
  }

  function titelVonIds(ids: readonly string[]): string {
    const vorschlag = order.find((entry) => idVon(entry) === ids[0])
    return vorschlag ? titelVon(vorschlag) : ''
  }

  /** The correction of a Vorschlag as the server takes it, with a changed amount split by the server. */
  async function mitKorrektur(vorschlag: VorschlagView, korrektur: Korrektur): Promise<BuchungEingabe | undefined> {
    const anfrage = betragsAnfrage(vorschlag.buchung, korrektur)
    const betraege = await queryClient.fetchQuery(betraegeQuery(regelJahrVon(vorschlag), anfrage))
    return eingabeMitKorrektur(vorschlag.buchung, korrektur, betraege.positionen)
  }

  /** `trotzdemFuer`: the Vorschläge the person decided are another business case after a stop; they are booked anyway. */
  async function bestaetigen(ids: readonly string[], aktion: Laufend['aktion'], optionen: { eingabe?: BuchungEingabe; trotzdemFuer?: readonly string[] } = {}) {
    if (beschaeftigt || ids.length === 0) return
    const fehlerKey = aktion.startsWith('auswahl') ? auswahlFehler : (aktuellId ?? auswahlFehler)
    setLaufend({ aktion, vorschlag: aktuell })
    setFehler((current) => ohne(current, [fehlerKey]))
    setRest(null)
    try {
      // Corrections made before go along; an incomplete one stops before anything is booked.
      const bestaetigungen: VorschlagBestaetigung[] = []
      for (const id of ids) {
        const vorschlag = order.find((entry) => idVon(entry) === id)
        if (!vorschlag) continue
        const korrektur = korrekturen[id]
        const buchung = optionen.eingabe && id === aktuellId ? optionen.eingabe : korrektur ? await mitKorrektur(vorschlag, korrektur) : undefined
        if (korrektur && !buchung) {
          setFehler((current) => ({
            ...current,
            [fehlerKey]: { status: 400, message: `Die Korrektur von „${titelVon(vorschlag)}“ ist unvollständig. Bitte diesen Vorschlag öffnen und ergänzen.`, details: [], vorschlagIds: [id], doppelt: false },
          }))
          setLaufend(undefined)
          return
        }
        bestaetigungen.push({ id, version: vorschlag.buchung.version, buchung, trotzdemSpeichern: optionen.trotzdemFuer?.includes(id) === true ? true : undefined })
      }
      const gebucht = await confirm.mutateAsync(bestaetigungen)
      await danach(ids, { aktion: 'bestaetigt', buchungen: gebucht }, titelVonIds(ids))
    } catch (error) {
      setFehler((current) => ({ ...current, [fehlerKey]: alsFehler(error) }))
      setLaufend(undefined)
      // The same business case seems booked already: the person decides, in a dialog that takes the focus.
      const halt = stopBeimBestaetigen(error, ids)
      const gestoppt = halt ? order.find((entry) => idVon(entry) === halt.vorschlagId) : undefined
      if (halt && gestoppt) {
        setStop({
          vorschlag: gestoppt,
          titel: error instanceof ApiError && error.title ? error.title : 'Wahrscheinlich schon gebucht',
          treffer: halt.treffer,
          ids,
          aktion,
          eingabe: halt.vorschlagId === aktuellId ? optionen.eingabe : undefined,
          offen: true,
        })
      }
    }
  }

  /** „Ist etwas anderes – trotzdem buchen“: the same step once more, booking the stopped Vorschlag anyway. */
  function trotzdemBuchen(halt: Stop) {
    setStop(null)
    const id = idVon(halt.vorschlag)
    void bestaetigen(halt.ids, halt.aktion, { eingabe: halt.eingabe, trotzdemFuer: [id] })
  }

  /**
   * „Gehört zusammen“: the stopped Vorschlag is rejected and its Beleg or bank line goes to the existing Buchung; the others
   * of a selection stay selected, not booked. Should carrying over fail, the notice above says what is left and where.
   */
  async function zusammenMit(halt: Stop, treffer: GeschaeftsfallTreffer) {
    const id = idVon(halt.vorschlag)
    setLaufend({ aktion: 'ablehnen', vorschlag: aktuellId === id ? halt.vorschlag : aktuell })
    let ergebnis: Zusammengelegt
    try {
      ergebnis = await zusammenlegen.ausfuehren(halt.vorschlag, treffer)
    } catch (error) {
      setLaufend(undefined)
      throw error
    }
    setStop(null)
    setRest(ergebnis.rest)
    const uebrige = halt.ids.filter((other) => other !== id)
    const text = zusammenMeldung(titelVon(halt.vorschlag), treffer, ergebnis) + (uebrige.length > 0 ? ' Die übrigen ausgewählten sind noch nicht gebucht.' : '')
    await danach([id], { aktion: 'abgelehnt', vorschlaege: [ergebnis.abgelehnt] }, titelVon(halt.vorschlag), {
      text,
      undo: () =>
        void zusammenlegen
          .rueckgaengig(ergebnis)
          .then((satz) => {
            toast({ text: satz })
            setRest(null)
          })
          .catch((error: unknown) => toast({ text: errorText(error) })),
    })
  }

  async function ablehnen(ids: readonly string[], aktion: Laufend['aktion']) {
    if (beschaeftigt || ids.length === 0) return
    const fehlerKey = aktion.startsWith('auswahl') ? auswahlFehler : (aktuellId ?? auswahlFehler)
    setLaufend({ aktion, vorschlag: aktuell })
    try {
      const versionen = ids.map((id) => ({ id, version: order.find((entry) => idVon(entry) === id)?.buchung.version ?? 0 }))
      const abgelehnt = await reject.mutateAsync(versionen)
      await danach(ids, { aktion: 'abgelehnt', vorschlaege: abgelehnt }, titelVonIds(ids))
    } catch (error) {
      setFehler((current) => ({ ...current, [fehlerKey]: alsFehler(error) }))
      setLaufend(undefined)
    }
  }

  function aktuellBestaetigen() {
    if (!aktuellId) return
    if (korrekturen[aktuellId]) {
      // The correction form checks its fields first and then confirms with them.
      const form = document.getElementById(`korrektur-${aktuellId}`)
      if (form instanceof HTMLFormElement) form.requestSubmit()
    } else {
      void bestaetigen([aktuellId], 'bestaetigen')
    }
  }

  function korrigieren(vorschlag: VorschlagView, betrag: boolean) {
    const id = idVon(vorschlag)
    setKorrekturen((current) => (current[id] ? current : { ...current, [id]: korrekturAus(vorschlag.buchung) }))
    if (betrag) setBetragFokus((current) => ({ vorschlagId: id, mal: (current?.mal ?? 0) + 1 }))
  }

  // --- Keys ---------------------------------------------------------------------------------------

  const detailBereit = aktuell !== undefined && stammdaten.data !== undefined
  useHotkey('Enter', aktuellBestaetigen, { enabled: detailBereit && !beschaeftigt })
  useHotkey('Shift+Enter', () => void bestaetigen(gruppe.map(idVon), 'gruppe'), {
    enabled: detailBereit && !beschaeftigt && gruppe.length > 1,
  })
  useHotkey('j', () => blaettern(1), { enabled: detailBereit })
  useHotkey('k', () => blaettern(-1), { enabled: detailBereit })
  useHotkey('Escape', () => void oeffnen(undefined), { enabled: !breit && gewaehlt !== undefined })

  // --- Page ---------------------------------------------------------------------------------------

  const geladen = eingang.data !== undefined && (aktuell === undefined || stammdaten.data !== undefined)
  const vorschlagAufHandy = !breit && aktuell !== undefined

  const liste = (
    <VorgangListe
      order={order}
      korrekturen={korrekturen}
      aktuellId={breit ? aktuellId : undefined}
      breit={breit}
      auswahl={auswahl}
      mitBlick={mitBlick}
      fehler={fehler[auswahlFehler]}
      laufend={laufend?.aktion === 'auswahl-bestaetigen' ? 'bestaetigen' : laufend?.aktion === 'auswahl-ablehnen' ? 'ablehnen' : undefined}
      headingRef={listeHeading}
      onAuswahl={(next) => {
        setAuswahl(next)
        setFehler((current) => ohne(current, [auswahlFehler]))
      }}
      onMitBlick={setMitBlick}
      onOeffnen={zeigen}
      onBestaetigen={(ids) => void bestaetigen(ids, 'auswahl-bestaetigen')}
      onAblehnen={(ids) => void ablehnen(ids, 'auswahl-ablehnen')}
      onEntscheiden={() => setStop((current) => (current ? { ...current, offen: true } : current))}
    />
  )

  const detail =
    aktuell && aktuellId && stammdaten.data ? (
      <VorgangDetail
        key={aktuellId}
        vorschlag={aktuell}
        nummer={nummer}
        anzahl={order.length}
        breit={breit}
        stammdaten={stammdaten.data}
        gruppe={gruppe}
        korrektur={korrekturen[aktuellId]}
        betragFokus={betragFokus}
        fehler={fehler[aktuellId]}
        laufend={laufend && !laufend.aktion.startsWith('auswahl') ? (laufend.aktion as Aktion) : undefined}
        headingRef={detailHeading}
        onBestaetigen={(eingabe) => void bestaetigen([aktuellId], 'bestaetigen', { eingabe })}
        onEntscheiden={() => setStop((current) => (current ? { ...current, offen: true } : current))}
        onGruppeBestaetigen={() => void bestaetigen(gruppe.map(idVon), 'gruppe')}
        onAblehnen={() => void ablehnen([aktuellId], 'ablehnen')}
        onKorrigieren={(betrag) => korrigieren(aktuell, betrag ?? false)}
        onKorrekturChange={(korrektur) => setKorrekturen((current) => ({ ...current, [aktuellId]: korrektur }))}
        onVerwerfen={() => {
          setKorrekturen((current) => ohne(current, [aktuellId]))
          setFehler((current) => ohne(current, [aktuellId]))
        }}
        onZurListe={() => {
          fokus.current = 'liste'
          void oeffnen(undefined)
        }}
      />
    ) : null

  return (
    <>
      {vorschlagAufHandy ? null : (
        <PageHeader
          title="Eingang"
          lead={
            <>
              {eingang.data ? (order.length === 1 ? 'Ein Vorschlag wartet. ' : order.length > 1 ? `${order.length} Vorschläge warten. ` : '') : ''}
              Vorbereitet aus der Übernahme der bisherigen Aufzeichnungen, von der Belegerkennung, aus einer Bankzeile oder vom Assistenten; gebucht wird erst,
              was hier bestätigt ist.
            </>
          }
        />
      )}

      {nichtMehrDa ? (
        <Notice className="mt-6">Dieser Vorschlag wartet nicht mehr: Er ist schon bestätigt oder abgelehnt. Bestätigte stehen in der Buchungsliste.</Notice>
      ) : null}

      {rest ? (
        <Notice kind="warning" className="mt-6">
          {rest.text}{' '}
          {rest.ziel.art === 'bank' ? (
            <Link to="/m/$mandantId/bank" params={{ mandantId }} search={{ konto: rest.ziel.kontoId }}>
              Zur Bank
            </Link>
          ) : (
            <Link to="/m/$mandantId/belege" params={{ mandantId }} search={{ beleg: rest.ziel.belegId }}>
              Zum Beleg in der Belegprüfung
            </Link>
          )}
        </Notice>
      ) : null}

      {stop?.offen ? (
        <SchonGebucht
          mandantId={mandantId}
          titel={stop.titel}
          neu={neuAusVorschlag(stop.vorschlag, stop.eingabe)}
          treffer={stop.treffer}
          zusammen={{
            satz: (treffer, neu) => zusammenSatz(stop.vorschlag, treffer, neu),
            ausfuehren: (treffer) => zusammenMit(stop, treffer),
          }}
          zurueckLabel="Zurück zum Eingang"
          onTrotzdem={() => trotzdemBuchen(stop)}
          onClose={() => setStop({ ...stop, offen: false })}
        />
      ) : null}

      {eingang.isError || stammdaten.error ? (
        <Notice kind="error" className="mt-8">
          {errorText(eingang.error ?? stammdaten.error, 'Der Eingang lässt sich gerade nicht laden. Bitte die Seite neu laden.')}
        </Notice>
      ) : !geladen ? (
        <Loading className="mt-8" />
      ) : order.length === 0 && !laufend ? (
        <AllesErledigt headingRef={fertigHeading} />
      ) : breit ? (
        // The Beleg beside the prepared Buchung needs the width to be read.
        <WidePage>
          <div className="mt-8">{detail}</div>
          <div className="mt-16 border-t border-line pt-10">{liste}</div>
        </WidePage>
      ) : (
        <div className={vorschlagAufHandy ? undefined : 'mt-8'}>{vorschlagAufHandy ? detail : liste}</div>
      )}
    </>
  )
}
