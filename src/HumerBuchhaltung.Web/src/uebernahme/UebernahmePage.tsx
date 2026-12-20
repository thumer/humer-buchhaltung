import { Link, useNavigate } from '@tanstack/react-router'
import { useEffect, useRef, useState, type RefObject } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { usePruefen, type UebernahmeDatei, type UebernahmeErgebnis, type UebernahmeProbe } from '../api/uebernahme.ts'
import { parseJahr, useJahr, useMandantId } from '../app/mandantContext.ts'
import { useSession } from '../auth/session.tsx'
import { buttonLook, TextButton } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatCount } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { DateiWahl } from './DateiWahl.tsx'
import { Probelauf, type Gewaehlt } from './Probelauf.tsx'
import { Vergleich } from './Vergleich.tsx'
import { Zuordnen } from './Zuordnen.tsx'

/** Where the page stands: a file is to be chosen (perhaps after an Übernahme), or a trial run is shown. */
type Stand =
  | { schritt: 'wahl'; fehler: readonly string[]; ergebnis: UebernahmeErgebnis | null }
  | { schritt: 'probe'; datei: UebernahmeDatei; name: string; probe: UebernahmeProbe }

const nichtsGewaehlt: Gewaehlt = { ersetzen: new Set(), erneut: new Set() }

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
  const [gewaehlt, setGewaehlt] = useState<Gewaehlt>(nichtsGewaehlt)
  const [fehlerWahl, setFehlerWahl] = useState<readonly string[]>([])
  const [hilfeOffen, setHilfeOffen] = useState(false)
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
      setGewaehlt(nichtsGewaehlt)
      setFehlerWahl([])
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

      <div className="mt-4">
        <Disclosure label="So geht die Übernahme" open={hilfeOffen} onOpenChange={setHilfeOffen}>
          <ul className="grid max-w-prose list-disc gap-2 pl-5 text-[0.9375rem]">
            <li>Die Datei wählen, den Probelauf ansehen, Partner und Anlagen zuordnen, übernehmen. Dieselbe Mappe lässt sich nach Änderungen jederzeit wieder übernehmen; schon Übernommenes kommt nicht doppelt.</li>
            <li>
              Zuerst alle Vorschläge eines Quartals im Eingang bestätigen, dann das Quartal melden. Eine Zeile, die erst danach bestätigt wird, zählt trotzdem dort; die Seite „UVA“
              zeigt sie als Unterschied zur Meldung, bis eine Berichtigung sie enthält.
            </li>
            <li>
              Soll eine Zeile in der Mappe nicht mehr zählen, die Zeile besser leeren als löschen. Löschen verschiebt alle Zeilen darunter; das Werkzeug erkennt das, aber Leeren ist
              sicherer.
            </li>
            <li>
              Stand eine Zeile im falschen Quartal und wurde sie erst danach in der Mappe berichtigt: die Buchung auf ihr richtiges Datum ändern. Die Meldung behält ihre Werte; die Seite
              „UVA“ zeigt in beiden Quartalen den Unterschied, den eine Berichtigung meldet.
            </li>
          </ul>
        </Disclosure>
      </div>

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
                gewaehlt={gewaehlt}
                fehler={fehlerWahl}
                onWahl={(wahl, key, an) =>
                  setGewaehlt((bisher) => {
                    const neu = new Set(bisher[wahl])
                    if (an) neu.add(key)
                    else neu.delete(key)
                    return { ...bisher, [wahl]: neu }
                  })
                }
              />
            </div>
          </section>

          {/* The same file as last time, with nothing to tick: the trial run has said so; there is nothing to assign. */}
          {stand.probe.speichert || stand.probe.quartale.some((quartal) => quartal.zeilen.some((zeile) => zeile.ersetzbar || zeile.erneut)) ? (
            <Section title="Zuordnen und übernehmen">
              <Card className="p-4 sm:p-6">
                <Zuordnen
                  key={stand.probe.dateiPruefsumme}
                  mandantId={mandantId}
                  datei={stand.datei}
                  probe={stand.probe}
                  gewaehlt={gewaehlt}
                  onFehlerWahl={setFehlerWahl}
                  onFertig={(neu) => setStand({ schritt: 'wahl', fehler: [], ergebnis: neu })}
                />
              </Card>
            </Section>
          ) : null}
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
  // Only what happened is listed; every part on its own, so that any combination reads right.
  const imEingang = ergebnis.eingereicht + ergebnis.ersetzt + ergebnis.erneut
  const teile = [
    ergebnis.eingereicht > 0 ? `${formatCount(ergebnis.eingereicht, 'neue Zeile', 'neue Zeilen')} als Vorschlag im Eingang` : null,
    ergebnis.ersetzt > 0 ? `${formatCount(ergebnis.ersetzt, 'Vorschlag', 'Vorschläge')} im Eingang durch die geänderte Zeile ersetzt` : null,
    ergebnis.erneut > 0 ? `${formatCount(ergebnis.erneut, 'Zeile', 'Zeilen')} noch einmal übernommen` : null,
    ergebnis.verschoben > 0 ? `${formatCount(ergebnis.verschoben, 'verschobene Zeile', 'verschobene Zeilen')} unter der neuen Stelle geführt` : null,
    ergebnis.nichtMehrInDerMappe > 0
      ? ergebnis.nichtMehrInDerMappe === 1
        ? '1 früher übernommene Zeile steht nicht mehr in der Mappe; von selbst ändert sich an ihr nichts'
        : `${ergebnis.nichtMehrInDerMappe} früher übernommene Zeilen stehen nicht mehr in der Mappe; von selbst ändert sich an ihnen nichts`
      : null,
    ergebnis.neuePartner.length > 0 ? `${ergebnis.neuePartner.length === 1 ? 'neu angelegter Geschäftspartner' : 'neu angelegte Geschäftspartner'}: ${ergebnis.neuePartner.join(', ')}` : null,
  ].filter((teil): teil is string => teil !== null)

  return (
    <Card className="mt-8 grid justify-items-start gap-3 p-4 sm:p-6">
      <h2 ref={headingRef} tabIndex={-1} className="scroll-mt-24">
        Übernommen
      </h2>
      <Notice kind="success" className="w-full">
        {imEingang > 0
          ? 'Gespeichert. Gebucht ist erst, was im Eingang bestätigt wird.'
          : 'Gespeichert. Neue Vorschläge gibt es keine; die Summen dieser Mappe zählen jetzt im Vergleich.'}
      </Notice>
      {teile.length > 0 ? (
        <ul className="grid list-disc gap-1 pl-5 [overflow-wrap:anywhere]">
          {teile.map((teil) => (
            <li key={teil}>{teil.charAt(0).toUpperCase() + teil.slice(1)}.</li>
          ))}
        </ul>
      ) : null}
      {imEingang > 0 ? (
        <Link to="/m/$mandantId/eingang" params={{ mandantId }} className={buttonLook()}>
          Zum Eingang
        </Link>
      ) : null}
    </Card>
  )
}
