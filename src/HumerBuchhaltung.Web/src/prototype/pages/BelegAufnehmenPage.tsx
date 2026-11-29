import { Camera, CircleCheck, Copy, RotateCcw, Send } from 'lucide-react'
import { useEffect, useId, useRef, useState } from 'react'
import { belegAccept, useUploadBeleg, type BelegUploadResult } from '../../api/belege.ts'
import { errorText } from '../../api/queries.ts'
import { useMandantId } from '../../app/mandantContext.ts'
import { uploadSatz } from '../../belege/belegTexte.ts'
import { Fortschritt } from '../../belege/Fortschritt.tsx'
import { Button } from '../../ui/Button.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { FilePicker } from '../../ui/FilePicker.tsx'
import { Card, PageHeader } from '../../ui/Layout.tsx'
import { BelegDateiPreview } from '../components/BelegPreview.tsx'
import { ZuletztGeschickt } from './beleg-aufnehmen/ZuletztGeschickt.tsx'

/** The file chosen or photographed, shown through a blob: address of this browser until it is sent. */
interface Gewaehlt {
  file: File
  url: string
}

/**
 * Photographing a Beleg with the phone and sending it, in two steps: take or choose the photo (or
 * a PDF), then send it. The server stores it as a Beleg that waits for the Belegprüfung; the same
 * file sent again is recognised and not stored twice. What was sent lately is listed below with
 * its state.
 */
export function BelegAufnehmenPage() {
  const mandantId = useMandantId()
  const senden = useUploadBeleg(mandantId)
  const [gewaehlt, setGewaehlt] = useState<Gewaehlt | null>(null)
  const [anteil, setAnteil] = useState(0)
  const [geschickt, setGeschickt] = useState<BelegUploadResult>()
  // Whether the picker should take the focus when it appears: only after the person came back to it.
  const [fokusAufAuswahl, setFokusAufAuswahl] = useState(false)
  // The blob: address this page owns; freed when another file is chosen and when the page goes.
  const adresse = useRef<string | null>(null)

  useEffect(
    () => () => {
      if (adresse.current) URL.revokeObjectURL(adresse.current)
    },
    [],
  )

  function zeigen(file: File | null) {
    if (adresse.current) URL.revokeObjectURL(adresse.current)
    const neu = file ? { file, url: URL.createObjectURL(file) } : null
    adresse.current = neu?.url ?? null
    setGewaehlt(neu)
  }

  function waehlen(dateien: File[]) {
    const datei = dateien[0]
    if (!datei) return
    zeigen(datei)
    senden.reset()
    setGeschickt(undefined)
  }

  function verwerfen() {
    zeigen(null)
    senden.reset()
    setFokusAufAuswahl(true)
  }

  function abschicken() {
    if (senden.isPending || !gewaehlt) return
    setAnteil(0)
    const { file } = gewaehlt
    senden.mutate(
      { file, herkunft: file.type.startsWith('image/') ? 'Foto' : 'Upload', onProgress: setAnteil },
      {
        onSuccess: (ergebnis) => {
          zeigen(null)
          setGeschickt(ergebnis)
        },
      },
    )
  }

  function nochEinen() {
    setGeschickt(undefined)
    setFokusAufAuswahl(true)
  }

  return (
    <>
      <PageHeader title="Beleg aufnehmen" lead="Fotografieren und abschicken. Geprüft und gebucht wird später, in Ruhe am Schreibtisch." />

      <div className="mt-8 max-w-xl">
        {geschickt ? (
          <Bestaetigung ergebnis={geschickt} onNochEinen={nochEinen} />
        ) : gewaehlt ? (
          <Vorschau
            gewaehlt={gewaehlt}
            sendet={senden.isPending}
            anteil={anteil}
            fehler={senden.error}
            onAbschicken={abschicken}
            onVerwerfen={verwerfen}
          />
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
        // Only what the server keeps: an iPhone then sends its photo as JPEG instead of HEIC.
        accept={belegAccept}
        acceptText="Foto (JPEG, PNG, WebP) oder PDF"
        capture="environment"
        hint="Am Handy öffnet sich die Kamera. Den ganzen Beleg aufs Bild nehmen, gerade und gut beleuchtet. Bis 25 MB."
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
  gewaehlt,
  sendet,
  anteil,
  fehler,
  onAbschicken,
  onVerwerfen,
}: {
  gewaehlt: Gewaehlt
  sendet: boolean
  anteil: number
  fehler: Error | null
  onAbschicken: () => void
  onVerwerfen: () => void
}) {
  const bereich = useRef<HTMLElement>(null)
  const { file, url } = gewaehlt
  const bild = file.type.startsWith('image/')

  // On a phone the step starts below the page heading: if the button is out of sight, show the
  // step from the top, with the file and the button in view. A picture has its height once it loaded.
  useEffect(() => {
    const element = bereich.current
    const img = element?.querySelector('img')
    if (img && !img.complete) img.addEventListener('load', () => zeigeGanz(element), { once: true })
    else zeigeGanz(element ?? null)
  }, [url])

  return (
    <section ref={bereich} className="grid scroll-mt-20 gap-4">
      <SchrittKopf nummer={2} titel="Passt es? Dann abschicken" />
      <BelegDateiPreview datei={{ url, name: file.name, medientyp: file.type, groesse: file.size }} />
      <p className="text-ink-muted">
        {bild ? 'Sind Betrag, Datum und Aussteller lesbar? Sonst lieber noch einmal aufnehmen.' : 'Ist das der richtige Beleg? Sonst einen anderen wählen.'}
      </p>
      {sendet ? <Fortschritt anteil={anteil} label="Der Beleg wird geschickt" /> : null}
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

function Bestaetigung({ ergebnis, onNochEinen }: { ergebnis: BelegUploadResult; onNochEinen: () => void }) {
  const titelId = useId()
  const Symbol = ergebnis.duplicate ? Copy : CircleCheck

  // The button that was pressed is gone: the focus moves to the confirmation, which is read out.
  useEffect(() => {
    document.getElementById(titelId)?.focus()
  }, [titelId])

  return (
    <Card className="px-5 py-6 sm:px-7">
      <div className="flex items-start gap-4">
        <span
          aria-hidden="true"
          className={
            ergebnis.duplicate
              ? 'grid size-11 shrink-0 place-items-center rounded-full bg-warning-soft text-warning'
              : 'grid size-11 shrink-0 place-items-center rounded-full bg-accent-soft text-accent'
          }
        >
          <Symbol className="size-6" />
        </span>
        <div className="min-w-0">
          {/* Takes the focus only to be read out; a heading is nothing to operate, so it shows no frame. */}
          <h2 id={titelId} tabIndex={-1} className="outline-none">
            {ergebnis.duplicate ? 'Schon da' : 'Gespeichert'}
          </h2>
          <p className="mt-1 text-ink-muted">{uploadSatz(ergebnis)}</p>
          {ergebnis.duplicate ? null : (
            <p className="mt-1 text-ink-muted">Bei der Prüfung werden Geschäftspartner, Betrag und Kategorie ergänzt; erst dann wird gebucht.</p>
          )}
        </div>
      </div>
      <Button variant="primary" className="mt-6 max-sm:w-full" onClick={onNochEinen}>
        <Camera aria-hidden="true" className="size-5" />
        Noch einen aufnehmen
      </Button>
    </Card>
  )
}
