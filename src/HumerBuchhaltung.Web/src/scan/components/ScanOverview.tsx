import { ScanLine, Trash2 } from 'lucide-react'
import { Button } from '../../ui/Button.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { formatCount, formatDate, formatTime } from '../../ui/format.ts'
import { Section } from '../../ui/Layout.tsx'
import { Segmented } from '../../ui/Segmented.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { MAX_PAGES } from '../pageList.ts'
import type { ScanPage, ScanPages } from '../pages.ts'
import { isTooDark } from '../quality.ts'
import { SCAN_FILTERS } from '../settings.ts'
import { cameraProblemTexts, type ScanControls } from '../useScanControls.tsx'
import { PageGrid } from './PageGrid.tsx'

/**
 * Why „Scannen“ does not open the camera in the page, and what it does instead. Shown before
 * the first page and in the overview.
 */
export function CameraFallbackNotice({ controls, className }: { controls: ScanControls; className?: string }) {
  if (!controls.problem) return null
  const instead =
    controls.problem === 'notfound' || window.matchMedia('(pointer: fine)').matches
      ? '„Scannen“ öffnet deshalb die Dateiauswahl: ein Foto des Belegs wählen, die Kanten werden darin gesucht.'
      : '„Scannen“ öffnet deshalb die Kamera-App; danach werden die Kanten im Foto gesucht.'
  const settings = controls.problem === 'denied' ? ' Wer die Kamera doch erlauben will: in den Einstellungen des Browsers für diese Seite.' : ''
  return (
    <Notice kind="info" className={className}>
      {cameraProblemTexts[controls.problem]} {instead}
      {settings}
    </Notice>
  )
}

/**
 * The pages of a scan: messages about them, the look of all pages, the pages themselves with
 * their actions, and „Weitere Seite scannen“ and „Verwerfen“. The screen around it adds its own
 * main action (store, take over) below.
 */
export function ScanOverview({ scan, controls, disabled }: { scan: ScanPages; controls: ScanControls; disabled?: boolean }) {
  const toast = useToast()
  const pages = scan.pages
  const darkPages = pages.map((page, index) => ({ page, number: index + 1 })).filter(({ page }) => page.status === 'ready' && isTooDark(page.paperLevel))
  const failed = pages.filter((page) => page.status === 'failed').length

  function removePage(page: ScanPage, number: number) {
    const undo = scan.remove(page.id)
    toast({ text: `Seite ${number} entfernt.`, undo })
  }

  function discard() {
    const count = pages.length
    const undo = scan.discardAll()
    toast({ text: `${formatCount(count, 'Seite', 'Seiten')} verworfen.`, undo })
  }

  return (
    <Section title={formatCount(pages.length, 'Seite', 'Seiten')} lead="Eine Seite antippen, um die Ecken nachzuziehen oder sie neu aufzunehmen.">
      <div className="grid gap-4">
        {scan.restored ? (
          <Notice kind="info">
            {formatCount(scan.restored.count, 'Seite', 'Seiten')} vom {formatDate(new Date(scan.restored.createdAt))}, {formatTime(new Date(scan.restored.createdAt))} Uhr{' '}
            {scan.restored.count === 1 ? 'war' : 'waren'} noch nicht abgelegt und {scan.restored.count === 1 ? 'ist' : 'sind'} wieder da.
          </Notice>
        ) : null}
        {scan.persistence === 'unavailable' ? (
          <Notice kind="warning">Dieser Browser behält die Seiten nicht, wenn die Seite neu geladen oder geschlossen wird. Bitte zuerst ablegen.</Notice>
        ) : null}
        <CameraFallbackNotice controls={controls} />
        {controls.photoError ? <Notice kind="error">{controls.photoError}</Notice> : null}
        {controls.analysing ? <Loading>Kanten werden gesucht …</Loading> : null}
        {darkPages.map(({ page, number }) => (
          <Notice key={page.id} kind="warning">
            <span className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
              <span>Seite {number} ist sehr dunkel und dadurch schwer lesbar. Besser mit mehr Licht neu aufnehmen.</span>
              <Button size="sm" disabled={disabled} onClick={() => controls.retake(page)}>
                Seite {number} neu aufnehmen
              </Button>
            </span>
          </Notice>
        ))}
        {failed > 0 ? (
          <Notice kind="error">
            {failed === 1 ? 'Eine Seite ließ' : `${failed} Seiten ließen`} sich nicht entzerren. Bitte antippen und neu aufnehmen oder entfernen.
          </Notice>
        ) : null}
        {scan.full ? <Notice kind="info">Mehr als {MAX_PAGES} Seiten passen nicht in einen Scan. Den Rest bitte als eigenen Beleg scannen.</Notice> : null}

        <Segmented
          label="Darstellung"
          value={scan.filter}
          onValueChange={scan.setFilter}
          options={SCAN_FILTERS}
          disabled={disabled}
          hint="„Farbe“ macht das Papier weiß und gleicht Schatten aus; Stempel, Unterschriften und Markierungen bleiben, wie sie sind. Graustufen und Schwarz-Weiß sind kleiner, Schwarz-Weiß kann blasse Schrift verlieren."
        />

        <PageGrid
          pages={pages}
          disabled={disabled}
          onOpen={controls.editPage}
          onRotate={(page) => scan.rotate(page.id)}
          onMove={(page, delta) => scan.move(page.id, delta)}
          onRemove={removePage}
        />

        <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
          <Button onClick={controls.startScan} disabled={disabled || scan.full}>
            <ScanLine aria-hidden="true" className="size-5" />
            Weitere Seite scannen
          </Button>
          <Button variant="ghost" onClick={discard} disabled={disabled}>
            <Trash2 aria-hidden="true" className="size-5" />
            Verwerfen
          </Button>
        </div>
      </div>
    </Section>
  )
}
