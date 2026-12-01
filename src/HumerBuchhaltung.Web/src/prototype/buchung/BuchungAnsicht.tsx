import { useId, type ReactNode } from 'react'
import { formatDate, formatPercent } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import type { BuchungEingabe, PrototypStammdaten } from '../model.ts'
import { Summen } from './Teile.tsx'
import { summeBuchung } from '../calc.ts'
import { kategorieVon, schluesselVon, zahlungswege } from './werte.ts'

/**
 * A Buchung that can no longer be changed, shown calmly like a receipt instead of as a form
 * of locked fields: who, when, how paid, the positions and the sums.
 */
export function BuchungAnsicht({ eingabe, stammdaten }: { eingabe: BuchungEingabe; stammdaten: PrototypStammdaten }) {
  const partner = stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)
  const anlage = stammdaten.anlagen.find((entry) => entry.id === eingabe.anlageId)
  const id = useId()

  return (
    <div className="grid gap-8">
      <dl className="grid gap-x-6 gap-y-4 sm:grid-cols-2">
        <Angabe label="Geschäftspartner" breit>
          <span className="text-lg font-semibold">{partner?.name ?? 'Unbekannt'}</span>
        </Angabe>
        <Angabe label="Art">{eingabe.art}</Angabe>
        <Angabe label="Belegnummer">{eingabe.belegnummer}</Angabe>
        <Angabe label="Belegdatum">{formatDate(eingabe.belegdatum)}</Angabe>
        <Angabe label="Leistungsdatum">{eingabe.leistungsdatum ? formatDate(eingabe.leistungsdatum) : 'wie Belegdatum'}</Angabe>
        <Angabe label="Bezahlt">
          {zahlungswege[eingabe.zahlungsweg].label}
          {eingabe.zahlungsdatum ? ` am ${formatDate(eingabe.zahlungsdatum)}` : ''}
        </Angabe>
        {anlage || stammdaten.anlagen.length > 0 ? <Angabe label="Technische Anlage">{anlage?.name ?? 'Keine bestimmte'}</Angabe> : null}
        {eingabe.begruendung ? (
          <Angabe label="Begründung" breit>
            {eingabe.begruendung}
          </Angabe>
        ) : null}
      </dl>

      <section aria-labelledby={`${id}-positionen`} className="grid gap-3">
        <h2 id={`${id}-positionen`} className="text-xl">
          {eingabe.positionen.length === 1 ? 'Position' : `${eingabe.positionen.length} Positionen`}
        </h2>
        <ul className="divide-y divide-line rounded-card border border-line bg-surface">
          {eingabe.positionen.map((position, index) => {
            const schluessel = schluesselVon(stammdaten.steuerschluessel, position.steuerschluessel) ?? { label: position.steuerschluessel }
            return (
              <li key={index} className="flex flex-wrap items-start justify-between gap-x-6 gap-y-1 px-4 py-3.5">
                <span className="grid min-w-0 gap-0.5">
                  <span className="font-semibold [overflow-wrap:anywhere]">{position.bezeichnung}</span>
                  <span className="text-sm text-ink-muted">
                    {kategorieVon(stammdaten.kategorien, position.kategorieId)?.name ?? 'Ohne Kategorie'} · {schluessel.label}
                    {position.privatanteilProzent ? ` · ${formatPercent(position.privatanteilProzent)} privat` : ''}
                  </span>
                </span>
                <span className="ml-auto grid justify-items-end gap-0.5 text-right">
                  <Amount value={position.brutto} className="font-semibold" />
                  <span className="text-sm text-ink-muted">
                    netto <Amount value={position.netto} /> · USt <Amount value={position.ust} />
                  </span>
                </span>
              </li>
            )
          })}
        </ul>
      </section>

      <Summen betraege={summeBuchung(eingabe)} />
    </div>
  )
}

function Angabe({ label, breit, children }: { label: string; breit?: boolean; children: ReactNode }) {
  return (
    <div className={breit ? 'grid gap-0.5 sm:col-span-2' : 'grid gap-0.5'}>
      <dt className="text-[0.9375rem] text-ink-muted">{label}</dt>
      <dd className="[overflow-wrap:anywhere]">{children}</dd>
    </div>
  )
}
