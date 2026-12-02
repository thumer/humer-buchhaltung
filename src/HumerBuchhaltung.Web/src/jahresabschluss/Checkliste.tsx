import { Link } from '@tanstack/react-router'
import { ChevronRight, CircleCheck, CircleX, TriangleAlert } from 'lucide-react'
import type { ReactNode } from 'react'
import type { Pruefpunkt, PruefpunktStand } from '../api/jahresabschluss.ts'
import { cx } from '../ui/cx.ts'
import { Amount } from '../ui/Layout.tsx'

const zeichen: Record<PruefpunktStand, { icon: ReactNode; text: string; farbe: string }> = {
  Erledigt: { icon: <CircleCheck aria-hidden className="size-5" />, text: 'erledigt', farbe: 'text-accent' },
  Hinweis: { icon: <TriangleAlert aria-hidden className="size-5" />, text: 'Hinweis', farbe: 'text-warning' },
  Hindert: { icon: <CircleX aria-hidden className="size-5" />, text: 'hindert den Abschluss', farbe: 'text-danger' },
}

const reihenfolge: PruefpunktStand[] = ['Hindert', 'Hinweis', 'Erledigt']

/**
 * The checklist of a year as the server calculated it: one row per point, with its state, what it says and, where something
 * is to be done, the way to the page where it is done. What hinders comes first, then the hints, then what is done.
 */
export function Checkliste({ mandantId, jahr, punkte }: { mandantId: string; jahr: number; punkte: Pruefpunkt[] }) {
  const sortiert = [...punkte].sort((a, b) => reihenfolge.indexOf(a.stand) - reihenfolge.indexOf(b.stand))
  return (
    <ul className="divide-y divide-line overflow-hidden rounded-card border border-line bg-surface">
      {sortiert.map((punkt) => (
        <li key={`${punkt.art}-${punkt.titel}`} className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 px-4 py-3.5">
          <span className={cx('mt-0.5', zeichen[punkt.stand].farbe)}>{zeichen[punkt.stand].icon}</span>
          <div className="min-w-0">
            <p className="flex flex-wrap items-baseline justify-between gap-x-4">
              <span className="font-semibold">
                {punkt.titel}
                <span className="sr-only"> – {zeichen[punkt.stand].text}</span>
              </span>
              {punkt.betrag !== null && punkt.stand !== 'Erledigt' ? <Amount value={punkt.betrag} /> : null}
            </p>
            <p className="mt-0.5 text-ink-muted [overflow-wrap:anywhere]">{punkt.text}</p>
            <Ziel mandantId={mandantId} jahr={jahr} punkt={punkt} />
          </div>
        </li>
      ))}
    </ul>
  )
}

const zielLink = 'mt-1.5 inline-flex min-h-11 items-center gap-1 font-medium sm:min-h-0'

function Weiter({ children }: { children: string }) {
  return (
    <>
      {children}
      <ChevronRight aria-hidden className="size-4" />
    </>
  )
}

/** Where a point is done; nothing for the end of the year, which only takes waiting, and nothing for what is done. */
function Ziel({ mandantId, jahr, punkt }: { mandantId: string; jahr: number; punkt: Pruefpunkt }) {
  const params = { mandantId }
  const erledigt = punkt.stand === 'Erledigt'

  switch (punkt.art) {
    case 'JahrVorbei':
      return null
    case 'Eingang':
      return erledigt ? null : (
        <Link to="/m/$mandantId/eingang" params={params} className={zielLink}>
          <Weiter>Zum Eingang</Weiter>
        </Link>
      )
    case 'Uva':
      return (
        <Link to="/m/$mandantId/uva" params={params} search={{ jahr, ...(punkt.zeitraum ? { zeitraum: punkt.zeitraum } : {}) }} className={zielLink}>
          <Weiter>{erledigt ? `UVA ${jahr} ansehen` : 'Zur UVA'}</Weiter>
        </Link>
      )
    case 'Belege':
      return erledigt ? null : (
        <Link to="/m/$mandantId/belege" params={params} className={zielLink}>
          <Weiter>Zur Belegprüfung</Weiter>
        </Link>
      )
    case 'OhneBeleg':
      return erledigt ? null : (
        <Link to="/m/$mandantId/buchungen" params={params} search={{ jahr, ohneBeleg: true }} className={zielLink}>
          <Weiter>Buchungen ohne Beleg ansehen</Weiter>
        </Link>
      )
    case 'Unbezahlt':
      return erledigt ? null : (
        <Link to="/m/$mandantId/buchungen" params={params} search={{ jahr }} className={zielLink}>
          <Weiter>{`Buchungen ${jahr} ansehen`}</Weiter>
        </Link>
      )
    case 'Anlagen':
      return (
        <Link to="/m/$mandantId/anlagen" params={params} search={{ jahr }} className={zielLink}>
          <Weiter>Zum Anlagenverzeichnis</Weiter>
        </Link>
      )
    case 'Eigenverbrauch':
      return (
        <Link to="/m/$mandantId/eigenverbrauch" params={params} search={{ jahr }} className={zielLink}>
          <Weiter>Zum Eigenverbrauch</Weiter>
        </Link>
      )
    case 'Fahrten':
      return (
        <Link to="/m/$mandantId/fahrten" params={params} search={{ jahr }} className={zielLink}>
          <Weiter>Zur Fahrtenliste</Weiter>
        </Link>
      )
    case 'Vorjahr':
      return (
        <Link to="/m/$mandantId/abschluss" params={params} search={{ jahr: jahr - 1 }} className={zielLink}>
          <Weiter>{`Jahr ${jahr - 1} ansehen`}</Weiter>
        </Link>
      )
    case 'Bank':
      return erledigt ? null : (
        <Link to="/m/$mandantId/bank" params={params} className={zielLink}>
          <Weiter>Zur Bank</Weiter>
        </Link>
      )
    case 'Pruefung':
      return (
        <Link to="/m/$mandantId/pruefung" params={params} search={{ jahr }} className={zielLink}>
          <Weiter>{erledigt ? `Prüfung ${jahr} ansehen` : 'Zur Prüfung'}</Weiter>
        </Link>
      )
    case 'Jahresmappe':
      return (
        <Link to="/m/$mandantId/export" params={params} search={{ jahr }} className={zielLink}>
          <Weiter>Zum Export</Weiter>
        </Link>
      )
  }
}
