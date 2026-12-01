import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router'
import { useMemo, useState } from 'react'
import { errorText } from '../api/queries.ts'
import { offeneRechnungenQuery, rechnungenJahrQuery, type RechnungView } from '../api/rechnungen.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { buttonLook } from '../ui/Button.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { SelectField, TextField } from '../ui/Field.tsx'
import { Stat } from '../ui/Figures.tsx'
import { formatCount, formatDate } from '../ui/format.ts'
import { Amount, PageHeader, RowTitle, Section, Toolbar } from '../ui/Layout.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { KleinunternehmerZeile } from './Kleinunternehmer.tsx'
import { inhaltKurz, passtZu, standOptionen, standText, type Stand } from './texte.ts'

const route = getRouteApi('/m/$mandantId/rechnungen')

const locale = 'de-AT'

/**
 * The outgoing invoices: what is open on top, then the invoices of the year with every draft first.
 * Writing a new invoice is the one main action. „Offen“ and „Überfällig“ show every open invoice,
 * whatever its year, since money owed does not end with the year.
 */
export function RechnungenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = useNavigate()
  const navigateList = route.useNavigate()
  const stand: Stand = route.useSearch().stand ?? 'alle'
  // The search stays in the page: names are never written into an address.
  const [suche, setSuche] = useState('')

  const liste = useQuery(rechnungenJahrQuery(mandantId, jahr))
  const offen = useQuery(offeneRechnungenQuery(mandantId))

  const nurOffene = stand === 'offen' || stand === 'ueberfaellig'
  const quelle = nurOffene ? offen.data?.rechnungen : liste.data
  const gezeigt = useMemo(() => {
    const text = suche.trim().toLocaleLowerCase(locale)
    return (quelle ?? []).filter(
      (rechnung) =>
        passtZu(rechnung, stand) &&
        (!text ||
          [rechnung.nummer, rechnung.empfaenger.name, rechnung.betreff, inhaltKurz(rechnung)].some((teil) => teil?.toLocaleLowerCase(locale).includes(text))),
    )
  }, [quelle, stand, suche])

  const setStand = (neu: Stand) =>
    void navigateList({
      to: '.',
      search: (vorher) => ({
        ...vorher,
        stand: neu === 'alle' ? undefined : neu,
      }),
      replace: true,
    })
  const oeffnen = (rechnung: RechnungView) =>
    void navigate({
      to: '/m/$mandantId/rechnungen/$rechnungId',
      params: { mandantId, rechnungId: rechnung.id },
    })

  // The server's count once its answer has it; until then the overdue invoices it listed are counted.
  const anzahlUeberfaellig = offen.data?.anzahlUeberfaellig ?? offen.data?.rechnungen.filter((rechnung) => (rechnung.ueberfaelligTage ?? 0) > 0).length ?? 0

  return (
    <>
      <PageHeader
        title="Rechnungen"
        lead="Rechnungen schreiben, als PDF herunterladen und selbst verschicken. Ist das Geld da, „bezahlt am“ bestätigen."
        actions={
          <>
            <Link to="/m/$mandantId/rechnungen/uebernehmen" params={{ mandantId }} className={buttonLook()}>
              Rechnung übernehmen
            </Link>
            <Link to="/m/$mandantId/rechnungen/neu" params={{ mandantId }} className={buttonLook({ variant: 'primary' })}>
              Neue Rechnung
            </Link>
          </>
        }
      />

      <div className="mt-8 grid gap-3 sm:grid-cols-2">
        {offen.isPending ? (
          <Loading>Offene Rechnungen werden geladen …</Loading>
        ) : offen.isError ? (
          <Notice kind="error">{errorText(offen.error)}</Notice>
        ) : (
          <>
            <Stat
              label="Offen"
              amount={offen.data.summe}
              sub={
                offen.data.rechnungen.length === 0
                  ? 'Keine offene Rechnung.'
                  : `${formatCount(offen.data.rechnungen.length, 'Rechnung', 'Rechnungen')} noch nicht bezahlt`
              }
              onOpen={offen.data.rechnungen.length > 0 ? () => setStand('offen') : undefined}
              openHint="Offene Rechnungen anzeigen"
            />
            <Stat
              label="Überfällig"
              value={anzahlUeberfaellig}
              tone={anzahlUeberfaellig > 0 ? 'danger' : 'neutral'}
              sub={
                anzahlUeberfaellig === 0 ? (
                  'Nichts ist über die Zahlungsfrist.'
                ) : (
                  <>
                    <Amount value={offen.data.summeUeberfaellig} /> über die Zahlungsfrist
                  </>
                )
              }
              onOpen={anzahlUeberfaellig > 0 ? () => setStand('ueberfaellig') : undefined}
              openHint="Überfällige Rechnungen anzeigen"
            />
          </>
        )}
      </div>

      <KleinunternehmerZeile mandantId={mandantId} jahr={jahr} />

      <Section
        title={nurOffene ? (stand === 'offen' ? 'Offene Rechnungen' : 'Überfällige Rechnungen') : `Rechnungen ${jahr}`}
        lead={
          nurOffene
            ? 'Aus allen Jahren, die früheste Fälligkeit zuerst. Eine Rechnung öffnen, um die Zahlung zu bestätigen oder zu erinnern.'
            : 'Entwürfe stehen oben. Eine Rechnung öffnen, um sie anzusehen oder weiterzuschreiben.'
        }
      >
        <div className="grid gap-4">
          <Toolbar label="Rechnungen filtern">
            <div className="sm:w-72">
              <TextField label="Suchen" type="search" placeholder="Nummer, Kunde oder Text" value={suche} onChange={(event) => setSuche(event.target.value)} />
            </div>
            <div className="sm:w-64">
              <SelectField label="Stand" value={stand} onChange={(event) => setStand(event.target.value as Stand)}>
                {standOptionen.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </SelectField>
            </div>
          </Toolbar>

          {(nurOffene ? offen.isPending : liste.isPending) ? (
            <Loading>Die Rechnungen werden geladen …</Loading>
          ) : (nurOffene ? offen.isError : liste.isError) ? (
            <Notice kind="error">Die Rechnungen konnten nicht geladen werden. {errorText(nurOffene ? offen.error : liste.error)}</Notice>
          ) : (quelle ?? []).length === 0 && stand === 'alle' ? (
            <EmptyState
              title={`Für ${jahr} gibt es noch keine Rechnung.`}
              action={
                <Link to="/m/$mandantId/rechnungen/neu" params={{ mandantId }} className={buttonLook()}>
                  Erste Rechnung schreiben
                </Link>
              }
            >
              Eine Rechnung beginnt als Entwurf: Kunde und Positionen eintragen, die Vorschau prüfen. Erst mit „Ausstellen“ bekommt sie ihre Nummer, wird als
              Einnahme gebucht und steht als PDF zum Herunterladen bereit.
            </EmptyState>
          ) : (
            <RechnungenTabelle
              rechnungen={gezeigt}
              onOpen={oeffnen}
              leer={suche.trim() ? 'Keine Rechnung passt zur Suche.' : 'Keine Rechnung in diesem Stand.'}
            />
          )}
        </div>
      </Section>
    </>
  )
}

