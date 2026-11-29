import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useId, type ReactNode } from 'react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable } from '../../../ui/Table.tsx'
import { sumEuro } from '../../calc.ts'
import type { AfaJahr, Partner, TechnischeAnlage, WirtschaftsgutMitPlan } from '../../model.ts'
import { buchungQuery } from '../../queries.ts'
import { BuchwertVerlauf } from './BuchwertVerlauf.tsx'
import { endJahrVon, halbesErstesJahr, startJahrVon } from './register.ts'

/**
 * One Wirtschaftsgut opened from the asset register: what it is, and its depreciation plan over
 * all years with the chosen year marked. Only shows; nothing is changed here.
 */
export function WirtschaftsgutDialog({
  wirtschaftsgut,
  anlage,
  lieferant,
  jahr,
  onClose,
}: {
  wirtschaftsgut: WirtschaftsgutMitPlan
  anlage?: TechnischeAnlage
  lieferant?: Partner
  jahr: number
  onClose: () => void
}) {
  const start = startJahrVon(wirtschaftsgut)
  const ende = endJahrVon(wirtschaftsgut)
  const halbjahr = halbesErstesJahr(wirtschaftsgut)
  const imJahr = wirtschaftsgut.plan.find((eintrag) => eintrag.jahr === jahr)
  const planTitelId = useId()
  const angabenTitelId = useId()

  return (
    <Dialog
      size="xl"
      title={wirtschaftsgut.bezeichnung}
      description={anlage ? `Gehört zur technischen Anlage ${anlage.name} (${anlage.standort}).` : undefined}
      onClose={onClose}
    >
      <div className="grid gap-8">
        <div className="grid gap-1">
          <p className="text-xl font-semibold">{endeInWorten(ende, jahr)}</p>
          <p className="text-ink-muted">{standImJahr(jahr, start, imJahr)}</p>
        </div>

        {/* The plan first: it is what the printed sheet cannot show. */}
        <section aria-labelledby={planTitelId} className="grid gap-4">
          <div>
            <h3 id={planTitelId}>Plan über alle Jahre</h3>
            <p className="mt-1 max-w-prose text-ink-muted">
              Der Buchwert ist, was das Wirtschaftsgut laut Plan noch wert ist: die Anschaffungskosten weniger allem, was bis dahin abgeschrieben wurde.
              {halbjahr ? ` ${halbjahrErklaerung(start, ende)}` : null}
            </p>
          </div>
          <BuchwertVerlauf plan={wirtschaftsgut.plan} anschaffungskosten={wirtschaftsgut.anschaffungskosten} jahr={jahr} />
          <PlanTabelle plan={wirtschaftsgut.plan} jahr={jahr} bezeichnung={wirtschaftsgut.bezeichnung} />
        </section>

        <section aria-labelledby={angabenTitelId} className="grid gap-4">
          <h3 id={angabenTitelId}>Angaben</h3>
          <dl className="grid gap-x-8 gap-y-5 sm:grid-cols-2">
            <Angabe label="Technische Anlage">{anlage ? `${anlage.name}, ${anlage.standort}` : 'Keiner Anlage zugeordnet'}</Angabe>
            <Angabe label="Lieferant">{lieferant?.name ?? 'Unbekannt'}</Angabe>
            <Angabe label="In Betrieb seit">{formatDate(wirtschaftsgut.inbetriebnahme)}</Angabe>
            <Angabe label="Anschaffungskosten" hint="Was die Anschaffung netto gekostet hat; das wird über die Jahre abgeschrieben.">
              <Amount value={wirtschaftsgut.anschaffungskosten} />
            </Angabe>
            <Angabe label="Nutzungsdauer" hint="So viele Jahre wird das Wirtschaftsgut voraussichtlich genutzt – und so lange abgeschrieben.">
              {wirtschaftsgut.nutzungsdauerJahre === 1 ? '1 Jahr' : `${wirtschaftsgut.nutzungsdauerJahre} Jahre`}
            </Angabe>
            <Angabe
              label={`Erstes Jahr ${start}`}
              hint={halbjahr ? 'In der zweiten Jahreshälfte in Betrieb genommen (Halbjahresregel).' : 'In der ersten Jahreshälfte in Betrieb genommen.'}
            >
              {halbjahr ? 'Halbe Jahresabschreibung' : 'Volle Jahresabschreibung'}
            </Angabe>
            <Angabe label="Herkunft" className="sm:col-span-2">
              {wirtschaftsgut.buchungId ? (
                <BuchungVerweis buchungId={wirtschaftsgut.buchungId} />
              ) : (
                'Angeschafft, bevor die Bücher hier geführt wurden; dazu gibt es hier keine Buchung.'
              )}
            </Angabe>
          </dl>
        </section>
      </div>
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}

function endeInWorten(ende: number, jahr: number): string {
  if (ende < jahr) return `Abgeschrieben seit Ende ${ende}.`
  return `Abgeschrieben mit Ende ${ende}.`
}

function standImJahr(jahr: number, start: number, imJahr: AfaJahr | undefined): ReactNode {
  if (jahr < start) return `${jahr} war es noch nicht in Betrieb; die Abschreibung beginnt ${start}.`
  if (!imJahr) return `${jahr} wird nichts mehr abgeschrieben; der Buchwert bleibt bei ${formatEuro(0)}.`
  return (
    <>
      {jahr}: Abschreibung <Amount value={imJahr.afa} className="text-ink" />, Buchwert am 31.12. <Amount value={imJahr.buchwertEnde} className="text-ink" />.
    </>
  )
}

function halbjahrErklaerung(start: number, ende: number): string {
  return `Weil es erst in der zweiten Jahreshälfte in Betrieb ging, zählt ${start} nur die halbe Jahresabschreibung (Halbjahresregel). Die andere Hälfte folgt ${ende}; deshalb läuft der Plan ein Jahr länger als die Nutzungsdauer.`
}

function Angabe({ label, hint, className, children }: { label: string; hint?: string; className?: string; children: ReactNode }) {
  return (
    <div className={className}>
      <dt className="text-sm text-ink-muted">{label}</dt>
      <dd className="mt-0.5">
        <span className="font-medium">{children}</span>
        {hint ? <span className="mt-1 block max-w-prose text-sm text-ink-muted">{hint}</span> : null}
      </dd>
    </div>
  )
}

/** The Buchung of the purchase, named by its Beleg number once it has loaded. */
function BuchungVerweis({ buchungId }: { buchungId: string }) {
  const mandantId = useMandantId()
  const { data: buchung } = useQuery(buchungQuery(mandantId, buchungId))
  return (
    <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId }}>
      {buchung ? `Zur Buchung ${buchung.belegnummer} vom ${formatDate(buchung.belegdatum)}` : 'Zur Buchung des Kaufs'}
    </Link>
  )
}

