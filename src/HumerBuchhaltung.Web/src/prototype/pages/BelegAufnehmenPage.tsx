import { Camera, CircleCheck, RotateCcw, Send } from 'lucide-react'
import { useEffect, useId, useRef, useState } from 'react'
import { errorText } from '../../api/queries.ts'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { FilePicker } from '../../ui/FilePicker.tsx'
import { Card, PageHeader } from '../../ui/Layout.tsx'
import { BelegDateiPreview } from '../components/BelegPreview.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import { useLokaleDatei } from '../components/useLokaleDatei.ts'
import type { BelegDatei, Eingangsvorgang } from '../model.ts'
import { useAddFotoBeleg } from '../queries.ts'
import { ZuletztGeschickt } from './beleg-aufnehmen/ZuletztGeschickt.tsx'

/**
 * Photographing a Beleg with the phone and sending it to the Eingang, in two steps: take or
 * choose the photo (or a PDF), then send it. What was sent lately is listed below with its state.
 */
export function BelegAufnehmenPage() {
  const mandantId = useMandantId()
  const senden = useAddFotoBeleg(mandantId)
  const lokal = useLokaleDatei()
  const [geschickt, setGeschickt] = useState<Eingangsvorgang>()
  // Whether the picker should take the focus when it appears: only after the person came back to it.
  const [fokusAufAuswahl, setFokusAufAuswahl] = useState(false)

  function waehlen(dateien: File[]) {
    const datei = dateien[0]
    if (!datei) return
    lokal.waehlen(datei)
    senden.reset()
    setGeschickt(undefined)
  }

  function verwerfen() {
    lokal.waehlen(null)
    senden.reset()
    setFokusAufAuswahl(true)
  }

  function abschicken() {
    if (senden.isPending) return
    // Handed over now, so that leaving the page while it is being sent does not break the file in the Eingang.
    const datei = lokal.abgeben()
    if (!datei) return
    senden.mutate(datei, {
      onSuccess: (vorgang) => {
        lokal.waehlen(null)
        setGeschickt(vorgang)
      },
      onError: lokal.zuruecknehmen,
    })
  }

  function nochEinen() {
    setGeschickt(undefined)
    setFokusAufAuswahl(true)
  }

  return (
    <>
      <PrototypeNotice />
      <PageHeader title="Beleg aufnehmen" lead="Fotografieren und abschicken. Geprüft und gebucht wird später, in Ruhe am Schreibtisch." />

      <div className="mt-8 max-w-xl">
        {geschickt ? (
          <Bestaetigung vorgang={geschickt} onNochEinen={nochEinen} />
        ) : lokal.datei ? (
          <Vorschau datei={lokal.datei} sendet={senden.isPending} fehler={senden.error} onAbschicken={abschicken} onVerwerfen={verwerfen} />
        ) : (
          <Aufnahme fokus={fokusAufAuswahl} onDateien={waehlen} />
        )}
        <ZuletztGeschickt />
      </div>
    </>
  )
}

/** A step's position and heading: "Schritt 1 von 2 – Foto aufnehmen". */
function SchrittKopf({ nummer, titel }: { nummer: 1 | 2; titel: string }) {
  return (
    <div>
      <p className="text-sm font-semibold text-ink-muted">Schritt {nummer} von 2</p>
      <h2 className="mt-0.5">{titel}</h2>
    </div>
  )
}

function Aufnahme({ fokus, onDateien }: { fokus: boolean; onDateien: (dateien: File[]) => void }) {
  const pickerId = useId()

  // Back from a sent or discarded photo, the focus goes where the next one is taken.
  useEffect(() => {
    if (fokus) document.getElementById(pickerId)?.focus()
  }, [fokus, pickerId])

  return (
    <section className="grid gap-4">
      <SchrittKopf nummer={1} titel="Foto aufnehmen" />
      <FilePicker
        id={pickerId}
        label="Foto oder PDF des Belegs"
        accept="image/*,application/pdf"
        acceptText="Foto oder PDF"
        capture="environment"
        hint="Am Handy öffnet sich die Kamera. Den ganzen Beleg aufs Bild nehmen, gerade und gut beleuchtet."
        onFiles={onDateien}
      />
    </section>
  )
}