const nachText = (a: string | null | undefined, b: string | null | undefined) => (a ?? '').localeCompare(b ?? '', locale, { numeric: true })

function RechnungenTabelle({ rechnungen, onOpen, leer }: { rechnungen: RechnungView[]; onOpen: (rechnung: RechnungView) => void; leer: string }) {
  const spalten: Column<RechnungView>[] = [
    {
      key: 'nummer',
      header: 'Nummer',
      hideOnPhone: true,
      compare: (a, b) => nachText(a.nummer, b.nummer),
      cell: (rechnung) =>
        rechnung.nummer ? <span className="whitespace-nowrap tabular-nums">{rechnung.nummer}</span> : <span className="text-ink-muted">Entwurf</span>,
    },
    {
      key: 'datum',
      header: 'Datum',
      hideOnPhone: true,
      compare: (a, b) => nachText(a.rechnungsdatum, b.rechnungsdatum),
      firstDescending: true,
      cell: (rechnung) =>
        rechnung.rechnungsdatum ? (
          <span className="whitespace-nowrap tabular-nums">{formatDate(rechnung.rechnungsdatum)}</span>
        ) : (
          <span className="text-ink-muted">
            <span aria-hidden="true">–</span>
            <span className="sr-only">noch keines</span>
          </span>
        ),
    },
    {
      key: 'kunde',
      header: 'Kunde und Inhalt',
      sortLabel: 'Kunde',
      compare: (a, b) => nachText(a.empfaenger.name, b.empfaenger.name),
      cell: (rechnung) => (
        <RowTitle
          title={rechnung.empfaenger.name ?? 'Noch kein Kunde gewählt'}
          sub={
            <>
              {/* On a phone number and date stand here; their columns are left out. */}
              <span className="sm:hidden">
                {rechnung.nummer ?? 'Entwurf'}
                {rechnung.rechnungsdatum ? ` vom ${formatDate(rechnung.rechnungsdatum)}` : ''}
                {' · '}
              </span>
              {inhaltKurz(rechnung) || rechnung.betreff || 'Noch keine Position'}
            </>
          }
        />
      ),
    },
    {
      key: 'betrag',
      header: 'Betrag',
      align: 'right',
      compare: (a, b) => (a.summeBrutto ?? a.summeNetto) - (b.summeBrutto ?? b.summeNetto),
      firstDescending: true,
      cell: (rechnung) => (
        <span className="grid justify-items-end gap-1">
          <Amount value={rechnung.summeBrutto ?? rechnung.summeNetto} />
          {/* On a phone the state stands below the amount, as text that may wrap. */}
          <StandKurz rechnung={rechnung} />
        </span>
      ),
    },
    {
      key: 'stand',
      header: 'Stand',
      hideOnPhone: true,
      cell: (rechnung) => <StandBadge rechnung={rechnung} />,
    },
  ]

  return (
    <DataTable
      caption="Rechnungen"
      columns={spalten}
      rows={rechnungen}
      rowKey={(rechnung) => rechnung.id}
      onOpen={onOpen}
      rowTone={(rechnung) => (rechnung.status === 'Storniert' || rechnung.art === 'Stornorechnung' ? 'quiet' : undefined)}
      empty={leer}
    />
  )
}

export function StandBadge({ rechnung }: { rechnung: RechnungView }) {
  const { text, ton } = standText(rechnung)
  return <Badge tone={ton}>{text}</Badge>
}

const tonFarbe = { neutral: 'text-ink-muted', accent: 'text-accent', warning: 'text-warning', danger: 'text-danger' } as const

/** The state as short text, for the narrow column on a phone. */
function StandKurz({ rechnung }: { rechnung: RechnungView }) {
  const { text, ton } = standText(rechnung)
  return <span className={`max-w-32 text-right text-sm font-semibold sm:hidden ${tonFarbe[ton]}`}>{text}</span>
}
