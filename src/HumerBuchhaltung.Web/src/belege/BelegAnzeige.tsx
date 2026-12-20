import { Download, ExternalLink, FileText, ZoomIn, ZoomOut } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { belegDateiUrl, type Beleg } from '../api/belege.ts'
import { Button, buttonLook } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { formatBytes } from '../ui/format.ts'
import { useMediaQuery } from '../ui/useMediaQuery.ts'
import { belegArt, belegName, istBild } from './belegTexte.ts'

/** What the display needs of a Beleg; a whole {@link Beleg} fits. */
export type AngezeigterBeleg = Pick<Beleg, 'id' | 'fileName' | 'mediaType' | 'size' | 'eingegangenAm'>

const linkKnopf = buttonLook({ size: 'sm' })

/**
 * A stored Beleg as the document it is, with „In neuem Tab öffnen“ and „Herunterladen“.
 *
 * A picture is shown as the picture; „Vergrößern“ draws it twice as wide as the column, to read
 * small print, and the enlarged picture scrolls (also with the arrow keys once it has the focus).
 * A PDF is shown in a frame by the browser's own viewer: the server allows exactly this, its own
 * pages framing a stored file, while the file itself may load nothing. Phones have no viewer for
 * a PDF in a frame, so there, and with `pdfInline={false}`, the PDF is a card that opens it in a
 * new tab, where the phone shows it full size.
 *
 * `zoom` and `onZoomChange` keep the enlargement in the page, for example so that it stays for the
 * next Beleg of a pile; without them the display keeps it itself.
 */
export function BelegAnzeige({
  mandantId,
  beleg,
  zoom,
  onZoomChange,
  pdfInline = true,
  hoehe = 'h-[min(80dvh,60rem)]',
  bildHoehe = 'max-h-[80dvh]',
  aktionen,
  className,
}: {
  mandantId: string
  beleg: AngezeigterBeleg
  zoom?: boolean
  onZoomChange?: (zoom: boolean) => void
  /** false shows a PDF as a card also on a wide screen, for narrow places. */
  pdfInline?: boolean
  /** Height of the PDF frame, as a Tailwind class. */
  hoehe?: string
  /** Largest height of a picture not enlarged, as a Tailwind class; smaller beside a list to choose from. */
  bildHoehe?: string
  /** More actions at the end of the row above the document, such as „Verwerfen“. */
  aktionen?: ReactNode
  className?: string
}) {
  const [eigenerZoom, setEigenerZoom] = useState(false)
  const gross = zoom ?? eigenerZoom
  const setGross = onZoomChange ?? setEigenerZoom
  // A frame with a PDF needs a viewer in the browser, which phones and tablets with touch lack.
  const kannPdfImRahmen = useMediaQuery('(min-width: 48rem) and (pointer: fine)')
  const name = belegName(beleg)
  const url = belegDateiUrl(mandantId, beleg.id)
  const bild = istBild(beleg)
  const ZoomIcon = gross ? ZoomOut : ZoomIn

  return (
    <figure className={cx('grid min-w-0 gap-3', className)} aria-label={`Beleg ${name}`}>
      <div className="flex flex-wrap items-center gap-2">
        <a href={url} target="_blank" rel="noopener" className={linkKnopf}>
          <ExternalLink aria-hidden="true" className="size-4" />
          In neuem Tab öffnen
        </a>
        <a href={belegDateiUrl(mandantId, beleg.id, { download: true })} download={beleg.fileName ?? true} className={linkKnopf}>
          <Download aria-hidden="true" className="size-4" />
          Herunterladen
        </a>
        {bild ? (
          <Button size="sm" variant="ghost" aria-pressed={gross} onClick={() => setGross(!gross)}>
            <ZoomIcon aria-hidden="true" className="size-4" />
            {gross ? 'Verkleinern' : 'Vergrößern'}
          </Button>
        ) : null}
        {aktionen ? <div className="flex flex-wrap gap-2 sm:ml-auto">{aktionen}</div> : null}
      </div>

      {bild ? (
        <Bild key={beleg.id} url={url} name={name} gross={gross} hoehe={bildHoehe} />
      ) : pdfInline && kannPdfImRahmen ? (
        <PdfRahmen key={beleg.id} url={url} name={name} hoehe={hoehe} />
      ) : (
        <PdfKarte url={url} beleg={beleg} name={name} />
      )}
    </figure>
  )
}

function Bild({ url, name, gross, hoehe }: { url: string; name: string; gross: boolean; hoehe: string }) {
  const [stand, setStand] = useState<'laedt' | 'fertig' | 'fehler'>('laedt')

  if (stand === 'fehler') return <LadeFehler />

  const img = (
    <img
      src={url}
      alt={`Beleg ${name}`}
      onLoad={() => setStand('fertig')}
      onError={() => setStand('fehler')}
      className={cx('rounded-card border border-line bg-sunken object-contain', gross ? 'w-full' : cx(hoehe, 'w-full'), stand === 'laedt' && 'min-h-48')}
    />
  )

  return (
    <div className="relative">
      {stand === 'laedt' ? <Loading className="absolute inset-0 grid place-items-center">Beleg wird geladen …</Loading> : null}
      {gross ? (
        // Focusable, so that the arrow keys move the enlarged picture without a mouse.
        <div role="region" aria-label={`Beleg ${name}, vergrößert`} tabIndex={0} className="max-h-[85dvh] overflow-auto rounded-card">
          <div className="w-[200%]">{img}</div>
        </div>
      ) : (
        img
      )}
    </div>
  )
}

/** A PDF in a frame of the browser's own viewer; the server allows its own pages to frame a stored file. */
export function PdfRahmen({ url, name, hoehe }: { url: string; name: string; hoehe: string }) {
  const [geladen, setGeladen] = useState(false)
  return (
    <div className="relative">
      {geladen ? null : <Loading className="absolute inset-0 grid place-items-center">PDF wird geladen …</Loading>}
      <iframe src={url} title={`PDF ${name}`} onLoad={() => setGeladen(true)} className={cx('w-full rounded-card border border-line bg-sunken', hoehe)} />
      <p className="mt-2 text-sm text-ink-muted">Erscheint das PDF hier nicht, öffnet „In neuem Tab öffnen“ es groß.</p>
    </div>
  )
}

function PdfKarte({ url, beleg, name }: { url: string; beleg: AngezeigterBeleg; name: string }) {
  return (
    <a href={url} target="_blank" rel="noopener" className="flex items-center gap-3 rounded-card border border-line bg-surface px-4 py-4 text-ink no-underline hover:bg-sunken">
      <FileText aria-hidden="true" className="size-8 shrink-0 text-accent" />
      <span className="grid min-w-0">
        <span className="truncate font-semibold">{name}</span>
        <span className="text-sm text-ink-muted tabular-nums">
          {belegArt(beleg)} · {formatBytes(beleg.size)} · in neuem Tab öffnen
        </span>
      </span>
    </a>
  )
}

function LadeFehler() {
  return <Notice kind="error">Der Beleg lässt sich gerade nicht anzeigen. Bitte die Seite neu laden; „Herunterladen“ holt die Datei direkt.</Notice>
}
