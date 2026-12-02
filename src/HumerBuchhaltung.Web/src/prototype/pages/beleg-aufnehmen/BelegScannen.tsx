import { Archive, CircleCheck, Copy, Crop, FolderOpen, RotateCcw, ScanLine } from 'lucide-react'
import { useEffect, useId, useRef, useState, type ChangeEvent, type ReactNode } from 'react'
import { belegAccept, maxBelegBytes, useUploadBeleg, type BelegUploadResult } from '../../../api/belege.ts'
import { BelegErkennenKompakt } from '../../../belege/BelegErkennenKompakt.tsx'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { uploadSatz } from '../../../belege/belegTexte.ts'
import { Fortschritt } from '../../../belege/Fortschritt.tsx'
import { Diagnostics } from '../../../scan/components/Diagnostics.tsx'
import { ScanOverview } from '../../../scan/components/ScanOverview.tsx'
import { ScanStart } from '../../../scan/components/ScanStart.tsx'
import { scanHerkunft, usePdf, useScanPages, type Analysis } from '../../../scan/pages.ts'
import { FOUND_THRESHOLD } from '../../../scan/settings.ts'
import { useScanDraftKey } from '../../../scan/useBelegScan.tsx'
import { useLeaveWarning } from '../../../scan/useLeaveWarning.ts'
import { useScanControls } from '../../../scan/useScanControls.tsx'
import { BottomBar } from '../../../ui/BottomBar.tsx'
import { Button } from '../../../ui/Button.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatBytes, formatCount } from '../../../ui/format.ts'
import { Card } from '../../../ui/Layout.tsx'
import { useMediaQuery } from '../../../ui/useMediaQuery.ts'
import { BelegDateiPreview } from '../../components/BelegPreview.tsx'

/** For the technical details: how long storing took. */
const jetzt = () => performance.now()

/** A file chosen instead of scanning: a PDF goes up as it is, a photo may be straightened first. */
interface ChosenFile {
  file: File
  url: string
  image: boolean
  /** For a photo: what edge detection found; undefined while it looks. */
  analysis?: Analysis | null
}

/**
 * The work of „Beleg aufnehmen“, loaded only on this page: scan (camera in the page, several
 * pages, straightened and cropped), look over the pages, store them as one PDF in the Belege of
 * the Mandant. Choosing an existing file is the quiet alternative. Pages not yet stored stay on
 * this device until they are (see scan/draftStore.ts).
 */
