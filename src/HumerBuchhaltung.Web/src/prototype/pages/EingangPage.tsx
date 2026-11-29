import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useEffect, useRef, useState } from 'react'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { useHotkey } from '../../ui/Keyboard.tsx'
import { PageHeader, WidePage } from '../../ui/Layout.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { useMediaQuery, wideScreen } from '../../ui/useMediaQuery.ts'
import { jahrVon, offeneVorgaenge, stichtag } from '../calc.ts'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import type { BuchungEingabe, Eingangsvorgang, EingangRueckgaengig } from '../model.ts'
import {
  eingangQuery,
  meldezeitraeumeQuery,
  prototypStammdatenQuery,
  useConfirmEingang,
  useDatenstand,
  useRejectEingang,
  useUndoEingang,
} from '../queries.ts'
import { prototypRoutes } from '../routes.ts'
import { AllesErledigt } from './eingang/AllesErledigt.tsx'
import type { BetragFokus } from './eingang/BuchungAnsicht.tsx'
import { VorgangDetail, type Aktion } from './eingang/VorgangDetail.tsx'
import { VorgangListe } from './eingang/VorgangListe.tsx'
import {
  alsFehler,
  brauchtBlick,
  eingabeMitKorrektur,
  gleichartige,
  korrekturAus,
  naechster,
  reihenfolge,
  type Fehler,
  type Korrektur,
} from './eingang/vorgang.ts'

/** Key of a refusal that belongs to the selection, not to one Vorgang. */
const auswahlFehler = 'auswahl'

type Laufend = { aktion: Aktion | 'auswahl-bestaetigen' | 'auswahl-ablehnen'; vorgang?: Eingangsvorgang }

/** Where the focus goes once the page has drawn what an action changed. */
type FokusZiel = 'detail' | 'liste' | 'fertig'

function ohne<T>(record: Readonly<Record<string, T>>, keys: readonly string[]): Record<string, T> {
  return Object.fromEntries(Object.entries(record).filter(([key]) => !keys.includes(key)))
}

/**
 * The Eingang: what came in and was prepared as a Buchung waits here until a person confirms
 * or rejects it. Wide screens show the next Vorgang with its Beleg on top and all waiting ones
 * below; on a phone the list comes first and a Vorgang opens in its place. The opened Vorgang
 * lives in the address (`?vorgang=`), so that reload and back work. Corrections and the selection
 * belong to the data they were made on: „Daten zurücksetzen“ drops them.
 */
export function EingangPage() {
  return <Eingang key={useDatenstand() ?? 0} />
}