/** Scrolls an element to the top of the window when its end is out of sight. */
function zeigeGanz(element: HTMLElement | null) {
  if (element && element.getBoundingClientRect().bottom > window.innerHeight) element.scrollIntoView({ block: 'start' })
}

function Vorschau({
  datei,
  sendet,
  fehler,
  onAbschicken,
  onVerwerfen,
}: {
  datei: BelegDatei
  sendet: boolean
  fehler: Error | null
  onAbschicken: () => void
  onVerwerfen: () => void
}) {
  const bereich = useRef<HTMLElement>(null)
  const bild = datei.medientyp.startsWith('image/')

  // On a phone the step starts below the page heading: if the button is out of sight, show the
  // step from the top, with the file and the button in view. A picture has its height once it loaded.
  useEffect(() => {
    const element = bereich.current
    const img = element?.querySelector('img')
    if (img && !img.complete) img.addEventListener('load', () => zeigeGanz(element), { once: true })
    else zeigeGanz(element ?? null)
  }, [datei.url])

  return (
    <section ref={bereich} className="grid scroll-mt-20 gap-4">
      <SchrittKopf nummer={2} titel="Passt es? Dann abschicken" />
      <BelegDateiPreview datei={datei} />
      <p className="text-ink-muted">
        {bild ? 'Sind Betrag, Datum und Aussteller lesbar? Sonst lieber noch einmal aufnehmen.' : 'Ist das der richtige Beleg? Sonst einen anderen wählen.'}
      </p>
      {fehler ? <Notice kind="error">{errorText(fehler, 'Das Abschicken hat nicht funktioniert. Bitte noch einmal versuchen.')}</Notice> : null}
      {/* The main action first, so that reading, tab and thumb order agree on a phone as on a desktop. */}
      <div className="flex flex-wrap gap-2 max-sm:flex-col max-sm:[&>button]:w-full">
        {/* The step before is gone once a file is chosen; the focus continues here. */}
        {/* Not disabled while sending: it keeps the focus, in case sending fails and is tried again. */}
        <Button variant="primary" onClick={onAbschicken} aria-disabled={sendet || undefined} autoFocus>
          <Send aria-hidden="true" className="size-5" />
          {sendet ? 'Wird abgeschickt …' : 'Abschicken'}
        </Button>
        <Button onClick={onVerwerfen} disabled={sendet}>
          <RotateCcw aria-hidden="true" className="size-5" />
          {bild ? 'Neu aufnehmen' : 'Anderen wählen'}
        </Button>
      </div>
    </section>
  )
}

function Bestaetigung({ vorgang, onNochEinen }: { vorgang: Eingangsvorgang; onNochEinen: () => void }) {
  const titelId = useId()

  // The button that was pressed is gone: the focus moves to the confirmation, which is read out.
  useEffect(() => {
    document.getElementById(titelId)?.focus()
  }, [titelId])

  return (
    <Card className="px-5 py-6 sm:px-7">
      <div className="flex items-start gap-4">
        <span aria-hidden="true" className="grid size-11 shrink-0 place-items-center rounded-full bg-accent-soft text-accent">
          <CircleCheck className="size-6" />
        </span>
        <div className="min-w-0">
          {/* Takes the focus only to be read out; a heading is nothing to operate, so it shows no frame. */}
          <h2 id={titelId} tabIndex={-1} className="outline-none">
            Liegt im Eingang
          </h2>
          <p className="mt-1 text-ink-muted">
            „{vorgang.titel}“ wartet dort auf die Prüfung. Dabei werden Geschäftspartner, Betrag und Kategorie ergänzt; erst dann wird gebucht.
          </p>
        </div>
      </div>
      <Button variant="primary" className="mt-6 max-sm:w-full" onClick={onNochEinen}>
        <Camera aria-hidden="true" className="size-5" />
        Noch einen aufnehmen
      </Button>
    </Card>
  )
}
