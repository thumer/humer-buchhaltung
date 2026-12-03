import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useId, type ReactNode } from 'react'
import {
  wirtschaftsgutQuery,
  type AbschreibungsJahr,
  type Buchwertabweichung,
  type WirtschaftsgutDetail,
  type WirtschaftsgutPlan,
} from '../../../api/anlagenverzeichnis.ts'
import { errorText } from '../../../api/queries.ts'
import { useBereiche } from '../../../app/bereiche.ts'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatDate, formatEuro, formatPercent } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable } from '../../../ui/Table.tsx'
import { abgangArtenFuer } from './AbgangDialog.tsx'
import { BuchwertVerlauf } from './BuchwertVerlauf.tsx'
import { zeileName } from '../../../veranlagung/texte.ts'
import { endeInWorten } from './texte.ts'

/**
 * One Wirtschaftsgut opened from the asset register: what it is, and its depreciation plan over
 * all years with the chosen year marked, as the server calculated it with the rules of that year.
 * A book value taken over that differs from the plan is named at the top, not hidden. The actions
 * (change, Abgang) open their own dialog on top; taking an Abgang back needs no dialog, it can be undone.
 */
export function WirtschaftsgutDialog({
  mandantId,
  id,
  bezeichnung,
  jahr,
  busy,
  onAendern,
  onAbgang,
  onAbgangZuruecknehmen,
  onClose,
}: {
  mandantId: string
  id: string
  /** Shown as the title while the plan loads. */
  bezeichnung?: string
  jahr: number
  /** An action started here is still running. */
  busy: boolean
  onAendern: (detail: WirtschaftsgutDetail) => void
  onAbgang: (detail: WirtschaftsgutDetail) => void
  onAbgangZuruecknehmen: (detail: WirtschaftsgutDetail) => void
  onClose: () => void
}) {
  const { data: detail, error, isPending } = useQuery(wirtschaftsgutQuery(mandantId, id, jahr))

  if (isPending || error) {
    return (
      <Dialog size="xl" title={bezeichnung ?? 'Wirtschaftsgut'} onClose={onClose}>
        {error ? <Notice kind="error">{errorText(error, 'Der Plan konnte nicht geladen werden.')}</Notice> : <Loading>Der Plan wird geladen …</Loading>}
        <DialogActions>
          <Button onClick={onClose}>Schließen</Button>
        </DialogActions>
      </Dialog>
    )
  }

  return (
    <Inhalt
      mandantId={mandantId}
      detail={detail}
      jahr={jahr}
      busy={busy}
      onAendern={() => onAendern(detail)}
      onAbgang={() => onAbgang(detail)}
      onAbgangZuruecknehmen={() => onAbgangZuruecknehmen(detail)}
      onClose={onClose}
    />
  )
}

