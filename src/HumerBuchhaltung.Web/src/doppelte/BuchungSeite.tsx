import { Link } from '@tanstack/react-router'
import { FileText, Landmark } from 'lucide-react'
import type { ReactNode } from 'react'
import type { BuchungKurzform } from '../api/buchungen.ts'
import { TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Badge } from '../ui/Feedback.tsx'
import { formatCount, formatDate } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { herkunftKurz, zahlungswegText } from './texte.ts'

export type Rolle = 'bleibt' | 'entfaellt'

/** „Bleibt“ in the accent colour, „Entfällt“ quiet: the word says it, the colour only helps. */
export function RolleBadge({ rolle }: { rolle: Rolle }) {
  return rolle === 'bleibt' ? <Badge tone="accent">Bleibt</Badge> : <Badge tone="warning">Entfällt</Badge>
}

function Zeile({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="grid grid-cols-[7.5rem_1fr] gap-x-3 gap-y-0.5 max-[22rem]:grid-cols-1">
      <dt className="text-ink-muted">{term}</dt>
      <dd className="min-w-0 [overflow-wrap:anywhere]">{children}</dd>
    </div>
  )
}

/** Whether the Buchung has its document, and the way to look at it. */
function BelegZeile({ mandantId, buchung, onBelegAnsehen }: { mandantId: string; buchung: BuchungKurzform; onBelegAnsehen: () => void }) {
  if (buchung.belegIds.length > 0) {
    return (
      <span className="flex flex-wrap items-center gap-x-2">
        <FileText aria-hidden="true" className="size-4 shrink-0 text-accent" />
        <span>{buchung.belegIds.length === 1 ? 'Beleg vorhanden' : formatCount(buchung.belegIds.length, 'Beleg', 'Belege')}</span>
        <TextButton onClick={onBelegAnsehen}>
          ansehen<span className="sr-only">: {buchung.belegIds.length === 1 ? 'Beleg' : 'Belege'} von {buchung.belegnummer || 'dieser Buchung'}</span>
        </TextButton>
      </span>
    )
  }
  if (buchung.rechnung) {
    return (
      <Link to="/m/$mandantId/rechnungen/$rechnungId" params={{ mandantId, rechnungId: buchung.rechnung.id }}>
        Rechnung {buchung.rechnung.nummer ?? '(Entwurf)'}
      </Link>
    )
  }
  return <Badge tone="warning">Kein Beleg</Badge>
}

/** How it is paid: the bank line that proves it, a payment typed by hand, or not at all. */
function ZahlungZeile({ buchung }: { buchung: BuchungKurzform }) {
  const [erste] = buchung.bankzeilen
  if (erste) {
    return (
      <span className="grid gap-0.5">
        <span className="flex items-center gap-1.5">
          <Landmark aria-hidden="true" className="size-4 shrink-0 text-accent" />
          {buchung.bankzeilen.length === 1
            ? `Bankzeile vom ${formatDate(erste.buchungsdatum)}, ${erste.bankkontoLabel}`
            : `${buchung.bankzeilen.length} Bankzeilen, die erste vom ${formatDate(erste.buchungsdatum)}`}
        </span>
        {buchung.zahlungsdatum ? <span className="text-sm text-ink-muted">Bezahlt am {formatDate(buchung.zahlungsdatum)}</span> : null}
      </span>
    )
  }
  if (buchung.zahlungsdatum) {
    return (
      <span>
        Bezahlt am {formatDate(buchung.zahlungsdatum)} ({zahlungswegText(buchung)}), ohne Bankzeile
      </span>
    )
  }
  if (buchung.zahlungsweg === 'Entnahme') return <span>Entnahme, ohne Zahlung</span>
  return <Badge tone="warning">unbezahlt</Badge>
}

/**
 * One Buchung of a pair as a person compares it: what it is, where it came from, whether it has its Beleg and its
 * payment, and the way to open it. Which one stays is the server's recommendation.
 */
export function BuchungSeite({
  mandantId,
  buchung,
  rolle,
  onBelegAnsehen,
  className,
}: {
  mandantId: string
  buchung: BuchungKurzform
  rolle: Rolle
  onBelegAnsehen: () => void
  className?: string
}) {
  const herkunft = herkunftKurz(buchung.herkunft)
  return (
    <section
      aria-label={`${rolle === 'bleibt' ? 'Bleibt' : 'Entfällt'}: ${buchung.art} ${buchung.belegnummer}`}
      className={cx('grid min-w-0 content-start gap-3 rounded-control border p-4', rolle === 'bleibt' ? 'border-accent bg-surface' : 'border-line bg-sunken', className)}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <RolleBadge rolle={rolle} />
        <Amount value={buchung.brutto} className="text-lg font-semibold" />
      </div>
      <dl className="grid gap-1.5">
        <Zeile term="Partner">{buchung.partnerName || 'Unbekannter Partner'}</Zeile>
        <Zeile term="Beleg-Nr.">
          {buchung.belegnummer || '–'}
          {/* A Buchung made from a bank line has no number of a Beleg: it carries what the bank line gave. */}
          {buchung.herkunft === 'Bank' && buchung.belegIds.length === 0 ? (
            <span className="block text-sm text-ink-muted">stammt aus der Bankzeile, nicht von einem Beleg</span>
          ) : null}
        </Zeile>
        <Zeile term="Belegdatum">{formatDate(buchung.belegdatum)}</Zeile>
        <Zeile term="Art">{buchung.art}</Zeile>
        {herkunft ? <Zeile term="Entstanden">{herkunft}</Zeile> : null}
        <Zeile term="Beleg">
          <BelegZeile mandantId={mandantId} buchung={buchung} onBelegAnsehen={onBelegAnsehen} />
        </Zeile>
        <Zeile term="Zahlung">
          <ZahlungZeile buchung={buchung} />
        </Zeile>
      </dl>
      {/* What the bank wrote, in full: here a person finds the number of the Beleg on the other side. */}
      {buchung.bankzeilen.map((zeile) => (
        <p key={zeile.id} className="grid gap-0.5 rounded-control border border-line bg-surface px-3 py-2 text-sm [overflow-wrap:anywhere]">
          <span className="text-ink-muted">Text der Bankzeile{buchung.bankzeilen.length > 1 ? ` vom ${formatDate(zeile.buchungsdatum)}` : ''}</span>
          <span>{zeile.text}</span>
        </p>
      ))}
      <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: buchung.id }} className="justify-self-start">
        Buchung öffnen<span className="sr-only">: {buchung.belegnummer || 'ohne Beleg-Nr.'}</span>
      </Link>
    </section>
  )
}