export function BelegScannen({ zuletzt }: { zuletzt: ReactNode }) {
  const mandantId = useMandantId()
  const draftKey = useScanDraftKey(mandantId, 'beleg-aufnehmen')
  const scan = useScanPages({ draftKey })
  const pdf = usePdf(scan.pages, scan.createdAt)
  const controls = useScanControls(scan)
  const senden = useUploadBeleg(mandantId)
  const [anteil, setAnteil] = useState(0)
  const [geschickt, setGeschickt] = useState<{ ergebnis: BelegUploadResult; seiten: number | null } | null>(null)
  const [gewaehlt, setGewaehlt] = useState<ChosenFile | null>(null)
  const [letzterUpload, setLetzterUpload] = useState<string | null>(null)
  const phone = !useMediaQuery('(min-width: 40rem)')
  const ablegenId = useId()
  const pages = scan.pages
  const hasPages = pages.length > 0

  useLeaveWarning(hasPages && scan.persistence !== 'on')

  // The address of a chosen file is given back when another is chosen and when the page goes.
  const gewaehltUrl = gewaehlt?.url
  useEffect(
    () => () => {
      if (gewaehltUrl) URL.revokeObjectURL(gewaehltUrl)
    },
    [gewaehltUrl],
  )

  // A chosen photo that was straightened became a page of the scan; the choice is done.
  if (hasPages && gewaehlt) setGewaehlt(null)

  // Back from the camera, the focus goes to the main action instead of getting lost.
  const wasOpen = useRef(false)
  useEffect(() => {
    if (wasOpen.current && !controls.cameraOpen) {
      // After the full-screen view has given back the focus (to nowhere, its button is gone).
      const timer = setTimeout(() => {
        if (document.activeElement === document.body || document.activeElement === null) document.getElementById(ablegenId)?.focus()
      }, 100)
      wasOpen.current = false
      return () => clearTimeout(timer)
    }
    wasOpen.current = controls.cameraOpen
  }, [controls.cameraOpen, ablegenId])

  function hochladen(file: File, herkunft: 'Foto' | 'Upload', seiten: number | null) {
    if (senden.isPending) return
    setAnteil(0)
    const started = jetzt()
    senden.mutate(
      { file, herkunft, onProgress: setAnteil },
      {
        onSuccess: (ergebnis) => {
          setLetzterUpload(`${formatBytes(file.size)} in ${(Math.round((jetzt() - started) / 100) / 10).toLocaleString('de-AT')} s${ergebnis.duplicate ? ', war schon da' : ''}`)
          setGeschickt({ ergebnis, seiten })
          if (seiten !== null) scan.clear()
          setGewaehlt(null)
        },
      },
    )
  }

  function ablegen() {
    if (pdf && pdf.file.size <= maxBelegBytes) hochladen(pdf.file, scanHerkunft(pages), pdf.pages)
  }

  function naechster() {
    setGeschickt(null)
    senden.reset()
    controls.startScan()
  }

  async function dateiGewaehlt(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0]
    event.target.value = ''
    if (!file) return
    senden.reset()
    setGeschickt(null)
    const image = file.type.startsWith('image/')
    const chosen: ChosenFile = { file, url: URL.createObjectURL(file), image }
    setGewaehlt(chosen)
    if (!image) return
    try {
      const analysis = await scan.analyseFile(file, 'file')
      setGewaehlt((current) => (current?.file === file ? { ...current, analysis } : current))
    } catch {
      setGewaehlt((current) => (current?.file === file ? { ...current, analysis: null } : current))
    }
  }

  const fehler = senden.error ? errorText(senden.error, 'Das Ablegen hat nicht funktioniert. Bitte noch einmal versuchen.') : null
  const zuGross = pdf !== null && pdf.file.size > maxBelegBytes

  /** What the screen shows in its current step; camera and corner view stay mounted beside it. */
  function inhalt(): ReactNode {
    if (geschickt) return <Bestaetigung mandantId={mandantId} ergebnis={geschickt.ergebnis} seiten={geschickt.seiten} onNaechster={naechster} />

    if (gewaehlt) {
      const { file, url, image, analysis } = gewaehlt
      const gefunden = analysis && analysis.detected && analysis.confidence >= FOUND_THRESHOLD
      const geradeZiehen = () => analysis && controls.reviewAnalysis(analysis)
      return (
        <section aria-label="Gewählte Datei" className="grid gap-4">
          <h2>{image ? 'Foto ablegen' : 'PDF ablegen'}</h2>
          <BelegDateiPreview datei={{ url, name: file.name, medientyp: file.type, groesse: file.size }} />
          {image && analysis === undefined ? <Loading>Kanten werden gesucht …</Loading> : null}
          {image && analysis !== undefined ? (
            <p className="text-ink-muted">
              {gefunden
                ? 'Im Foto wurde ein Beleg erkannt. Gerade gezogen und zugeschnitten wird er ein sauberes PDF; das Foto lässt sich aber auch so ablegen.'
                : 'Im Foto wurden keine Kanten eines Belegs gefunden. Es lässt sich so ablegen, oder die Ecken werden von Hand gesetzt.'}
            </p>
          ) : null}
          <Ablage
            id={ablegenId}
            sendet={senden.isPending}
            anteil={anteil}
            fehler={fehler}
            label={image && gefunden ? 'So ablegen' : 'Ablegen'}
            primary={!(image && gefunden)}
            onAblegen={() => hochladen(file, 'Upload', null)}
            leading={
              image && analysis && gefunden ? (
                <Button variant="primary" disabled={senden.isPending} onClick={geradeZiehen}>
                  <Crop aria-hidden="true" className="size-5" />
                  Gerade ziehen
                </Button>
              ) : null
            }
          >
            {image && analysis && !gefunden ? (
              <Button disabled={senden.isPending} onClick={geradeZiehen}>
                <Crop aria-hidden="true" className="size-5" />
                Ecken setzen
              </Button>
            ) : null}
            <Button variant="ghost" disabled={senden.isPending} onClick={() => setGewaehlt(null)}>
              <RotateCcw aria-hidden="true" className="size-5" />
              Doch nicht
            </Button>
          </Ablage>
        </section>
      )
    }

    if (scan.loading) return <Loading />

    if (!hasPages) {
      return (
        <ScanStart controls={controls}>
          <label className="inline-flex min-h-11 cursor-pointer items-center gap-2 justify-self-start rounded-control px-1 text-accent underline underline-offset-[3px] has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-focus">
            <FolderOpen aria-hidden="true" className="size-5" />
            Oder eine vorhandene Datei wählen (PDF oder Foto)
            <input type="file" accept={belegAccept} className="sr-only" onChange={(event) => void dateiGewaehlt(event)} />
          </label>
        </ScanStart>
      )
    }

    const stand = pdf
      ? `PDF · ${formatCount(pdf.pages, 'Seite', 'Seiten')} · ${formatBytes(pdf.file.size)}`
      : pages.some((page) => page.status === 'failed')
        ? 'Eine Seite ist fehlgeschlagen.'
        : 'Die Seiten werden noch entzerrt …'

    const ablage = (
      <Ablage
        id={ablegenId}
        stand={stand}
        sendet={senden.isPending}
        anteil={anteil}
        fehler={
          zuGross
            ? `Das PDF ist mit ${formatBytes(pdf.file.size)} größer als 25 MB. Bitte „Graustufen“ oder „Schwarz-Weiß“ wählen oder einen Teil der Seiten als eigenen Beleg scannen.`
            : fehler
        }
        label={fehler ? 'Noch einmal' : 'Ablegen'}
        disabled={!pdf || zuGross}
        primary
        onAblegen={ablegen}
      />
    )

    return (
      <>
        <ScanOverview scan={scan} controls={controls} disabled={senden.isPending} />
        {phone ? (
          <BottomBar label="Ablegen">{ablage}</BottomBar>
        ) : (
          <Card className="mt-6 p-4 sm:p-5">{ablage}</Card>
        )}
      </>
    )
  }

  return (
    <>
      {inhalt()}
      {/* Always in the same place: a camera that is open stays open when the step changes behind it. */}
      {controls.overlays}
      {zuletzt}
      <Diagnostics
        pages={pages}
        pdf={pdf}
        camera={controls.camera}
        liveStats={controls.liveStats}
        inWorker={scan.inWorker()}
        persistence={scan.persistence}
        extra={letzterUpload ? [['Zuletzt abgelegt', letzterUpload]] : []}
      />
    </>
  )
}