function Inhalt({
  mandantId,
  detail,
  jahr,
  busy,
  onAendern,
  onAbgang,
  onAbgangZuruecknehmen,
  onClose,
}: {
  mandantId: string
  detail: WirtschaftsgutDetail
  jahr: number
  busy: boolean
  onAendern: () => void
  onAbgang: () => void
  onAbgangZuruecknehmen: () => void
  onClose: () => void
}) {
  const { stand, plan } = detail
  const data = stand.data
  const planTitelId = useId()
  const angabenTitelId = useId()
  const bezeichnung = data.bezeichnung ?? 'Wirtschaftsgut'
  const rekonstruiert = plan.jahre.filter((eintrag) => eintrag.rekonstruiert)
  const ende = { letztesJahr: plan.letztesJahr, endetDurchAbgang: plan.endetDurchAbgang, abgangDatum: stand.abgang?.datum ?? null }
  const bereiche = useBereiche(mandantId, jahr)
  const nurArbeitsmittel = bereiche.veranlagung && !bereiche.betrieb
  // The Veranlagung takes some work equipment at once instead of by the plan; then no plan is shown.
  const ohnePlan = plan.veranlagungBehandlung === 'Sofortabzug' || plan.veranlagungBehandlung === 'Mobiliar' ? plan.veranlagungBehandlung : null
  const jahrDerInbetriebnahme = data.inbetriebnahme ? Number(data.inbetriebnahme.slice(0, 4)) : jahr
  const arten = abgangArtenFuer(nurArbeitsmittel)

  return (
    <Dialog size="xl" title={bezeichnung} description={detail.technischeAnlage ? `Gehört zur technischen Anlage ${detail.technischeAnlage.bezeichnung}.` : undefined} onClose={onClose}>
      <div className="grid gap-8">
        {ohnePlan ? null : (
          <div className="grid gap-1">
            <p className="text-xl font-semibold">{endeInWorten(ende, jahr)}.</p>
            <p className="text-ink-muted">{standImJahr(plan)}</p>
          </div>
        )}

        {plan.abweichung ? <AbweichungHinweis abweichung={plan.abweichung} plan={plan} /> : null}

        {ohnePlan ? (
          <section aria-labelledby={planTitelId} className="grid gap-2">
            <h3 id={planTitelId}>In der Arbeitnehmerveranlagung</h3>
            <p className="max-w-prose text-ink-muted">
              {ohnePlan === 'Sofortabzug'
                ? 'Wird in der Veranlagung im Jahr der Anschaffung zur Gänze abgesetzt (geringwertig oder ein Jahr Nutzungsdauer); einen Abschreibungsplan gibt es dafür nicht.'
                : 'Mobiliar wird nicht abgeschrieben: Es zählt im Jahr der Anschaffung bis zum Höchstbetrag, der Rest wird vorgetragen.'}
            </p>
            <p>
              <Link to="/m/$mandantId/veranlagung" params={{ mandantId }} search={{ jahr: jahrDerInbetriebnahme }}>
                Veranlagung {jahrDerInbetriebnahme} öffnen
              </Link>
            </p>
          </section>
        ) : (
          /* The plan first: it is what the printed sheet cannot show. */
          <section aria-labelledby={planTitelId} className="grid gap-4">
            <div>
              <h3 id={planTitelId}>Plan über alle Jahre</h3>
              <p className="mt-1 max-w-prose text-ink-muted">
                Der Buchwert ist, was das Wirtschaftsgut laut Plan noch wert ist: die Anschaffungskosten weniger allem, was bis dahin abgeschrieben wurde.
                {plan.halbeAbschreibungImErstenJahr ? ` ${halbjahrErklaerung(plan)}` : null}
                {rekonstruiert.length > 0
                  ? nurArbeitsmittel
                    ? ` Die Jahre bis ${rekonstruiert.at(-1)?.jahr} liegen vor der Übernahme; sie sind nach demselben Plan nachgerechnet, damit der Verlauf zu sehen ist.`
                    : ` Die Jahre bis ${rekonstruiert.at(-1)?.jahr} liegen vor diesen Büchern; sie sind nach demselben Plan nachgerechnet, damit der Verlauf zu sehen ist.`
                  : null}
              </p>
            </div>
            <BuchwertVerlauf plan={plan.jahre} anschaffungskosten={data.anschaffungskosten ?? 0} jahr={jahr} />
            <PlanTabelle plan={plan} jahr={jahr} bezeichnung={bezeichnung} kosten={data.anschaffungskosten ?? 0} />
          </section>
        )}

        <section aria-labelledby={angabenTitelId} className="grid gap-4">
          <h3 id={angabenTitelId}>Angaben</h3>
          <dl className="grid gap-x-8 gap-y-5 sm:grid-cols-2">
            {data.veranlagungZeile || bereiche.veranlagung ? (
              <Angabe
                label="Arbeitnehmerveranlagung"
                className="sm:col-span-2"
                hint={data.veranlagungZeile ? 'Was davon im Jahr zählt, zeigt die Seite „Veranlagung“.' : 'Ohne Zeile zählt es in der Arbeitnehmerveranlagung nicht.'}
              >
                {data.veranlagungZeile ? zeileName(data.veranlagungZeile) : 'Keine Zeile'}
                {data.veranlagungZeile && data.privatanteilProzent ? `, davon ${formatPercent(data.privatanteilProzent)} privat` : null}
              </Angabe>
            ) : null}
            {nurArbeitsmittel && !detail.technischeAnlage ? null : (
              <Angabe label="Technische Anlage">{detail.technischeAnlage?.bezeichnung ?? 'Keiner Anlage zugeordnet'}</Angabe>
            )}
            <Angabe label="Lieferant">{detail.lieferant?.bezeichnung ?? 'Unbekannt'}</Angabe>
            <Angabe label="In Betrieb seit">{data.inbetriebnahme ? formatDate(data.inbetriebnahme) : '–'}</Angabe>
            <Angabe label="Angeschafft am">{data.anschaffungsdatum ? formatDate(data.anschaffungsdatum) : 'Nicht angegeben'}</Angabe>
            <Angabe
              label="Anschaffungskosten"
              hint={
                ohnePlan
                  ? 'Was die Anschaffung gekostet hat, mit Umsatzsteuer.'
                  : nurArbeitsmittel
                    ? 'Was die Anschaffung gekostet hat, mit Umsatzsteuer; das wird über die Jahre abgeschrieben.'
                    : 'Was die Anschaffung gekostet hat (netto, als Kleinunternehmer mit Umsatzsteuer); das wird über die Jahre abgeschrieben.'
              }
            >
              <Amount value={data.anschaffungskosten ?? 0} />
            </Angabe>
            <Angabe
              label="Nutzungsdauer"
              hint={ohnePlan ? 'So viele Jahre wird es voraussichtlich genutzt.' : 'So viele Jahre wird das Wirtschaftsgut voraussichtlich genutzt – und so lange abgeschrieben.'}
            >
              {data.nutzungsdauerJahre === 1 ? '1 Jahr' : `${data.nutzungsdauerJahre} Jahre`}
              {ohnePlan ? null : (
                <>
                  , je Jahr <Amount value={plan.jahresbetrag} />
                </>
              )}
            </Angabe>
            {ohnePlan ? null : (
              <Angabe
                label={`Erstes Jahr ${plan.erstesJahr}`}
                hint={plan.halbeAbschreibungImErstenJahr ? 'In der zweiten Jahreshälfte in Betrieb genommen (Halbjahresregel).' : 'In der ersten Jahreshälfte in Betrieb genommen.'}
              >
                {plan.halbeAbschreibungImErstenJahr ? 'Halbe Jahresabschreibung' : 'Volle Jahresabschreibung'}
              </Angabe>
            )}
            <Angabe label="Herkunft">
              {detail.buchung ? (
                <BuchungVerweis mandantId={mandantId} buchung={detail.buchung} />
              ) : data.uebernahme ? (
                <>
                  Übernommen zum {data.uebernahme.stichtag ? formatDate(data.uebernahme.stichtag) : '–'} mit einem Buchwert von <Amount value={data.uebernahme.buchwert ?? 0} />
                </>
              ) : (
                'Keine Buchung zugeordnet.'
              )}
            </Angabe>
            {stand.abgang?.art ? (
              <Angabe label="Abgang" className="sm:col-span-2">
                {arten[stand.abgang.art].label} am {stand.abgang.datum ? formatDate(stand.abgang.datum) : '–'}
                {stand.abgang.erloes !== null ? (
                  <>
                    , {arten[stand.abgang.art].erloes} <Amount value={stand.abgang.erloes} />
                  </>
                ) : null}
                {plan.abgang && !ohnePlan ? (
                  <>
                    . {nurArbeitsmittel ? 'Restbuchwert am Tag des Abgangs' : 'Restbuchwert, der mit dem Abgang geht'}: <Amount value={plan.abgang.restbuchwert} />
                  </>
                ) : null}
              </Angabe>
            ) : null}
            {data.note ? (
              <Angabe label="Notiz" className="sm:col-span-2">
                {data.note}
              </Angabe>
            ) : null}
          </dl>
        </section>
      </div>
      <DialogActions className="items-center sm:justify-between">
        {stand.abgang ? (
          <TextButton onClick={onAbgangZuruecknehmen} disabled={busy} className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center">
            Abgang zurücknehmen
          </TextButton>
        ) : (
          <span className="max-sm:hidden" />
        )}
        {/* On a phone one below the other: three buttons side by side would break their words. */}
        <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:flex-col">
          {stand.abgang ? null : (
            <Button onClick={onAbgang} disabled={busy}>
              Abgang erfassen …
            </Button>
          )}
          <Button onClick={onAendern} disabled={busy}>
            Ändern …
          </Button>
          <Button onClick={onClose}>Schließen</Button>
        </div>
      </DialogActions>
    </Dialog>
  )
}

