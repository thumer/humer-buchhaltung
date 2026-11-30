import { lazy, Suspense } from 'react'
import { Loading } from '../../ui/Feedback.tsx'
import { PageHeader } from '../../ui/Layout.tsx'
import { ZuletztGeschickt } from './beleg-aufnehmen/ZuletztGeschickt.tsx'

// The scanner (camera, edge detection, straightening, PDF) is loaded only when this page opens.
const BelegScannen = lazy(() => import('./beleg-aufnehmen/BelegScannen.tsx').then((module) => ({ default: module.BelegScannen })))

/**
 * Bringing a Beleg into the application with the phone, in two steps: scan (the camera finds the
 * edges, straightens and crops each page, several pages in a row), then store the pages as one
 * PDF. The server keeps it as a Beleg that waits for the Belegprüfung; the same file sent again
 * is recognised and not stored twice. Choosing an existing PDF or photo is the quiet
 * alternative. What was sent lately is listed below with its state.
 */
export function BelegAufnehmenPage() {
  return (
    <>
      <PageHeader title="Beleg aufnehmen" lead="Scannen und ablegen. Geprüft und gebucht wird später, in Ruhe am Schreibtisch." />

      <div className="mt-8 max-w-3xl">
        <Suspense
          fallback={
            <>
              <Loading>Der Scanner wird geladen …</Loading>
              <ZuletztGeschickt />
            </>
          }
        >
          {/* The list goes inside, so that the technical details stay at the very end. */}
          <BelegScannen zuletzt={<ZuletztGeschickt />} />
        </Suspense>
      </div>
    </>
  )
}
