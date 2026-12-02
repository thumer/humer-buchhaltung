import { useQuery } from '@tanstack/react-query'
import { useLocation } from '@tanstack/react-router'
import { ExternalLink, FileText } from 'lucide-react'
import { useEffect, type ReactNode } from 'react'
import { errorText } from '../api/queries.ts'
import { unterlageDateiAdresse, unterlagenKeys, unterlageQuery, wartetAuf, type UnterlagenOrt, type UnterlageView } from '../api/unterlagen.ts'
import { cx } from '../ui/cx.ts'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { formatDate } from '../ui/format.ts'
import { PageHeader } from '../ui/Layout.tsx'
import { hinweisDauertLaenger, hinweisErkannt, hinweisErkennungDauertLaenger, jahreText, suchstand, unterlageArten } from './texte.ts'
import { useNachfrageFrist } from './useNachfrageFrist.ts'

/**
 * One version of a Unterlage with all its sections word for word – where a citation of the Assistent leads. The cited
 * section (`#abschnitt-3` in the address) is scrolled to and marked. Below the data: the original file and, where given,
 * the address of the source. A replaced version says so and leads to the newer one.
 */
export function UnterlageAnsicht({
  ort,
  id,
  zurueck,
  neuere,
}: {
  ort: UnterlagenOrt
  id: string
  zurueck: ReactNode
  neuere: (unterlage: UnterlageView) => ReactNode
}) {
  const detail = useQuery(unterlageQuery(ort, id))
  const warten = wartetAuf(detail.data ? [detail.data.unterlage] : undefined)
  const dauertLaenger = useNachfrageFrist(unterlagenKeys.detail(ort, id), warten)
  const hash = useLocation({ select: (location) => location.hash })
  const markiert = /^abschnitt-(\d+)$/.exec(hash)?.[1]

  useEffect(() => {
    if (detail.data && markiert) document.getElementById(`abschnitt-${markiert}`)?.scrollIntoView({ block: 'start' })
  }, [detail.data, markiert])

  if (detail.isPending) return <Loading />
  if (detail.isError) {
    return (
      <div className="grid gap-4">
        {zurueck}
        <Notice kind="error">{errorText(detail.error)}</Notice>
      </div>
    )
  }

  const { unterlage, abschnitte, ersetztDurch } = detail.data
  const stand = suchstand(unterlage)
  return (
    <div className="grid gap-6">
      {zurueck}
      <PageHeader
        title={unterlage.titel}
        lead={
          <>
            {unterlageArten[unterlage.art]} · Veranlagungsjahr {jahreText(unterlage)} · {unterlage.herausgeber} · Stand {formatDate(unterlage.stand)}
          </>
        }
      />
      <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
        <span title={stand.erklaerung}>
          <Badge tone={stand.tone}>{stand.text}</Badge>
        </span>
        <a href={unterlageDateiAdresse(ort, unterlage.id)} target="_blank" rel="noopener" className="inline-flex min-h-11 items-center gap-1.5">
          <FileText aria-hidden="true" className="size-4" />
          {unterlage.dateiname ? `Original: ${unterlage.dateiname}` : 'Original als Text'}
        </a>
        {unterlage.quelleAdresse ? (
          <a href={unterlage.quelleAdresse} target="_blank" rel="noopener noreferrer" className="inline-flex min-h-11 items-center gap-1.5 [overflow-wrap:anywhere]">
            <ExternalLink aria-hidden="true" className="size-4 shrink-0" />
            Zur Quelle
          </a>
        ) : null}
      </div>
      <p className="text-sm text-ink-muted">{stand.erklaerung}</p>
      {unterlage.texterkennung === 'Erkannt' ? <Notice kind="warning">{hinweisErkannt}</Notice> : null}
      {dauertLaenger ? <Notice kind="info">{warten === 'texterkennung' ? hinweisErkennungDauertLaenger : hinweisDauertLaenger}</Notice> : null}
      {ersetztDurch ? <Notice kind="info">Diese Fassung ist ersetzt: {neuere(ersetztDurch)}</Notice> : null}

      <ol className="grid gap-3" aria-label="Abschnitte">
        {abschnitte.map((abschnitt) => (
          <li
            key={abschnitt.nr}
            id={`abschnitt-${abschnitt.nr}`}
            aria-current={String(abschnitt.nr) === markiert ? 'location' : undefined}
            className={cx(
              'scroll-mt-20 rounded-card border p-4 sm:p-5',
              String(abschnitt.nr) === markiert ? 'border-accent bg-accent-soft' : 'border-line bg-surface',
            )}
          >
            <p className="text-xs text-ink-muted">
              Abschnitt {abschnitt.nr}
              {abschnitt.seite !== null ? ` · Seite ${abschnitt.seite}` : null}
            </p>
            {abschnitt.ueberschrift ? <h2 className="mt-1 text-base font-semibold [overflow-wrap:anywhere]">{abschnitt.ueberschrift}</h2> : null}
            <p className="mt-2 whitespace-pre-wrap [overflow-wrap:anywhere]">{abschnitt.text}</p>
          </li>
        ))}
      </ol>
    </div>
  )
}