function standImJahr(plan: WirtschaftsgutPlan): ReactNode {
  const { zeile, jahr } = plan
  switch (zeile.verlauf) {
    case 'NochNichtInBetrieb':
      return `${jahr} war es noch nicht in Betrieb; die Abschreibung beginnt ${plan.erstesJahr}.`
    case 'Abgeschrieben':
      return `${jahr} wird nichts mehr abgeschrieben; der Buchwert bleibt bei ${formatEuro(0)}.`
    case 'Ausgeschieden':
      return `${jahr} steht es nicht mehr im Anlagenverzeichnis; es ist ${plan.abgang ? `am ${formatDate(plan.abgang.datum)}` : 'vorher'} ausgeschieden.`
    case 'ScheidetAus':
      return (
        <>
          {jahr}: Abschreibung <Amount value={zeile.abschreibung} className="text-ink" />, dann geht der Restbuchwert von <Amount value={zeile.abgang} className="text-ink" /> mit dem Abgang.
        </>
      )
    default:
      return (
        <>
          {jahr}: Abschreibung <Amount value={zeile.abschreibung} className="text-ink" />, Buchwert am 31.12. <Amount value={zeile.buchwertEnde} className="text-ink" />.
        </>
      )
  }
}

function AbweichungHinweis({ abweichung, plan }: { abweichung: Buchwertabweichung; plan: WirtschaftsgutPlan }) {
  const mehr = abweichung.differenz > 0
  return (
    <Notice kind="warning">
      <span className="block font-semibold">Der übernommene Buchwert weicht vom Plan ab.</span>
      <span className="mt-1 block">
        Übernommen zum 31.12.{abweichung.jahr}: <Amount value={abweichung.uebernommen} />. Laut Plan wären es <Amount value={abweichung.berechnet} /> (Unterschied{' '}
        <Amount value={abweichung.differenz} />
        ). Abgeschrieben wird ab {abweichung.jahr + 1} vom übernommenen Wert weiter, mit derselben Jahresabschreibung; der Plan endet dadurch {mehr ? 'später' : 'früher'}, mit Ende{' '}
        {plan.letztesJahr}. Bitte den Wert mit dem bisherigen Anlagenverzeichnis vergleichen und, falls er falsch ist, unter „Ändern“ berichtigen.
      </span>
    </Notice>
  )
}

