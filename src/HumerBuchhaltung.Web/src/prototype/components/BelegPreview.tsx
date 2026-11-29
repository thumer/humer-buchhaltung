import { FileText } from 'lucide-react'
import type { ReactNode } from 'react'
import { cx } from '../../ui/cx.ts'
import { formatAmount, formatBytes, formatDate } from '../../ui/format.ts'
import { sumEuro } from '../calc.ts'
import type { Anschrift, Beleg, BelegDatei, Herkunft } from '../model.ts'

const artLabels: Record<Beleg['art'], string> = { Rechnung: 'Rechnung', Gutschrift: 'Gutschrift', Foto: 'Kassenbon' }

/** What kind of document a Beleg is, as a person says it; a file taken or chosen here by its kind of file. */
export function belegArtText(beleg: Pick<Beleg, 'art' | 'datei'>): string {
  if (beleg.datei) return beleg.datei.medientyp.startsWith('image/') ? 'Foto' : 'PDF'
  return artLabels[beleg.art]
}

const herkunftTexte: Record<Herkunft, string> = { Manuell: 'von Hand erfasst', Email: 'per E-Mail', Bank: 'von der Bank', Upload: 'hochgeladen', Foto: 'mit dem Handy fotografiert' }

/** Kind and origin of a Beleg in one line: „Rechnung · per E-Mail am 05.11.2026“. */
export function belegHerkunft(beleg: Pick<Beleg, 'art' | 'datei' | 'quelle' | 'eingegangenAm'>): string {
  return `${belegArtText(beleg)} · ${herkunftTexte[beleg.quelle]} am ${formatDate(beleg.eingegangenAm)}`
}

// Quantities in kWh and prices per kWh carry up to four decimals, unlike amounts of money.
const zahl = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 4 })

/**
 * A Beleg as the document it stands for: an invoice or credit note as a sheet of paper, a
 * receipt as a narrow slip, a photo or PDF taken or chosen in this browser as that file. The
 * paper stays light in the dark theme too. Everything is sized relative to the width it is
 * given, so the same sheet works beside a form on a wide screen and on a phone.
 */
export function BelegPreview({ beleg, className }: { beleg: Beleg; className?: string }) {
  if (beleg.datei) return <BelegDateiPreview datei={beleg.datei} className={className} />

  const label = `${belegArtText(beleg)} ${beleg.nummer} von ${beleg.aussteller.name}`
  return (
    <figure aria-label={label} className={cx('@container w-full', className)}>
      {beleg.art === 'Foto' ? <Kassenbon beleg={beleg} /> : <Blatt beleg={beleg} />}
    </figure>
  )
}

/**
 * A file taken or chosen in this browser: a picture as the picture, a PDF as a card with its name
 * and the way to open it in a new tab. A PDF is not embedded: the Content-Security-Policy keeps
 * documents from blob: addresses out of frames, rightly so.
 */
export function BelegDateiPreview({ datei, className }: { datei: BelegDatei; className?: string }) {
  if (datei.medientyp.startsWith('image/')) {
    return (
      <figure className={className}>
        <img src={datei.url} alt={`Beleg ${datei.name}`} className="max-h-[80dvh] w-full rounded-card border border-line bg-sunken object-contain" />
      </figure>
    )
  }
  return (
    <div className={cx('flex items-center gap-3 rounded-card border border-line bg-surface px-4 py-4', className)}>
      <FileText aria-hidden="true" className="size-8 shrink-0 text-accent" />
      <span className="grid min-w-0">
        <span className="truncate font-semibold">{datei.name}</span>
        <span className="text-sm text-ink-muted tabular-nums">
          PDF · {formatBytes(datei.groesse)} ·{' '}
          <a href={datei.url} target="_blank" rel="noopener">
            in neuem Tab öffnen
          </a>
        </span>
      </span>
    </div>
  )
}

