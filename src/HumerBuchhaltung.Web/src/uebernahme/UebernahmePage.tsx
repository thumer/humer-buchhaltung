import { Link, useNavigate } from '@tanstack/react-router'
import { useEffect, useRef, useState, type RefObject } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { usePruefen, type UebernahmeDatei, type UebernahmeErgebnis, type UebernahmeProbe } from '../api/uebernahme.ts'
import { parseJahr, useJahr, useMandantId } from '../app/mandantContext.ts'
import { useSession } from '../auth/session.tsx'
import { buttonLook, TextButton } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatCount } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { DateiWahl } from './DateiWahl.tsx'
import { Probelauf } from './Probelauf.tsx'
import { Vergleich } from './Vergleich.tsx'
import { Zuordnen } from './Zuordnen.tsx'

/** Where the page stands: a file is to be chosen (perhaps after an Übernahme), or a trial run is shown. */
type Stand =
  | { schritt: 'wahl'; fehler: readonly string[]; ergebnis: UebernahmeErgebnis | null }
  | { schritt: 'probe'; datei: UebernahmeDatei; name: string; probe: UebernahmeProbe }

/**
 * The Übernahme of the bisherige Excel-Mappen: choose the file of the local tool, look at the trial
 * run, assign partners and Anlagen, take it over as Vorschläge – and below, always, the comparison
 * of the year per quarter.
 */
export function UebernahmePage() {
  const mandantId = useMandantId()
  // Another Mandant starts afresh; another year only changes the comparison.
  return <Uebernahme key={mandantId} mandantId={mandantId} />
}

function Uebernahme({ mandantId }: { mandantId: string }) {
  const jahr = useJahr()
  const navigate = useNavigate()
  // The invented example file is offered only in demo mode, which the server reports with the session.
  const { session } = useSession()
  const demo = session.status === 'signedIn' && session.demoMode
  const pruefen = usePruefen(mandantId)
  const [stand, setStand] = useState<Stand>({ schritt: 'wahl', fehler: [], ergebnis: null })
  const [ersetzen, setErsetzen] = useState<ReadonlySet<string>>(new Set())
  const [fehlerErsetzen, setFehlerErsetzen] = useState<readonly string[]>([])
  const ergebnisRef = useRef<HTMLHeadingElement>(null)
  const probeRef = useRef<HTMLHeadingElement>(null)

  const ergebnis = stand.schritt === 'wahl' ? stand.ergebnis : null
  useEffect(() => {
    if (ergebnis) ergebnisRef.current?.focus()
  }, [ergebnis])

  const probeGezeigt = stand.schritt === 'probe' ? stand.probe : null
  useEffect(() => {
    if (probeGezeigt) probeRef.current?.focus()
  }, [probeGezeigt])

  /** The comparison shows the year of the file: the address says so, and the year switcher with it. */
  function jahrZeigen(dateiJahr: number) {
    if (dateiJahr === jahr || parseJahr(dateiJahr) === undefined) return
    void navigate({ to: '.', search: (previous: Record<string, unknown>) => ({ ...previous, jahr: dateiJahr }), replace: true } as never)
  }

  async function probelauf(datei: UebernahmeDatei, name: string) {
    setStand({ schritt: 'wahl', fehler: [], ergebnis: null })
    try {
      const probe = await pruefen.mutateAsync(datei)
      setErsetzen(new Set())
      setFehlerErsetzen([])
      setStand({ schritt: 'probe', datei, name, probe })
      jahrZeigen(probe.jahr)
    } catch (error) {
      const saetze = error instanceof ApiError ? Object.values(error.fieldErrors).flat() : []
      setStand({ schritt: 'wahl', fehler: saetze.length > 0 ? saetze : [errorText(error, 'Der Probelauf ist nicht gelungen. Bitte noch einmal versuchen.')], ergebnis: null })
    }
  }

  return (
    <>
      <PageHeader
        title="Übernahme"
        lead="Bringt die bisherigen Excel-Mappen eines Jahres herein. Die Datei dazu schreibt das Werkzeug hb-uebernahme am eigenen Rechner. Gebucht wird dabei nichts: Jede Zeile wird ein Vorschlag im Eingang und zählt erst, wenn sie dort bestätigt ist."
      />

      {ergebnis ? <ErgebnisAnzeige ergebnis={ergebnis} mandantId={mandantId} headingRef={ergebnisRef} /> : null}

      <Section title="Datei wählen">
        {stand.schritt === 'probe' ? (
          <Card className="flex flex-wrap items-center justify-between gap-x-6 gap-y-2 p-4">
            <span className="min-w-0 [overflow-wrap:anywhere]">
              <span className="font-semibold">{stand.name}</span> <span className="text-ink-muted">· Jahr {stand.probe.jahr}</span>
            </span>
            <TextButton onClick={() => setStand({ schritt: 'wahl', fehler: [], ergebnis: null })}>Andere Datei wählen</TextButton>
          </Card>
        ) : (
          <Card className="p-4 sm:p-6">
            <DateiWahl demo={demo} laeuft={pruefen.isPending} fehler={stand.fehler} onGelesen={(datei, name) => void probelauf(datei, name)} />
          </Card>
        )}
      </Section>

      {stand.schritt === 'probe' ? (
        <>
          <section className="mt-10">
            <h2 ref={probeRef} tabIndex={-1} className="scroll-mt-24">
              Probelauf {stand.probe.jahr}
            </h2>
            <div className="mt-4">
              <Probelauf
                probe={stand.probe}
                ersetzen={ersetzen}
                fehlerErsetzen={fehlerErsetzen}
                onErsetzenChange={(key, wert) =>
                  setErsetzen((bisher) => {
                    const neu = new Set(bisher)
                    if (wert) neu.add(key)
                    else neu.delete(key)
                    return neu
                  })
                }
              />
            </div>
          </section>

          <Section title="Zuordnen und übernehmen">
            <Card className="p-4 sm:p-6">
              <Zuordnen
                key={stand.probe.dateiPruefsumme}
                mandantId={mandantId}
                datei={stand.datei}
                probe={stand.probe}
                ersetzen={ersetzen}
                onFehlerErsetzen={setFehlerErsetzen}
                onFertig={(neu) => setStand({ schritt: 'wahl', fehler: [], ergebnis: neu })}
              />
            </Card>
          </Section>
        </>
      ) : null}

      <Section
        title={`Vergleich je Quartal ${jahr}`}
        lead="Die Summen der Mappe neben den bestätigten Buchungen und der UVA. Offene Vorschläge zählen noch nicht mit; ein anderes Jahr ist oben rechts zu wählen."
      >
        <Vergleich mandantId={mandantId} jahr={jahr} />
      </Section>
    </>
  )
}

