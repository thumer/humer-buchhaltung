import { useId, type ReactNode } from 'react'
import type { AbschreibungsJahr } from '../../../api/anlagenverzeichnis.ts'
import { cx } from '../../../ui/cx.ts'
import { formatEuro } from '../../../ui/format.ts'

/**
 * The falling book value of one Wirtschaftsgut as a calm row of bars, one per year of the plan:
 * years before the chosen one solid and quiet, the chosen year in the accent colour, later years
 * only outlined, because they are still plan. A picture to grasp the course at a glance; the plan
 * table next to it is the source of truth, and the caption says the same in words.
 */
export function BuchwertVerlauf({ plan, anschaffungskosten, jahr }: { plan: readonly AbschreibungsJahr[]; anschaffungskosten: number; jahr: number }) {
  const captionId = useId()
  const erstes = plan[0]
  const letztes = plan.at(-1)
  if (!erstes || !letztes || anschaffungskosten <= 0) return null

  return (
    <figure aria-labelledby={captionId} className="grid gap-3">
      <div aria-hidden="true" className="grid gap-1.5">
        <div className="flex items-baseline justify-between gap-4 text-sm text-ink-muted">
          <span>Anschaffungskosten {formatEuro(anschaffungskosten)}</span>
        </div>
        <div className="flex h-32 items-end gap-px border-b border-line-strong sm:gap-1">
          {plan.map((eintrag) => (
            <div
              key={eintrag.jahr}
              // Only a share of the height for drawing; the amounts themselves come from the server.
              style={{ height: `${Math.max((eintrag.buchwertEnde / anschaffungskosten) * 100, 0)}%` }}
              className={cx(
                'min-w-0 flex-1 rounded-t-[3px]',
                eintrag.jahr < jahr && 'bg-ink-faint',
                eintrag.jahr === jahr && 'bg-accent',
                eintrag.jahr > jahr && 'border border-b-0 border-accent',
              )}
            />
          ))}
        </div>
        <div className="flex justify-between text-sm text-ink-muted tabular-nums">
          <span>{erstes.jahr}</span>
          <span>{letztes.jahr}</span>
        </div>
      </div>
      <figcaption id={captionId} className="grid gap-2 text-sm text-ink-muted">
        <span>
          Buchwert am Jahresende: von {formatEuro(erstes.buchwertEnde)} Ende {erstes.jahr} auf {formatEuro(letztes.buchwertEnde)} Ende {letztes.jahr}.
        </span>
        <span aria-hidden="true" className="flex flex-wrap gap-x-5 gap-y-1">
          {erstes.jahr < jahr ? <Legende className="bg-ink-faint">bis {Math.min(jahr - 1, letztes.jahr)}</Legende> : null}
          {plan.some((eintrag) => eintrag.jahr === jahr) ? <Legende className="bg-accent">{`${jahr}, gewähltes Jahr`}</Legende> : null}
          {letztes.jahr > jahr ? <Legende className="border border-accent">geplant</Legende> : null}
        </span>
      </figcaption>
    </figure>
  )
}

function Legende({ className, children }: { className: string; children: ReactNode }) {
  return (
    <span className="inline-flex items-center gap-1.5">
      <span className={cx('inline-block size-3 rounded-[3px]', className)} />
      {children}
    </span>
  )
}