function Eingang() {
  const mandantId = useMandantId()
  const jahrDerSeite = useJahr()
  const { vorgang: gewaehltId } = prototypRoutes.eingang.useSearch()
  const navigate = prototypRoutes.eingang.useNavigate()
  const breit = useMediaQuery(wideScreen)
  const toast = useToast()

  const eingang = useQuery(eingangQuery(mandantId))
  const stammdaten = useQuery(prototypStammdatenQuery(mandantId))
  const confirm = useConfirmEingang(mandantId)
  const reject = useRejectEingang(mandantId)
  const undo = useUndoEingang(mandantId)

  const [auswahl, setAuswahl] = useState<ReadonlySet<string>>(new Set())
  const [mitBlick, setMitBlick] = useState(false)
  const [korrekturen, setKorrekturen] = useState<Record<string, Korrektur>>({})
  const [fehler, setFehler] = useState<Record<string, Fehler>>({})
  const [betragFokus, setBetragFokus] = useState<BetragFokus>()
  const [laufend, setLaufend] = useState<Laufend>()

  const order = reihenfolge(offeneVorgaenge(eingang.data ?? []))
  // While an action runs, the Vorgang it is about stays on screen until the next one is chosen.
  const gewaehlt = order.find((vorgang) => vorgang.id === gewaehltId) ?? (laufend?.vorgang?.id === gewaehltId ? laufend?.vorgang : undefined)
  const schonErledigt = gewaehltId && !gewaehlt && !laufend ? eingang.data?.find((vorgang) => vorgang.id === gewaehltId) : undefined
  const aktuell = gewaehlt ?? (breit ? order[0] : undefined)
  const nummer = Math.max(order.findIndex((vorgang) => vorgang.id === aktuell?.id), 0) + 1
  const gruppe = aktuell ? gleichartige(order, aktuell) : []
  const gruppeSicher = gruppe.every((vorgang) => !brauchtBlick(vorgang)) ? gruppe : []
  const beschaeftigt = laufend !== undefined

  // The periods of the year the Vorgang belongs to, which need not be the year chosen.
  const jahr = aktuell ? jahrVon(stichtag(aktuell.vorschlag)) : jahrDerSeite
  const meldezeitraeume = useQuery({ ...meldezeitraeumeQuery(mandantId, jahr), enabled: aktuell !== undefined })

  // --- Focus --------------------------------------------------------------------------------------

  const detailHeading = useRef<HTMLHeadingElement>(null)
  const listeHeading = useRef<HTMLHeadingElement>(null)
  const fertigHeading = useRef<HTMLHeadingElement>(null)
  // On arrival the first Vorgang gets the focus, so that Enter confirms it right away.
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

  function zeigen(vorgang: Eingangsvorgang) {
    fokus.current = 'detail'
    setBetragFokus(undefined)
    void oeffnen(vorgang.id)
  }

  function blaettern(schritt: 1 | -1) {
    const index = order.findIndex((vorgang) => vorgang.id === aktuell?.id)
    const ziel = order[index + schritt]
    if (ziel) zeigen(ziel)
  }

  // --- Actions ------------------------------------------------------------------------------------

  /** After confirming or rejecting: tidy up, move on to the next Vorgang, offer „Rückgängig“. */
  async function danach(ids: readonly string[], rueckgaengig: EingangRueckgaengig, titel: string) {
    setKorrekturen((current) => ohne(current, ids))
    setFehler((current) => ohne(current, [...ids, auswahlFehler]))
    setAuswahl((current) => new Set([...current].filter((id) => !ids.includes(id))))
    setMitBlick(false)

    if (aktuell && ids.includes(aktuell.id)) {
      const next = naechster(order, aktuell.id, ids)
      fokus.current = next ? 'detail' : 'fertig'
      await oeffnen(next?.id, true)
    } else {
      fokus.current = order.length > ids.length ? 'liste' : 'fertig'
    }
    setLaufend(undefined)

    const gebucht = rueckgaengig.aktion === 'Bestaetigt'
    toast({
      text: ids.length === 1 ? `„${titel}“ ist ${gebucht ? 'gebucht' : 'abgelehnt'}.` : `${ids.length} Vorgänge sind ${gebucht ? 'gebucht' : 'abgelehnt'}.`,
      undo: () => void zuruecknehmen(rueckgaengig),
    })
  }

  async function zuruecknehmen(rueckgaengig: EingangRueckgaengig) {
    try {
      await undo.mutateAsync(rueckgaengig)
      const anzahl = rueckgaengig.vorgangIds.length
      toast({ text: anzahl === 1 ? 'Rückgängig gemacht – der Vorgang wartet wieder.' : `Rückgängig gemacht – ${anzahl} Vorgänge warten wieder.` })
      if (!gemountet.current) return
      fokus.current = 'detail'
      await oeffnen(rueckgaengig.vorgangIds[0])
    } catch (error) {
      toast({ text: alsFehler(error).message })
    }
  }

  function titelVon(ids: readonly string[]): string {
    return order.find((vorgang) => vorgang.id === ids[0])?.titel ?? ''
  }

  async function bestaetigen(ids: readonly string[], aktion: Laufend['aktion'], eingabe?: BuchungEingabe) {
    if (beschaeftigt || ids.length === 0) return
    const fehlerKey = aktion.startsWith('auswahl') ? auswahlFehler : (aktuell?.id ?? auswahlFehler)

    // Corrections made before go along; an incomplete one stops before anything is booked.
    const geaendert: Record<string, BuchungEingabe> = {}
    for (const id of ids) {
      const vorgang = order.find((entry) => entry.id === id)
      const korrektur = korrekturen[id]
      if (eingabe && id === aktuell?.id) geaendert[id] = eingabe
      else if (vorgang && korrektur) {
        const korrigiert = eingabeMitKorrektur(vorgang.vorschlag, korrektur)
        if (!korrigiert) {
          setFehler((current) => ({
            ...current,
            [fehlerKey]: { status: 400, message: `Die Korrektur von „${vorgang.titel}“ ist unvollständig. Bitte diesen Vorgang öffnen und ergänzen.`, details: [], vorgangIds: [id] },
          }))
          return
        }
        geaendert[id] = korrigiert
      }
    }

    setLaufend({ aktion, vorgang: aktuell })
    setFehler((current) => ohne(current, [fehlerKey]))
    try {
      const rueckgaengig = await confirm.mutateAsync({ vorgangIds: ids, geaendert })
      await danach(ids, rueckgaengig, titelVon(ids))
    } catch (error) {
      setFehler((current) => ({ ...current, [fehlerKey]: alsFehler(error) }))
      setLaufend(undefined)
    }
  }

  async function ablehnen(ids: readonly string[], aktion: Laufend['aktion']) {
    if (beschaeftigt || ids.length === 0) return
    const fehlerKey = aktion.startsWith('auswahl') ? auswahlFehler : (aktuell?.id ?? auswahlFehler)
    setLaufend({ aktion, vorgang: aktuell })
    try {
      const rueckgaengig = await reject.mutateAsync(ids)
      await danach(ids, rueckgaengig, titelVon(ids))
    } catch (error) {
      setFehler((current) => ({ ...current, [fehlerKey]: alsFehler(error) }))
      setLaufend(undefined)
    }
  }

  function aktuellBestaetigen() {
    if (!aktuell) return
    if (korrekturen[aktuell.id]) {
      // The correction form checks its fields first and then confirms with them.
      const form = document.getElementById(`korrektur-${aktuell.id}`)
      if (form instanceof HTMLFormElement) form.requestSubmit()
    } else {
      void bestaetigen([aktuell.id], 'bestaetigen')
    }
  }

  function korrigieren(vorgang: Eingangsvorgang, betrag: boolean) {
    setKorrekturen((current) => (current[vorgang.id] ? current : { ...current, [vorgang.id]: korrekturAus(vorgang.vorschlag) }))
    if (betrag) setBetragFokus((current) => ({ vorgangId: vorgang.id, mal: (current?.mal ?? 0) + 1 }))
  }

  // --- Keys ---------------------------------------------------------------------------------------

  const detailBereit = aktuell !== undefined && stammdaten.data !== undefined
  useHotkey('Enter', aktuellBestaetigen, { enabled: detailBereit && !beschaeftigt })
  useHotkey('Shift+Enter', () => void bestaetigen(gruppeSicher.map((vorgang) => vorgang.id), 'gruppe'), {
    enabled: detailBereit && !beschaeftigt && gruppeSicher.length > 1,
  })
  useHotkey('j', () => blaettern(1), { enabled: detailBereit })
  useHotkey('k', () => blaettern(-1), { enabled: detailBereit })
  useHotkey('Escape', () => void oeffnen(undefined), { enabled: !breit && gewaehlt !== undefined })

  // --- Page ---------------------------------------------------------------------------------------

  const geladen = eingang.data !== undefined && stammdaten.data !== undefined
  const vorgangAufHandy = !breit && aktuell !== undefined

  const liste = stammdaten.data ? (
    <VorgangListe
      order={order}
      stammdaten={stammdaten.data}
      korrekturen={korrekturen}
      aktuellId={breit ? aktuell?.id : undefined}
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
    />
  ) : null

  const detail =
    aktuell && stammdaten.data ? (
      <VorgangDetail
        key={aktuell.id}
        vorgang={aktuell}
        nummer={nummer}
        anzahl={order.length}
        breit={breit}
        stammdaten={stammdaten.data}
        meldezeitraeume={meldezeitraeume.data ?? []}
        gruppe={gruppeSicher}
        korrektur={korrekturen[aktuell.id]}
        betragFokus={betragFokus}
        fehler={fehler[aktuell.id]}
        laufend={laufend && !laufend.aktion.startsWith('auswahl') ? (laufend.aktion as Aktion) : undefined}
        headingRef={detailHeading}
        onBestaetigen={(eingabe) => void bestaetigen([aktuell.id], 'bestaetigen', eingabe)}
        onGruppeBestaetigen={() => void bestaetigen(gruppeSicher.map((vorgang) => vorgang.id), 'gruppe')}
        onAblehnen={() => void ablehnen([aktuell.id], 'ablehnen')}
        onKorrigieren={(betrag) => korrigieren(aktuell, betrag ?? false)}
        onKorrekturChange={(korrektur) => setKorrekturen((current) => ({ ...current, [aktuell.id]: korrektur }))}
        onVerwerfen={() => {
          setKorrekturen((current) => ohne(current, [aktuell.id]))
          setFehler((current) => ohne(current, [aktuell.id]))
        }}
        onZurListe={() => {
          fokus.current = 'liste'
          void oeffnen(undefined)
        }}
      />
    ) : null

  return (
    <>
      <PrototypeNotice />
      {vorgangAufHandy ? null : (
        <PageHeader
          title="Eingang"
          lead={
            <>
              {eingang.data ? (order.length === 1 ? 'Ein Vorgang wartet. ' : order.length > 1 ? `${order.length} Vorgänge warten. ` : '') : ''}
              Vorbereitet aus E-Mails, Zeilen vom Bankkonto und Fotos; gebucht wird erst, was hier bestätigt ist.
            </>
          }
        />
      )}

      {schonErledigt ? (
        <Notice className="mt-6">
          „{schonErledigt.titel}“ ist schon {schonErledigt.status === 'Bestaetigt' ? 'gebucht' : 'abgelehnt'}.{' '}
          {schonErledigt.buchungId ? (
            <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: schonErledigt.buchungId }}>
              Buchung ansehen
            </Link>
          ) : null}
        </Notice>
      ) : null}

      {eingang.isError || stammdaten.isError ? (
        <Notice kind="error" className="mt-8">
          Der Eingang lässt sich gerade nicht laden. Bitte die Seite neu laden.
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
        <div className={vorgangAufHandy ? undefined : 'mt-8'}>{vorgangAufHandy ? detail : liste}</div>
      )}
    </>
  )
}