function halbjahrErklaerung(plan: WirtschaftsgutPlan): string {
  return `Weil es erst in der zweiten Jahreshälfte in Betrieb ging, zählt ${plan.erstesJahr} nur die halbe Jahresabschreibung (Halbjahresregel); deshalb läuft der Plan ein Jahr länger als die Nutzungsdauer.`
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

/** The Buchung of the purchase, named by its Beleg number. */
function BuchungVerweis({ mandantId, buchung }: { mandantId: string; buchung: { id: string; belegnummer: string; belegdatum: string } }) {
  return (
    <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: buchung.id }}>
      Zur Buchung {buchung.belegnummer} vom {formatDate(buchung.belegdatum)}
    </Link>
  )
}

function PlanTabelle({ plan, jahr, bezeichnung, kosten }: { plan: WirtschaftsgutPlan; jahr: number; bezeichnung: string; kosten: number }) {
  // Before the chosen year done, after it still plan; the chosen year itself is the marked row.
  const ton = (eintrag: AbschreibungsJahr) => (eintrag.jahr > jahr || eintrag.rekonstruiert ? 'text-ink-muted' : undefined)
  const gleichKosten = plan.summeAbschreibung === kosten
  return (
    <DataTable
      caption={`Abschreibungsplan ${bezeichnung}`}
      dense
      rows={plan.jahre}
      rowKey={(eintrag) => String(eintrag.jahr)}
      current={plan.jahre.some((eintrag) => eintrag.jahr === jahr) ? String(jahr) : undefined}
      columns={[
        {
          key: 'jahr',
          header: 'Jahr',
          cell: (eintrag) => (
            // Beside the year where there is room, below it on a phone.
            <span className={cx('flex flex-wrap items-baseline gap-x-2', ton(eintrag))}>
              <span className="tabular-nums">{eintrag.jahr}</span>
              {eintrag.jahr === jahr ? <span className="text-sm font-semibold text-accent">gewählt</span> : null}
              {/* The soft hyphen lets the long word break on a phone, where three columns share the width. */}
              {eintrag.rekonstruiert ? <span className="text-sm">nach{'­'}gerechnet</span> : eintrag.jahr > jahr ? <span className="text-sm">geplant</span> : null}
              {plan.endetDurchAbgang && eintrag.jahr === plan.letztesJahr ? <span className="text-sm">Abgang</span> : null}
            </span>
          ),
          footer: (
            <>
              Summe
              <span className="max-sm:hidden">
                {gleichKosten ? ', gleich den Anschaffungskosten' : plan.abweichung ? ', um den Unterschied der Übernahme anders als die Anschaffungskosten' : ''}
              </span>
            </>
          ),
        },
        {
          key: 'afa',
          header: 'Abschreibung',
          align: 'right',
          cell: (eintrag) => <Amount value={eintrag.abschreibung} className={ton(eintrag)} />,
          footer: <Amount value={plan.summeAbschreibung} />,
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
