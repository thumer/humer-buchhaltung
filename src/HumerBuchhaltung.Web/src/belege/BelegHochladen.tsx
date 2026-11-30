import { CircleAlert, CircleCheck, Copy, FileText, RotateCcw, ScanLine, X } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { belegAccept, useUploadBeleg, type BelegUploadResult } from '../api/belege.ts'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { useBelegScan, useScanDraftKey } from '../scan/useBelegScan.tsx'
import { Button } from '../ui/Button.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import { formatBytes } from '../ui/format.ts'
import { useMediaQuery } from '../ui/useMediaQuery.ts'
import { uploadSatz } from './belegTexte.ts'
import { Fortschritt } from './Fortschritt.tsx'

interface Eintrag {
  id: number
  file: File
  herkunft: 'Upload' | 'Foto'
  stand: 'wartet' | 'laedt' | 'fertig' | 'fehler'
  anteil: number
  ergebnis?: BelegUploadResult
  fehler?: string
  /** Whether trying again can help: a broken connection, not a refusal of the file. */
  nochmal?: boolean
}

/**
 * Choose or drop one or several files; they are sent one after the other, each with its progress.
 * Every file ends with a sentence in plain words: stored, already there (and where it stands, also
 * when discarded), or refused with what to do. A broken connection offers „Noch einmal“.
 *
 * With `buchungId` every new file is laid to that Buchung at once, and so is a file that was there
 * already and waits for the Belegprüfung. `onHochgeladen` hears of each file the server took,
 * duplicates included, for a page that wants to show or select it.
 *
 * With `scanZweck` the camera scanner is offered beside the files („Beleg scannen“: edges found,
 * straightened, several pages, one PDF); its PDF joins the same queue as a chosen file. On a phone
 * scanning comes first, on a desktop choosing a file. `scanZweck` names the screen, so that pages
 * scanned but not yet sent wait on this device for the next opening of the same screen.
 */
export function BelegHochladen({
  mandantId,
  buchungId,
  herkunft = 'Upload',
  capture,
  label = 'Belege hochladen',
  hint = 'PDF, JPEG, PNG oder WebP, bis 25 MB je Datei. Mehrere Dateien werden nacheinander geschickt.',
  scanZweck,
  onHochgeladen,
}: {
  mandantId: string
  buchungId?: string
  herkunft?: 'Upload' | 'Foto'
  /** Opens the camera on a phone; see FilePicker. */
  capture?: 'environment' | 'user'
  label?: string
  hint?: ReactNode
  /** Offers „Beleg scannen“; names the screen for the pages kept on this device. */
  scanZweck?: string
  onHochgeladen?: (ergebnis: BelegUploadResult) => void
}) {
  const { mutateAsync } = useUploadBeleg(mandantId)
  const draftKey = useScanDraftKey(mandantId, scanZweck ?? 'upload')
  const { scanBeleg, scanner } = useBelegScan({ draftKey: scanZweck ? draftKey : null })
  const phone = !useMediaQuery('(min-width: 40rem)')
  const scanKnopf = useRef<HTMLButtonElement>(null)
  const [eintraege, setEintraege] = useState<Eintrag[]>([])
  const naechsteId = useRef(0)
  // Files waiting to be sent, and whether one is being sent: one at a time, in the order chosen.
  const warteschlange = useRef<Eintrag[]>([])
  const laeuft = useRef(false)
  const gemounted = useRef(true)

  useEffect(() => {
    gemounted.current = true
    return () => {
      gemounted.current = false
    }
  }, [])

  function aendern(id: number, aenderung: Partial<Eintrag>) {
    if (gemounted.current) setEintraege((alle) => alle.map((eintrag) => (eintrag.id === id ? { ...eintrag, ...aenderung } : eintrag)))
  }

  async function abarbeiten() {
    if (laeuft.current) return
    laeuft.current = true
    try {
      for (let eintrag = warteschlange.current.shift(); eintrag; eintrag = warteschlange.current.shift()) {
        const { id, file } = eintrag
        aendern(id, { stand: 'laedt', anteil: 0 })
        try {
          const ergebnis = await mutateAsync({ file, herkunft: eintrag.herkunft, buchungId, onProgress: (anteil) => aendern(id, { anteil }) })
          aendern(id, { stand: 'fertig', anteil: 1, ergebnis })
          onHochgeladen?.(ergebnis)
        } catch (error) {
          aendern(id, {
            stand: 'fehler',
            fehler: errorText(error, 'Das Schicken hat nicht funktioniert.'),
            nochmal: error instanceof ApiError && (error.status === 0 || error.status >= 500),
          })
        }
      }
    } finally {
      laeuft.current = false
    }
  }

  function einreihen(neue: Eintrag[]) {
    warteschlange.current.push(...neue)
    void abarbeiten()
  }

  function hinzufuegen(files: File[], von: 'Upload' | 'Foto' = herkunft) {
    const neue = files.map((file) => ({ id: ++naechsteId.current, file, herkunft: von, stand: 'wartet' as const, anteil: 0 }))
    setEintraege((alle) => [...alle, ...neue])
    einreihen(neue)
  }

  function nochmal(eintrag: Eintrag) {
    aendern(eintrag.id, { stand: 'wartet', fehler: undefined, anteil: 0 })
    einreihen([eintrag])
  }

  async function scannen() {
    const scan = await scanBeleg()
    if (scan) hinzufuegen([scan.file], scan.herkunft)
    // The scanner goes away with the element that had the focus; it comes back to the button.
    setTimeout(() => scanKnopf.current?.focus(), 0)
  }

  const dateien = <FilePicker label={label} hint={hint} accept={belegAccept} acceptText="PDF, JPEG, PNG oder WebP" multiple capture={capture} onFiles={hinzufuegen} />
  const scan = scanZweck ? (
    <div className="grid gap-1.5">
      <div>
        <Button ref={scanKnopf} onClick={() => void scannen()} className="max-sm:w-full">
          <ScanLine aria-hidden="true" className="size-5" />
          Beleg scannen
        </Button>
      </div>
      <p className="text-sm text-ink-muted">Mit der Kamera: Kanten werden erkannt, die Seiten gerade gezogen, mehrere Seiten werden ein PDF.</p>
    </div>
  ) : null

  return (
    <div className="grid gap-4">
      {phone ? (
        <>
          {scan}
          {dateien}
        </>
      ) : (
        <>
          {dateien}
          {scan}
        </>
      )}
      {scanner}
      {eintraege.length > 0 ? (
        <ul aria-label="Geschickte Dateien" className="grid gap-2">
          {eintraege.map((eintrag) => (
            <EintragZeile
              key={eintrag.id}
              eintrag={eintrag}
              onNochmal={() => nochmal(eintrag)}
              onEntfernen={() => setEintraege((alle) => alle.filter((anderer) => anderer.id !== eintrag.id))}
            />
          ))}
        </ul>
      ) : null}
    </div>
  )
}

