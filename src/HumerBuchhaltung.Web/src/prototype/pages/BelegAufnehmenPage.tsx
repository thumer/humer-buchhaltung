import { Camera, CircleCheck, FileText, RotateCcw, Send } from 'lucide-react'
import { useEffect, useId, useRef, useState } from 'react'
import { errorText } from '../../api/queries.ts'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { FilePicker } from '../../ui/FilePicker.tsx'
import { formatBytes } from '../../ui/format.ts'
import { Card, PageHeader } from '../../ui/Layout.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import type { Eingangsvorgang } from '../model.ts'
import { useAddFotoBeleg } from '../queries.ts'
import { ZuletztGeschickt } from './beleg-aufnehmen/ZuletztGeschickt.tsx'

/** A file chosen and shown, not yet sent. Only a picture gets an address to show it. */
interface Auswahl {
  datei: File
  bildUrl?: string
}

/**
 * Photographing a Beleg with the phone and sending it to the Eingang, in two steps: take or
 * choose the photo (or a PDF), then send it. What was sent lately is listed below with its state.
 */
export function BelegAufnehmenPage() {
  const mandantId = useMandantId()
  const senden = useAddFotoBeleg(mandantId)
  const [auswahl, setAuswahl] = useState<Auswahl>()
  const [geschickt, setGeschickt] = useState<Eingangsvorgang>()
  // Whether the picker should take the focus when it appears: only after the person came back to it.
  const [fokusAufAuswahl, setFokusAufAuswahl] = useState(false)

  // The address of a picture shown but not sent. Once sent, the Eingang shows the picture by this
  // address, so it must stay valid; until then it is freed as soon as it is no longer shown.
  const offeneBildUrl = useRef<string | undefined>(undefined)
  function freigeben() {
    if (offeneBildUrl.current) URL.revokeObjectURL(offeneBildUrl.current)
    offeneBildUrl.current = undefined
  }
  useEffect(
    () => () => {
      if (offeneBildUrl.current) URL.revokeObjectURL(offeneBildUrl.current)
    },
    [],
  )

  function waehlen(dateien: File[]) {
    const datei = dateien[0]
    if (!datei) return
    freigeben()
    const bildUrl = datei.type.startsWith('image/') ? URL.createObjectURL(datei) : undefined
    offeneBildUrl.current = bildUrl
    senden.reset()
    setGeschickt(undefined)
    setAuswahl({ datei, bildUrl })
  }

  function verwerfen() {
    freigeben()
    senden.reset()
    setAuswahl(undefined)
    setFokusAufAuswahl(true)
  }

  function abschicken() {
    if (!auswahl || senden.isPending) return
    // Handed over now, so that leaving the page while it is being sent does not break the picture in the Eingang.
    offeneBildUrl.current = undefined
    senden.mutate(auswahl.bildUrl, {
      onSuccess: (vorgang) => {
        setAuswahl(undefined)
        setGeschickt(vorgang)
      },
      onError: () => {
        offeneBildUrl.current = auswahl.bildUrl
      },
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
        ) : auswahl ? (
          <Vorschau auswahl={auswahl} sendet={senden.isPending} fehler={senden.error} onAbschicken={abschicken} onVerwerfen={verwerfen} />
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
  auswahl,
  sendet,
  fehler,
  onAbschicken,
  onVerwerfen,
}: {
  auswahl: Auswahl
  sendet: boolean
  fehler: Error | null
  onAbschicken: () => void
  onVerwerfen: () => void
}) {
  const bereich = useRef<HTMLElement>(null)

  // On a phone the step starts below the page heading: if the button is out of sight, show the
  // step from the top, with picture and button in view. A picture has its height once it loaded.
  useEffect(() => {
    if (!auswahl.bildUrl) zeigeGanz(bereich.current)
  }, [auswahl.bildUrl])

  return (
    <section ref={bereich} className="grid scroll-mt-20 gap-4">
      <SchrittKopf nummer={2} titel="Passt es? Dann abschicken" />
      {auswahl.bildUrl ? (
        <img
          src={auswahl.bildUrl}
          alt={`Vorschau: ${auswahl.datei.name}`}
          onLoad={() => zeigeGanz(bereich.current)}
          className="max-h-[50dvh] w-full rounded-card border border-line bg-sunken object-contain"
        />
      ) : (
        <Card className="flex items-center gap-3 px-4 py-4">
          <FileText aria-hidden="true" className="size-8 shrink-0 text-accent" />
          <span className="grid min-w-0">
            <span className="truncate font-semibold">{auswahl.datei.name}</span>
            <span className="text-sm text-ink-muted tabular-nums">PDF · {formatBytes(auswahl.datei.size)}</span>
          </span>
        </Card>
      )}
      <p className="text-ink-muted">
        {auswahl.bildUrl ? 'Sind Betrag, Datum und Aussteller lesbar? Sonst lieber noch einmal aufnehmen.' : 'Ist das der richtige Beleg? Sonst einen anderen wählen.'}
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
          {auswahl.bildUrl ? 'Neu aufnehmen' : 'Anderen wählen'}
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