/**
 * Where the scan or the chosen file is stored: what is about to go up, the progress while it
 * does, and the main action. A failed attempt keeps everything and offers „Noch einmal“.
 */
function Ablage({
  id,
  stand,
  sendet,
  anteil,
  fehler,
  label,
  primary,
  disabled,
  onAblegen,
  leading,
  children,
}: {
  id: string
  stand?: string
  sendet: boolean
  anteil: number
  fehler: string | null
  label: string
  primary: boolean
  disabled?: boolean
  onAblegen: () => void
  /** Before the store button: the main action when storing is only the alternative. */
  leading?: ReactNode
  children?: ReactNode
}) {
  return (
    <div className="grid gap-3">
      {stand ? (
        <p className="text-ink-muted tabular-nums" aria-live="polite">
          {stand}
        </p>
      ) : null}
      {sendet ? <Fortschritt anteil={anteil} label="Der Beleg wird abgelegt" /> : null}
      {fehler && !sendet ? <Notice kind="error">{fehler}</Notice> : null}
      <div className="flex flex-wrap gap-2 max-sm:flex-col max-sm:[&>button]:w-full">
        {leading}
        {/* Not disabled while sending: it keeps the focus, in case sending fails and is tried again. */}
        <Button
          id={id}
          variant={primary ? 'primary' : 'secondary'}
          disabled={disabled}
          aria-disabled={sendet || undefined}
          onClick={() => {
            if (!sendet) onAblegen()
          }}
        >
          <Archive aria-hidden="true" className="size-5" />
          {sendet ? 'Wird abgelegt …' : label}
        </Button>
        {children}
      </div>
    </div>
  )
}

function Bestaetigung({
  mandantId,
  ergebnis,
  seiten,
  onNaechster,
}: {
  mandantId: string
  ergebnis: BelegUploadResult
  seiten: number | null
  onNaechster: () => void
}) {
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
            {ergebnis.duplicate ? 'Schon da' : seiten !== null ? `Abgelegt, ${formatCount(seiten, 'Seite', 'Seiten')}` : 'Abgelegt'}
          </h2>
          <p className="mt-1 text-ink-muted">{uploadSatz(ergebnis)}</p>
          {ergebnis.duplicate ? null : (
            <p className="mt-1 text-ink-muted">Bei der Prüfung werden Geschäftspartner, Betrag und Kategorie ergänzt; erst dann wird gebucht.</p>
          )}
        </div>
      </div>
      {/* The upload ends the scan; reading it is a second, explicit tap (it costs and goes to Azure). */}
      <div className="mt-5 border-t border-line pt-5">
        <BelegErkennenKompakt mandantId={mandantId} beleg={ergebnis.beleg} />
      </div>
      <Button variant="primary" className="mt-6 max-sm:w-full" onClick={onNaechster}>
        <ScanLine aria-hidden="true" className="size-5" />
        Nächsten Beleg scannen
      </Button>
    </Card>
  )
}