function EintragZeile({ eintrag, onNochmal, onEntfernen }: { eintrag: Eintrag; onNochmal: () => void; onEntfernen: () => void }) {
  const { file, stand, ergebnis } = eintrag
  return (
    <li className="grid gap-2 rounded-card border border-line bg-surface px-4 py-3">
      <div className="flex min-w-0 items-center gap-2">
        <FileText aria-hidden="true" className="size-4 shrink-0 text-ink-muted" />
        <span className="min-w-0 flex-1 truncate font-semibold">{file.name}</span>
        <span className="shrink-0 text-sm text-ink-muted tabular-nums">{formatBytes(file.size)}</span>
        {stand === 'fertig' || stand === 'fehler' ? (
          <button
            type="button"
            aria-label={`${file.name} aus der Liste nehmen`}
            onClick={onEntfernen}
            className="grid size-9 shrink-0 place-items-center rounded-control text-ink-muted hover:bg-sunken hover:text-ink"
          >
            <X aria-hidden="true" className="size-4" />
          </button>
        ) : null}
      </div>
      {stand === 'wartet' ? <p className="text-sm text-ink-muted">Wartet …</p> : null}
      {stand === 'laedt' ? <Fortschritt anteil={eintrag.anteil} label={`${file.name} wird geschickt`} /> : null}
      {stand === 'fertig' && ergebnis ? (
        <p role="status" className="flex items-start gap-2 text-sm">
          {ergebnis.duplicate ? (
            <Copy aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-warning" />
          ) : (
            <CircleCheck aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-accent" />
          )}
          <span className="min-w-0">{uploadSatz(ergebnis)}</span>
        </p>
      ) : null}
      {stand === 'fehler' ? (
        <div className="flex flex-wrap items-start gap-x-4 gap-y-2">
          <p role="alert" className="flex min-w-0 flex-1 basis-56 items-start gap-2 text-sm text-danger">
            <CircleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
            <span className="min-w-0">{eintrag.fehler}</span>
          </p>
          {eintrag.nochmal ? (
            <Button size="sm" onClick={onNochmal}>
              <RotateCcw aria-hidden="true" className="size-4" />
              Noch einmal
            </Button>
          ) : null}
        </div>
      ) : null}
    </li>
  )
}