function PlanTabelle({ plan, jahr, bezeichnung }: { plan: AfaJahr[]; jahr: number; bezeichnung: string }) {
  // Before the chosen year done, after it still plan; the chosen year itself is the marked row.
  const ton = (eintrag: AfaJahr) => (eintrag.jahr > jahr ? 'text-ink-muted' : undefined)
  return (
    <DataTable
      caption={`Abschreibungsplan ${bezeichnung}`}
      dense
      rows={plan}
      rowKey={(eintrag) => String(eintrag.jahr)}
      current={plan.some((eintrag) => eintrag.jahr === jahr) ? String(jahr) : undefined}
      columns={[
        {
          key: 'jahr',
          header: 'Jahr',
          cell: (eintrag) => (
            // Beside the year where there is room, below it on a phone.
            <span className={cx('flex flex-wrap items-baseline gap-x-2', ton(eintrag))}>
              <span className="tabular-nums">{eintrag.jahr}</span>
              {eintrag.jahr === jahr ? <span className="text-sm font-semibold text-accent">gewählt</span> : null}
              {eintrag.jahr > jahr ? <span className="text-sm">geplant</span> : null}
            </span>
          ),
          footer: (
            <>
              Summe<span className="max-sm:hidden">, gleich den Anschaffungskosten</span>
            </>
          ),
        },
        {
          key: 'afa',
          header: 'Abschreibung',
          align: 'right',
          cell: (eintrag) => <Amount value={eintrag.afa} className={ton(eintrag)} />,
          footer: <Amount value={sumEuro(plan.map((eintrag) => eintrag.afa))} />,
        },
        {
          key: 'kumuliert',
          header: 'Bisher abgeschrieben',
          align: 'right',
          hideOnPhone: true,
          cell: (eintrag) => <Amount value={eintrag.kumuliert} className={ton(eintrag)} />,
        },
        {
          key: 'buchwert',
          header: (
            <span className="grid">
              <span>Buchwert</span>
              <span>31.12.</span>
            </span>
          ),
          align: 'right',
          cell: (eintrag) => <Amount value={eintrag.buchwertEnde} className={ton(eintrag)} />,
        },
      ]}
    />
  )
}
