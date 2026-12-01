import { Link } from '@tanstack/react-router'
import { CircleAlert, CircleCheck, Info } from 'lucide-react'
import type { Pflichtangabe, RechnungView } from '../api/rechnungen.ts'
import { TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { formatEuro, formatPercent } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { zielVon } from './texte.ts'

/**
 * The sums of an invoice exactly as the server has them and as they will print: net, tax and gross
 * per rate under Regelbesteuerung, or the gross amount with the exemption note of a Kleinunternehmer.
 */
export function Summen({
  rechnung,
  jahr,
  rechnet = false,
  className,
}: {
  rechnung: Pick<RechnungView, 'umsatzsteuer' | 'jeSteuersatz' | 'summeNetto' | 'summeUmsatzsteuer' | 'summeBrutto' | 'befreiungshinweis'>
  jahr?: number
  /** The figures are those of the input before; the server is asked about what is typed now. */
  rechnet?: boolean
  className?: string
}) {
  const regel = rechnung.umsatzsteuer === 'Regelbesteuerung'
  return (
    <div className={cx('relative grid gap-3 rounded-card bg-sunken px-5 py-4', className)} aria-live="polite" aria-busy={rechnet}>
      {rechnet ? <p className="text-sm font-semibold text-ink-muted">Wird berechnet … Die Beträge unten gelten noch für die vorige Eingabe.</p> : null}
      <div className={cx('grid gap-3 transition-opacity', rechnet && 'opacity-40')}>
        {rechnung.summeBrutto === null ? (
          <>
            <dl className="flex items-baseline justify-between gap-4">
              <dt className="text-ink-muted">Summe netto</dt>
              <dd className="text-lg">
                <Amount value={rechnung.summeNetto} />
              </dd>
            </dl>
            <p className="text-sm text-ink-muted">Umsatzsteuer und Gesamtbetrag zeigen sich, sobald es das Regelwerk {jahr ? `für ${jahr} ` : ''}gibt.</p>
          </>
        ) : (
          <>
            {regel ? (
              <dl className="grid gap-1.5">
                {rechnung.jeSteuersatz.map((satz) => (
                  <div key={satz.steuersatzProzent} className="grid gap-1.5">
                    <div className="flex items-baseline justify-between gap-4">
                      <dt className="text-ink-muted">Netto {formatPercent(satz.steuersatzProzent)}</dt>
                      <dd>
                        <Amount value={satz.netto} />
                      </dd>
                    </div>
                    <div className="flex items-baseline justify-between gap-4">
                      <dt className="text-ink-muted">Umsatzsteuer {formatPercent(satz.steuersatzProzent)}</dt>
                      <dd>
                        <Amount value={satz.umsatzsteuer} />
                      </dd>
                    </div>
                  </div>
                ))}
              </dl>
            ) : null}
            <dl className={cx('flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1', regel && 'border-t border-line-strong pt-3')}>
              <dt className="text-[0.9375rem] text-ink-muted">{regel ? 'Gesamtbetrag brutto' : 'Gesamtbetrag'}</dt>
              <dd>
                <Amount value={rechnung.summeBrutto} emphasis />
              </dd>
            </dl>
            {rechnung.befreiungshinweis ? (
              <p className="text-sm">
                <span className="text-ink-muted">Auf der Rechnung steht: </span>„{rechnung.befreiungshinweis}“
              </p>
            ) : null}
          </>
        )}
      </div>
    </div>
  )
}

/**
 * What is still missing before the invoice can be issued, each with the server's sentence and the way
 * to where it is fixed; the hints below; and the number it would get.
 */
export function VorDemAusstellen({
  mandantId,
  rechnung,
  laedt,
  positionVon,
  onFeld,
}: {
  mandantId: string
  rechnung: Pick<RechnungView, 'pflichtangaben' | 'naechsteNummer'> | undefined
  laedt: boolean
  /** The line of the form a finding belongs to (0-based), for „Position 2:“. */
  positionVon: (feld: string) => number | undefined
  /** Puts the focus into a field of the form. */
  onFeld: (feld: string) => void
}) {
  const befunde = rechnung?.pflichtangaben ?? []
  // The Kleinunternehmer limit blocks only until it is confirmed once when issuing.
  const zuBestaetigen = befunde.filter((befund) => befund.blockiert && befund.field === 'grenzeBestaetigt')
  const fehlt = befunde.filter((befund) => befund.blockiert && befund.field !== 'grenzeBestaetigt')
  const hinweise = befunde.filter((befund) => !befund.blockiert)

  return (
    <section aria-labelledby="vor-dem-ausstellen" className="grid gap-4 rounded-card border border-line bg-surface p-5">
      <h2 id="vor-dem-ausstellen" className="text-lg">
        Vor dem Ausstellen
      </h2>
      {!rechnung ? (
        <p className="text-ink-muted">{laedt ? 'Wird geprüft …' : 'Die Prüfung ist gerade nicht möglich.'}</p>
      ) : (
        <>
          {fehlt.length === 0 ? (
            <p className="flex items-start gap-2">
              <CircleCheck aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-accent" />
              Alles da, was die Rechnung braucht.
            </p>
          ) : (
            <div className="grid gap-2">
              <p className="text-ink-muted">Es fehlt noch:</p>
              <ul className="grid gap-3">
                {fehlt.map((befund, stelle) => (
                  <Befund
                    key={`${befund.code}-${befund.field}-${stelle}`}
                    mandantId={mandantId}
                    befund={befund}
                    position={positionVon(befund.field)}
                    onFeld={onFeld}
                  />
                ))}
              </ul>
            </div>
          )}
          {zuBestaetigen.length > 0 ? (
            <div className="grid gap-2">
              <p className="text-ink-muted">Beim Ausstellen einmal zu bestätigen:</p>
              <ul className="grid gap-3">
                {zuBestaetigen.map((befund, stelle) => (
                  <Befund key={`${befund.code}-${stelle}`} mandantId={mandantId} befund={befund} position={undefined} onFeld={onFeld} />
                ))}
              </ul>
            </div>
          ) : null}
          {hinweise.length > 0 ? (
            <div className="grid gap-2">
              <p className="text-ink-muted">Hinweise, die das Ausstellen nicht aufhalten:</p>
              <ul className="grid gap-3">
                {hinweise.map((befund, stelle) => (
                  <Befund
                    key={`${befund.code}-${befund.field}-${stelle}`}
                    mandantId={mandantId}
                    befund={befund}
                    position={positionVon(befund.field)}
                    onFeld={onFeld}
                  />
                ))}
              </ul>
            </div>
          ) : null}
          {rechnung.naechsteNummer ? (
            <p className="border-t border-line pt-4">
              <span className="text-ink-muted">Wird beim Ausstellen vergeben: </span>
              <span className="font-semibold tabular-nums">{rechnung.naechsteNummer}</span>
              <span className="block text-sm text-ink-muted">Fest steht die Nummer erst mit dem Ausstellen; bis dahin hat der Entwurf keine.</span>
            </p>
          ) : null}
        </>
      )}
    </section>
  )
}

function Befund({
  mandantId,
  befund,
  position,
  onFeld,
}: {
  mandantId: string
  befund: Pflichtangabe
  position: number | undefined
  onFeld: (feld: string) => void
}) {
  const ziel = zielVon(befund)
  const Icon = befund.blockiert ? CircleAlert : Info
  return (
    <li className="flex items-start gap-2">
      <Icon aria-hidden="true" className={cx('mt-0.5 size-5 shrink-0', befund.blockiert ? 'text-warning' : 'text-ink-muted')} />
      <span className="grid gap-1">
        <span>
          {position !== undefined ? <span className="font-semibold">Position {position + 1}: </span> : null}
          {befund.text}
        </span>
        {ziel.art === 'stammdaten' ? (
          <Link to="/m/$mandantId/stammdaten/$section" params={{ mandantId, section: ziel.section }} className="justify-self-start text-sm">
            {ziel.label}
          </Link>
        ) : ziel.art === 'feld' ? (
          <TextButton className="justify-self-start text-sm" onClick={() => onFeld(befund.field)}>
            {ziel.label}
          </TextButton>
        ) : null}
      </span>
    </li>
  )
}

/** „825,00 €“ for a sum that may still be missing a rule set. */
export const betragText = (rechnung: Pick<RechnungView, 'summeBrutto' | 'summeNetto'>) => formatEuro(rechnung.summeBrutto ?? rechnung.summeNetto)
