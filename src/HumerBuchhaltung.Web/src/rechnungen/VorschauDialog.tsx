import { useQuery } from '@tanstack/react-query'
import { ExternalLink } from 'lucide-react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { rechnungVorschauPdfQuery, rechnungVorschauPdfUrl, type Pflichtangabe } from '../api/rechnungen.ts'
import { PdfRahmen } from '../belege/BelegAnzeige.tsx'
import { Button, buttonLook } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { useMediaQuery } from '../ui/useMediaQuery.ts'

/**
 * The saved draft as the PDF it would become if issued now, before anything is issued: the server writes it with the
 * number, dates and everything else it would get, marked „Vorschau“, and stores nothing. The answer is asked for once
 * first, because a frame cannot tell a refusal from a PDF; a refusal is said in a sentence.
 */
export function VorschauDialog({
  mandantId,
  id,
  version,
  onClose,
  onAusstellen,
}: {
  mandantId: string
  id: string
  /** The version just saved; it makes the address of the PDF new after every save. */
  version: number
  onClose: () => void
  onAusstellen: () => void
}) {
  const pruefung = useQuery(rechnungVorschauPdfQuery(mandantId, id, { version }))
  const url = rechnungVorschauPdfUrl(mandantId, id, { version })
  const imRahmen = useMediaQuery('(min-width: 48rem) and (pointer: fine)')

  return (
    <Dialog title="Vorschau der Rechnung" description="So sieht die Rechnung aus, wenn sie ausgestellt wird." size="xl" onClose={onClose}>
      <div className="grid gap-4">
        <p>
          Nummer, Rechnungsdatum und „Zahlbar bis“ sind die, die sie beim Ausstellen heute bekäme, mit dem eingetragenen Rechnungsdatum, wenn eines
          eingetragen ist. Noch ist nichts ausgestellt, gebucht oder abgelegt; deshalb steht quer über der Seite „Vorschau“.
        </p>
        {pruefung.isPending ? (
          <Loading>Die Vorschau wird erstellt …</Loading>
        ) : pruefung.isError ? (
          <Notice kind="warning">{fehlerText(pruefung.error)}</Notice>
        ) : (
          <div className="grid min-w-0 gap-3">
            <div className="flex flex-wrap gap-2">
              <a href={url} target="_blank" rel="noopener" className={buttonLook({ size: 'sm' })}>
                <ExternalLink aria-hidden="true" className="size-4" />
                PDF in neuem Tab öffnen
              </a>
            </div>
            {imRahmen ? <PdfRahmen url={url} name="Vorschau der Rechnung" hoehe="h-[min(65dvh,50rem)]" /> : null}
          </div>
        )}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
        <Button variant="primary" onClick={onAusstellen} disabled={!pruefung.isSuccess}>
          Ausstellen …
        </Button>
      </DialogActions>
    </Dialog>
  )
}

/** Why there is no preview, in the server's words where it gave them. */
function fehlerText(error: unknown): string {
  if (error instanceof ApiError && error.status === 404)
    return 'Für diese Rechnung gibt es keine Vorschau mehr: Sie ist kein Entwurf (mehr). Bitte schließen und die Seite neu laden.'
  if (error instanceof ApiError && error.status === 400) {
    const befunde = Array.isArray(error.extensions['pflichtangaben']) ? (error.extensions['pflichtangaben'] as Pflichtangabe[]) : []
    const fehlt = befunde.filter((befund) => befund.blockiert).map((befund) => befund.text)
    if (fehlt.length > 0) return `Die Vorschau geht erst, wenn nichts mehr fehlt. Es fehlt noch: ${fehlt.join(' ')}`
    const saetze = Object.values(error.fieldErrors).flat()
    if (saetze.length > 0) return `Die Vorschau lässt sich so nicht erstellen: ${saetze.join(' ')}`
  }
  return errorText(error, 'Die Vorschau lässt sich gerade nicht erstellen. Bitte noch einmal versuchen.')
}
