import { useId, type Ref } from 'react'
import type { BuchungKurzform, DoppeltesPaar } from '../api/buchungen.ts'
import { Button } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Notice } from '../ui/Feedback.tsx'
import { formatEuro } from '../ui/format.ts'
import { BuchungSeite } from './BuchungSeite.tsx'
import { dazuSatz, grossGeschrieben, staerkeText } from './texte.ts'

/**
 * One pair of Buchungen that likely count the same business case twice: both side by side (one above the other on a
 * phone), which one stays by the server's recommendation, why the server takes them for one case, what merging would
 * do – or why it is not possible – and the two decisions: merge after a preview, or „ist nicht doppelt“.
 */
export function PaarKarte({
  mandantId,
  paar,
  hervorgehoben,
  cardRef,
  beschaeftigt,
  onZusammenfuehren,
  onNichtDoppelt,
  onBelegAnsehen,
}: {
  mandantId: string
  paar: DoppeltesPaar
  /** The pair the address names (`?paar=`): marked until the page is left. */
  hervorgehoben: boolean
  cardRef: Ref<HTMLElement>
  /** A decision about this pair is being saved. */
  beschaeftigt: boolean
  onZusammenfuehren: () => void
  onNichtDoppelt: () => void
  onBelegAnsehen: (buchung: BuchungKurzform) => void
}) {
  const titleId = useId()
  const { bleibt, entfaellt } = paar
  return (
    <article
      ref={cardRef}
      tabIndex={-1}
      aria-labelledby={titleId}
      className={cx('grid gap-5 rounded-card border bg-surface p-4 sm:p-5', hervorgehoben ? 'border-accent ring-2 ring-accent' : 'border-line')}
    >
      <header className="grid gap-1">
        <h2 id={titleId} className="text-lg [overflow-wrap:anywhere]">
          {bleibt.partnerName || 'Unbekannter Partner'} · {formatEuro(bleibt.brutto)}
        </h2>
        <p className="text-ink-muted">{grossGeschrieben(staerkeText[paar.staerke])} derselbe Geschäftsfall, zweimal gebucht.</p>
      </header>

      <div className="grid gap-3 sm:grid-cols-2">
        <BuchungSeite mandantId={mandantId} buchung={bleibt} rolle="bleibt" onBelegAnsehen={() => onBelegAnsehen(bleibt)} />
        <BuchungSeite mandantId={mandantId} buchung={entfaellt} rolle="entfaellt" onBelegAnsehen={() => onBelegAnsehen(entfaellt)} />
      </div>

      <div className="grid gap-1">
        <h3>Woran das zu erkennen ist</h3>
        <ul className="list-disc pl-5 text-ink-muted">
          {paar.gruende.map((grund) => (
            <li key={grund.grund}>{grund.text}</li>
          ))}
        </ul>
      </div>

      {paar.nichtMoeglich ? (
        <Notice>
          <span className="font-semibold">Zusammenführen geht hier nicht.</span> {paar.nichtMoeglich.satz}
        </Notice>
      ) : paar.folgen ? (
        <p>
          <span className="font-semibold">Beim Zusammenführen</span> bleibt die eine Buchung. {dazuSatz(paar.folgen)} Die andere wird gelöscht, nicht
          storniert. {paar.folgen.satz}
        </p>
      ) : null}

      <div className="flex flex-wrap gap-2 max-sm:[&>*]:flex-1">
        {paar.nichtMoeglich ? null : (
          <Button onClick={onZusammenfuehren} disabled={beschaeftigt} aria-haspopup="dialog">
            Zusammenführen …
          </Button>
        )}
        <Button variant="ghost" onClick={onNichtDoppelt} disabled={beschaeftigt}>
          Ist nicht doppelt
        </Button>
      </div>
    </article>
  )
}