function ErgebnisAnzeige({ ergebnis, mandantId, headingRef }: { ergebnis: UebernahmeErgebnis; mandantId: string; headingRef: RefObject<HTMLHeadingElement | null> }) {
  const uebrige = [
    ergebnis.schonUebernommen > 0 ? `${formatCount(ergebnis.schonUebernommen, 'Zeile war', 'Zeilen waren')} schon übernommen` : null,
    ergebnis.geaendert > 0 ? `${formatCount(ergebnis.geaendert, 'Zeile ist', 'Zeilen sind')} seit der letzten Übernahme geändert` : null,
    ergebnis.nichtUebernommen > 0 ? `${formatCount(ergebnis.nichtUebernommen, 'Zeile wird', 'Zeilen werden')} nicht übernommen` : null,
  ].filter(Boolean)

  return (
    <Card className="mt-8 grid justify-items-start gap-3 p-4 sm:p-6">
      <h2 ref={headingRef} tabIndex={-1} className="scroll-mt-24">
        Übernommen
      </h2>
      <Notice kind="success" className="w-full">
        <span className="block">
          {ergebnis.eingereicht === 1 ? 'Ein Vorschlag liegt' : `${ergebnis.eingereicht} Vorschläge liegen`} jetzt im Eingang
          {ergebnis.ersetzt > 0 ? (ergebnis.ersetzt === 1 ? ', einer davon ersetzt einen bisherigen' : `, ${ergebnis.ersetzt} davon ersetzen bisherige`) : ''}. Gebucht ist erst, was dort bestätigt wird.
        </span>
        {uebrige.length > 0 ? <span className="mt-1 block">{uebrige.join('; ')}.</span> : null}
        {ergebnis.neuePartner.length > 0 ? <span className="mt-1 block">Neu angelegte Geschäftspartner: {ergebnis.neuePartner.join(', ')}.</span> : null}
      </Notice>
      <Link to="/m/$mandantId/eingang" params={{ mandantId }} className={buttonLook()}>
        Zum Eingang
      </Link>
    </Card>
  )
}