/** An A4 sheet: letterhead, recipient, lines, totals per tax rate. */
function Blatt({ beleg }: { beleg: Beleg }) {
  const gesamt = sumEuro(beleg.summen.map((summe) => summe.brutto))

  return (
    <div className="min-h-[141cqw] bg-paper p-[7cqw] text-[max(10px,2.1cqw)] leading-snug text-paper-ink shadow-md ring-1 ring-paper-line">
      <div className="flex flex-wrap justify-between gap-[3cqw]">
        <AnschriftBlock anschrift={beleg.aussteller} gross />
        <div className="text-right">
          <p className="text-[1.4em] font-semibold">{artLabels[beleg.art]}</p>
          <dl className="mt-[1cqw] grid grid-cols-[auto_auto] justify-end gap-x-[2cqw]">
            <Angabe label="Nummer">{beleg.nummer}</Angabe>
            <Angabe label="Datum">{formatDate(beleg.datum)}</Angabe>
            {beleg.leistungsdatum ? <Angabe label="Leistung">{formatDate(beleg.leistungsdatum)}</Angabe> : null}
          </dl>
        </div>
      </div>

      <div className="mt-[7cqw]">
        <p className="text-[0.85em] text-paper-muted">An</p>
        <AnschriftBlock anschrift={beleg.empfaenger} />
      </div>

      <table className="mt-[7cqw] w-full border-collapse">
        <thead>
          <tr className="border-b border-paper-line text-left text-[0.85em] text-paper-muted">
            <th className="py-[1cqw] font-medium">Bezeichnung</th>
            <th className="py-[1cqw] text-right font-medium">Menge</th>
            <th className="py-[1cqw] text-right font-medium">Preis</th>
            <th className="py-[1cqw] text-right font-medium">USt</th>
            <th className="py-[1cqw] text-right font-medium">Netto</th>
          </tr>
        </thead>
        <tbody>
          {beleg.zeilen.map((zeile, index) => (
            <tr key={index} className="border-b border-paper-line align-top">
              <td className="py-[1.2cqw] pr-[2cqw]">{zeile.bezeichnung}</td>
              <td className="py-[1.2cqw] text-right whitespace-nowrap tabular-nums">
                {zeile.menge === undefined ? '' : `${zahl.format(zeile.menge)} ${zeile.einheit ?? ''}`}
              </td>
              <td className="py-[1.2cqw] pl-[2cqw] text-right whitespace-nowrap tabular-nums">{zeile.einzelpreis === undefined ? '' : zahl.format(zeile.einzelpreis)}</td>
              <td className="py-[1.2cqw] pl-[2cqw] text-right whitespace-nowrap tabular-nums">{zeile.satzProzent} %</td>
              <td className="py-[1.2cqw] pl-[2cqw] text-right whitespace-nowrap tabular-nums">{formatAmount(zeile.netto)}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <dl className="mt-[4cqw] ml-auto grid w-[min(100%,60cqw)] grid-cols-[1fr_auto] gap-x-[3cqw] gap-y-[0.8cqw] tabular-nums">
        {beleg.summen.map((summe) => (
          <SummenZeilen key={summe.satzProzent} satz={summe.satzProzent} netto={summe.netto} ust={summe.ust} />
        ))}
        <dt className="mt-[1cqw] border-t border-paper-ink pt-[1cqw] font-semibold">{beleg.art === 'Gutschrift' ? 'Gutschriftsbetrag' : 'Gesamtbetrag'}</dt>
        <dd className="mt-[1cqw] border-t border-paper-ink pt-[1cqw] text-right font-semibold">{formatAmount(gesamt)} €</dd>
      </dl>

      {beleg.hinweis ? <p className="mt-[7cqw] text-paper-muted">{beleg.hinweis}</p> : null}
    </div>
  )
}

function SummenZeilen({ satz, netto, ust }: { satz: number; netto: number; ust: number }) {
  return (
    <>
      <dt>Netto {satz} %</dt>
      <dd className="text-right">{formatAmount(netto)} €</dd>
      {satz > 0 ? (
        <>
          <dt>USt {satz} %</dt>
          <dd className="text-right">{formatAmount(ust)} €</dd>
        </>
      ) : null}
    </>
  )
}

/** A till receipt: narrow, monospaced, gross amounts per line and the tax per rate at the end. */
function Kassenbon({ beleg }: { beleg: Beleg }) {
  const gesamt = sumEuro(beleg.summen.map((summe) => summe.brutto))

  return (
    <div className="mx-auto w-[min(100%,max(16rem,62cqw))] bg-paper px-[5cqw] py-[6cqw] font-mono text-[max(10px,2.4cqw)] leading-snug text-paper-ink shadow-md ring-1 ring-paper-line">
      <div className="text-center">
        <p className="font-semibold">{beleg.aussteller.name}</p>
        {beleg.aussteller.zeilen.map((zeile) => (
          <p key={zeile}>{zeile}</p>
        ))}
        {beleg.aussteller.uid ? <p>UID {beleg.aussteller.uid}</p> : null}
      </div>
      <p className="mt-[3cqw] flex justify-between gap-2">
        <span>{formatDate(beleg.datum)}</span>
        <span>{beleg.nummer}</span>
      </p>
      <div className="my-[2cqw] border-t border-dashed border-paper-muted" />
      {beleg.zeilen.map((zeile, index) => (
        <p key={index} className="flex justify-between gap-2">
          <span>{zeile.bezeichnung}</span>
          <span className="tabular-nums">{formatAmount(zeile.brutto)}</span>
        </p>
      ))}
      <div className="my-[2cqw] border-t border-dashed border-paper-muted" />
      <p className="flex justify-between gap-2 font-semibold">
        <span>SUMME EUR</span>
        <span className="tabular-nums">{formatAmount(gesamt)}</span>
      </p>
      {beleg.summen.map((summe) => (
        <p key={summe.satzProzent} className="flex justify-between gap-2 text-paper-muted">
          <span>
            {summe.satzProzent} % USt von {formatAmount(summe.netto)}
          </span>
          <span className="tabular-nums">{formatAmount(summe.ust)}</span>
        </p>
      ))}
    </div>
  )
}

function AnschriftBlock({ anschrift, gross }: { anschrift: Anschrift; gross?: boolean }) {
  return (
    <div>
      <p className={cx('font-semibold', gross && 'text-[1.3em]')}>{anschrift.name}</p>
      {anschrift.zeilen.map((zeile) => (
        <p key={zeile}>{zeile}</p>
      ))}
      {anschrift.uid ? <p className="text-paper-muted">UID {anschrift.uid}</p> : null}
    </div>
  )
}

function Angabe({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="text-paper-muted">{label}</dt>
      <dd className="tabular-nums">{children}</dd>
    </>
  )
}
