import { Camera, Download, Eye, ImageUp, ScanLine, Share } from 'lucide-react'
import { useRef, useState, type ChangeEvent } from 'react'
import { Button } from '../ui/Button.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatBytes, formatCount } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { useToast } from '../ui/Toast.tsx'
import { liveCameraSupported, type CameraState } from './camera.ts'
import { CameraView, type LiveStats } from './components/CameraView.tsx'
import { CornerEditor } from './components/CornerEditor.tsx'
import { Diagnostics } from './components/Diagnostics.tsx'
import { PageGrid } from './components/PageGrid.tsx'
import { SCAN_FILTERS } from './settings.ts'
import { insetQuad } from './geometry.ts'
import { usePdf, useScanPages, type Analysis, type CaptureOrigin, type ScanPage } from './pages.ts'
import { canShareFiles, savePdf, scanFileName } from './save.ts'

type Editing = { kind: 'new'; analysis: Analysis } | { kind: 'page'; id: string }

/**
 * Trial: scanning Belege in the browser on the phone (docs/UMSETZUNGSPLAN.md, S1-13). It answers
 * whether the browser is good enough on an iPhone or a native app is needed. Everything happens
 * on the device: no request to the server, nothing stored, nothing uploaded. Only administrators
 * see it (router.tsx); since there is no server call, there is nothing for the server to refuse.
 */
