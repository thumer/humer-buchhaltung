import { Copy } from 'lucide-react'
import { useState } from 'react'
import { Button } from '../../ui/Button.tsx'
import { Disclosure } from '../../ui/Disclosure.tsx'
import { formatBytes, formatNumber } from '../../ui/format.ts'
import { useToast } from '../../ui/Toast.tsx'
import type { CameraState } from '../camera.ts'
import type { Size } from '../geometry.ts'
import type { CaptureOrigin, DraftPersistence, PdfResult, ScanPage } from '../pages.ts'
import { canShareFiles } from '../save.ts'
import type { LiveStats } from './CameraView.tsx'

const origins: Record<CaptureOrigin, string> = { live: 'Live-Kamera', 'camera-app': 'Kamera-App', file: 'Datei' }

const persistenceTexts: Record<DraftPersistence, string> = {
  off: 'nein (nur solange die Ansicht offen ist)',
  on: 'ja, auf diesem Gerät bis zum Ablegen',
  unavailable: 'nein, der Browser lässt es nicht zu (Warnung beim Verlassen)',
}

/** What the device offers, read once. */
function environment() {
  return {
    browser: navigator.userAgent,
    screen: `${screen.width} × ${screen.height} CSS-Pixel, Pixeldichte ${formatNumber(window.devicePixelRatio || 1)}`,
    cores: navigator.hardwareConcurrency || null,
    memory: (navigator as Navigator & { deviceMemory?: number }).deviceMemory ?? null,
    secure: window.isSecureContext,
    shareFiles: canShareFiles(),
  }
}

const ms = (value: number | undefined) => (value === undefined ? '–' : `${Math.round(value)} ms`)
const size = (value: Size) => `${value.width} × ${value.height}`

function cameraText(state: CameraState | null, stats: LiveStats | null): string {
  if (!state) return 'noch nicht geöffnet'
  if (state.status === 'starting') return 'wird gestartet'
  if (state.status === 'failed') {
    const reason = { unsupported: 'vom Browser nicht angeboten', denied: 'Zugriff verweigert', notfound: 'keine Kamera gefunden', error: 'Fehler' }[state.reason]
    return `nicht verfügbar: ${reason} (${state.detail})`
  }
  const live = stats ? `, Erkennung im Livebild ${ms(stats.detectMs)} (${formatNumber(Math.round(stats.rate * 10) / 10)} je Sekunde)` : ''
  const torch = state.torch === null ? 'kein Licht steuerbar' : 'Licht steuerbar'
  return `verfügbar, ${state.width} × ${state.height}, ${torch}${live}`
}

/**
 * „Technische Angaben“, folded away at the end of the scanning screen: which device and browser,
 * what the camera delivered, how long each step took and how large the result is, so that the
 * owner's feedback from his phone can be read. „Angaben kopieren“ puts them on the clipboard as
 * text. Nothing in here names or shows a document; it holds sizes and times only.
 */
export function Diagnostics({
  pages,
  pdf,
  camera,
  liveStats,
  inWorker,
  persistence,
  extra = [],
}: {
  pages: readonly ScanPage[]
  pdf: PdfResult | null
  camera: CameraState | null
  liveStats: LiveStats | null
  inWorker: boolean
  persistence: DraftPersistence
  /** Further rows from the screen, such as the last upload. */
  extra?: readonly (readonly [string, string])[]
}) {
  const [env] = useState(environment)
  const [open, setOpen] = useState(false)
  const toast = useToast()

  const rows: (readonly [string, string])[] = [
    ['Gerät und Browser', env.browser],
    ['Bildschirm', env.screen],
    ['Prozessorkerne / Speicher', `${env.cores ?? '–'} / ${env.memory ? `${env.memory} GB` : 'unbekannt'}`],
    ['Live-Kamera', cameraText(camera, liveStats)],
    ['Rechnet im Hintergrund', inWorker ? 'ja (Worker)' : 'nein (auf der Seite)'],
    ['Seiten bleiben bei Neuladen', persistenceTexts[persistence]],
    ['Teilen von Dateien', env.shareFiles ? 'ja' : 'nein'],
    ['Sichere Verbindung', env.secure ? 'ja' : 'nein'],
  ]
  pages.forEach((page, i) => {
    const t = page.timings
    const parts = [
      origins[page.origin],
      `Aufnahme ${size(page.captureSize)}`,
      page.result
        ? `Ergebnis ${page.result.width} × ${page.result.height}, ${formatBytes(page.result.blob.size)}`
        : page.status === 'failed'
          ? `fehlgeschlagen: ${page.error ?? ''}`
          : 'in Arbeit',
      `Erkennung ${ms(t.detectMs)} (${page.detected ? `Sicherheit ${formatNumber(Math.round(page.confidence * 100) / 100)}` : 'nichts gefunden'})`,
      `Papierhelligkeit ${page.paperLevel ?? '–'}`,
      `Lesen ${ms(t.decodeMs)}, Entzerren ${ms(t.warpMs)}, Verbessern ${ms(t.enhanceMs)}, JPEG ${ms(t.encodeMs)}`,
    ]
    rows.push([`Seite ${i + 1}`, parts.join(' · ')])
  })
  if (pdf) rows.push(['PDF', `${pdf.pages} ${pdf.pages === 1 ? 'Seite' : 'Seiten'}, ${formatBytes(pdf.file.size)}, erstellt in ${ms(pdf.ms)}`])
  rows.push(...extra)

  async function copy() {
    const text = rows.map(([label, value]) => `${label}: ${value}`).join('\n')
    try {
      await navigator.clipboard.writeText(text)
      toast({ text: 'Angaben kopiert.' })
    } catch {
      toast({ text: 'Kopieren ging nicht. Bitte die Angaben markieren und kopieren.' })
    }
  }

  return (
    <div className="mt-12 border-t border-line pt-4 text-sm">
      <Disclosure label="Technische Angaben" summary="Gerät, Kamera, Zeiten und Größen – für Rückmeldungen zum Scannen." open={open} onOpenChange={setOpen}>
        <div>
          <Button size="sm" onClick={() => void copy()}>
            <Copy aria-hidden="true" className="size-4" />
            Angaben kopieren
          </Button>
        </div>
        <dl className="grid gap-x-4 gap-y-1 text-ink-muted sm:grid-cols-[12rem_minmax(0,1fr)]">
          {rows.map(([label, value]) => (
            <div key={label} className="contents">
              <dt className="font-semibold text-ink">{label}</dt>
              <dd className="mb-1 [overflow-wrap:anywhere] sm:mb-0">{value}</dd>
            </div>
          ))}
        </dl>
      </Disclosure>
    </div>
  )
}