export function ScanTrialPage() {
  const scan = useScanPages()
  const pdf = usePdf(scan.pages)
  const toast = useToast()
  const [cameraOpen, setCameraOpen] = useState(false)
  const [camera, setCamera] = useState<CameraState | null>(null)
  const [liveStats, setLiveStats] = useState<LiveStats | null>(null)
  const [editing, setEditing] = useState<Editing | null>(null)
  const [analysing, setAnalysing] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const cameraAppInput = useRef<HTMLInputElement>(null)
  const fileInput = useRef<HTMLInputElement>(null)

  const liveAvailable = liveCameraSupported() && camera?.status !== 'failed'
  const pages = scan.pages
  const lastThumbnail = [...pages].reverse().find((page) => page.result)?.result?.url ?? null
  const editedPage = editing?.kind === 'page' ? pages.find((page) => page.id === editing.id) : undefined

  function startScan() {
    setProblem(null)
    // Without the live camera the camera app of the phone takes the picture (a desktop opens the file choice).
    if (liveAvailable) setCameraOpen(true)
    else cameraAppInput.current?.click()
  }

  function onCameraState(state: CameraState) {
    setCamera(state)
    if (state.status === 'failed') {
      setCameraOpen(false)
      const reason =
        state.reason === 'denied'
          ? 'Der Zugriff auf die Kamera wurde nicht erlaubt.'
          : state.reason === 'notfound'
            ? 'Es wurde keine Kamera gefunden.'
            : 'Der Browser bietet die Kamera hier nicht an.'
      setProblem(`${reason} „Scannen“ öffnet deshalb die Kamera-App des Geräts; danach werden die Kanten im Foto gesucht.`)
    }
  }

  async function onFile(event: ChangeEvent<HTMLInputElement>, origin: CaptureOrigin) {
    const file = event.target.files?.[0]
    // Otherwise choosing the same photo again would not be noticed.
    event.target.value = ''
    if (!file) return
    setProblem(null)
    setAnalysing(true)
    try {
      const analysis = await scan.analyseFile(file, origin)
      setEditing({ kind: 'new', analysis })
    } catch {
      setProblem('Dieses Foto kann der Browser nicht öffnen. Bitte ein Foto im Format JPEG oder PNG wählen.')
    } finally {
      setAnalysing(false)
    }
  }

  function onCapture(frame: HTMLCanvasElement, preview: Parameters<typeof scan.addFrame>[1]) {
    scan.addFrame(frame, preview).catch(() => toast({ text: 'Die Aufnahme konnte nicht verarbeitet werden.' }))
  }

  function removePage(page: ScanPage, number: number) {
    const undo = scan.remove(page.id)
    toast({ text: `Seite ${number} entfernt.`, undo })
  }


  return (
    <>
      <PageHeader
        title="Scan-Versuch"
        lead={
          <>
            <Badge tone="warning">Versuch</Badge> Belege mit dem Handy scannen: Kanten finden, gerade ziehen, zuschneiden, als PDF speichern. Alles geschieht auf
            diesem Gerät; nichts wird hochgeladen oder in der Anwendung gespeichert.
          </>
        }
        actions={
          pages.length > 0 ? (
            <Button onClick={startScan}>
              <ScanLine aria-hidden="true" className="size-5" />
              Weitere Seite scannen
            </Button>
          ) : undefined
        }
      />

      {problem ? (
        <Notice kind="warning" className="mt-6">
          {problem}
        </Notice>
      ) : null}
      {analysing ? <Loading className="mt-6">Kanten werden gesucht …</Loading> : null}

      {pages.length === 0 ? (
        <div className="mt-8">
          <EmptyState
            title="Noch keine Seite"
            action={
              <Button variant="primary" onClick={startScan} className="min-w-48">
                <ScanLine aria-hidden="true" className="size-5" />
                Scannen
              </Button>
            }
          >
            {liveAvailable
              ? 'Die Kamera öffnet sich im Browser und sucht den Beleg. Steht er still, wird er von selbst aufgenommen.'
              : 'Die Kamera-App des Geräts nimmt das Foto auf; danach werden die Kanten im Foto gesucht.'}
          </EmptyState>
        </div>
      ) : null}

      <div className="mt-4 flex flex-wrap gap-x-4 gap-y-1">
        <label className="inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-control px-1 text-accent underline underline-offset-[3px] has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-focus">
          <Camera aria-hidden="true" className="size-5" />
          Mit der Kamera-App fotografieren
          <input ref={cameraAppInput} type="file" accept="image/*" capture="environment" className="sr-only" onChange={(event) => void onFile(event, 'camera-app')} />
        </label>
        <label className="inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-control px-1 text-accent underline underline-offset-[3px] has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-focus">
          <ImageUp aria-hidden="true" className="size-5" />
          Vorhandenes Foto wählen
          <input ref={fileInput} type="file" accept="image/*" className="sr-only" onChange={(event) => void onFile(event, 'file')} />
        </label>
      </div>

      {pages.length > 0 ? (
        <>
          <Section title={formatCount(pages.length, 'Seite', 'Seiten')} lead="Antippen, um die Ecken nachzuziehen.">
            <Segmented
              label="Darstellung"
              value={scan.filter}
              onValueChange={scan.setFilter}
              options={SCAN_FILTERS}
              hint="Farbe und Graustufen machen das Papier weiß und gleichen Schatten aus; Schwarz-Weiß ist am kleinsten."
            />
            <div className="mt-4">
              <PageGrid
                pages={pages}
                onOpen={(page) => setEditing({ kind: 'page', id: page.id })}
                onRotate={(page) => scan.rotate(page.id)}
                onMove={(page, delta) => scan.move(page.id, delta)}
                onRemove={removePage}
              />
            </div>
          </Section>

          <Section title="Ergebnis">
            <Card className="flex flex-wrap items-center justify-between gap-4 p-4 sm:p-5">
              <div className="min-w-0">
                <p className="font-semibold">PDF</p>
                <p className="text-ink-muted tabular-nums" aria-live="polite">
                  {pdf ? `${formatCount(pdf.pages, 'Seite', 'Seiten')} · ${formatBytes(pdf.blob.size)}` : 'Wird erstellt, sobald alle Seiten fertig sind …'}
                </p>
              </div>
              <div className="flex flex-wrap gap-2 max-sm:w-full max-sm:[&>*]:flex-1">
                <Button disabled={!pdf} onClick={() => pdf && window.open(pdf.url, '_blank', 'noopener')}>
                  <Eye aria-hidden="true" className="size-5" />
                  Ansehen
                </Button>
                <Button variant="primary" disabled={!pdf} onClick={() => pdf && void savePdf(pdf.blob, pdf.url, scanFileName(new Date()))}>
                  {canShareFiles() ? <Share aria-hidden="true" className="size-5" /> : <Download aria-hidden="true" className="size-5" />}
                  Speichern
                </Button>
              </div>
            </Card>
            <p className="mt-2 text-sm text-ink-muted">
              Am iPhone öffnet „Speichern“ das Teilen-Menü; dort „In Dateien sichern“ wählen. Die Seiten behalten ihr Seitenverhältnis und sind so groß, wie es in A4 passt.
            </p>
          </Section>
        </>
      ) : null}

      <Diagnostics pages={pages} pdf={pdf} camera={camera} liveStats={liveStats} inWorker={scan.inWorker()} />

      {cameraOpen ? (
        <CameraView
          pageCount={pages.length}
          lastThumbnail={lastThumbnail}
          onCapture={onCapture}
          onClose={() => setCameraOpen(false)}
          onState={onCameraState}
          onStats={setLiveStats}
        />
      ) : null}

      {editing?.kind === 'new' ? (
        <CornerEditor
          title="Ecken anpassen"
          source={editing.analysis.source}
          frame={editing.analysis.frame}
          initial={editing.analysis.detected ?? insetQuad(editing.analysis.frame)}
          detected={editing.analysis.detected}
          onApply={(quad) => {
            scan.add(editing.analysis, quad)
            setEditing(null)
          }}
          onClose={() => setEditing(null)}
        />
      ) : null}
      {editedPage ? (
        <CornerEditor
          title={`Seite ${pages.indexOf(editedPage) + 1}: Ecken anpassen`}
          source={editedPage.source}
          frame={editedPage.frame}
          initial={editedPage.quad}
          detected={editedPage.detected}
          onApply={(quad) => {
            scan.adjust(editedPage.id, quad)
            setEditing(null)
          }}
          onClose={() => setEditing(null)}
        />
      ) : null}
    </>
  )
}

