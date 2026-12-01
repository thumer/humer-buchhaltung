import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { uebernahmeVergleichQuery, type UebernahmeVergleichQuartal, type UebernahmeVergleichsZeile, type UvaZeitraumStatus } from '../api/uebernahme.ts'
import { Button } from '../ui/Button.tsx'
import { Badge, EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDateTime, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'

const uvaStatusText: Record<UvaZeitraumStatus, string> = {
  Offen: 'noch nicht gemeldet',
  Gemeldet: 'gemeldet',
  Berichtigt: 'berichtigt',
}

/**
 * The comparison per quarter: the sums of the workbook beside the confirmed Buchungen and the UVA.
 * Every figure, the differences included, comes from the server.
 */
export function Vergleich({ mandantId, jahr }: { mandantId: string; jahr: number }) {
  const vergleich = useQuery(uebernahmeVergleichQuery(mandantId, jahr))

  if (vergleich.isPending) return <Loading>Der Vergleich wird geladen …</Loading>
  if (vergleich.error) {
    return (
      <div className="grid justify-items-start gap-3">
        <Notice kind="error">{vergleich.error.message}</Notice>
        <Button onClick={() => void vergleich.refetch()}>Erneut versuchen</Button>
      </div>
    )
  }

  const daten = vergleich.data
  if (daten.uebernahmen.length === 0 && daten.quartale.every((quartal) => quartal.zeilen === 0)) {
    return <EmptyState title={`Für ${jahr} ist noch nichts übernommen`}>Nach der ersten Übernahme stehen hier je Quartal die Summen der Mappe neben den Buchungen und der UVA.</EmptyState>
  }

  return (
    <div className="grid gap-8">
      {daten.quartale.map((quartal) => (
        <Quartal key={quartal.kennung} mandantId={mandantId} jahr={jahr} quartal={quartal} />
      ))}

      {daten.uebernahmen.length > 0 ? (
        <div className="grid gap-2">
          <h3>Bisherige Übernahmen {jahr}</h3>
          <ul className="grid gap-1.5">
            {daten.uebernahmen.map((eintrag) => (
              <li key={eintrag.id} className="text-[0.9375rem]">
                {formatDateTime(eintrag.eingereichtAm)} von {eintrag.eingereichtVon}: {formatCount(eintrag.eingereicht, 'Vorschlag', 'Vorschläge')}
                {eintrag.ersetzt > 0 ? `, davon ${eintrag.ersetzt} ersetzt` : null}
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </div>
  )
}

function Quartal({ mandantId, jahr, quartal }: { mandantId: string; jahr: number; quartal: UebernahmeVergleichQuartal }) {
  const columns: Column<UebernahmeVergleichsZeile>[] = [
    {
      key: 'bezeichnung',
      header: <span className="max-sm:sr-only">Bezeichnung</span>,
      // On a phone the result of the comparison stands under the name, so that the amounts fit.
      cell: (zeile) => (
        <span className="grid justify-items-start gap-1">
          <span className="font-medium">{zeile.bezeichnung}</span>
          <span className="sm:hidden">
            <Abgleich zeile={zeile} />
          </span>
        </span>
      ),
    },
    {
      key: 'mappe',
      header: 'Mappe',
      align: 'right',
      cell: (zeile) => (
        <span className="grid justify-items-end">
          {zeile.mappe === null ? '–' : <Amount value={zeile.mappe} />}
          {zeile.mappeQuelle ? <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{zeile.mappeQuelle}</span> : null}
        </span>
      ),
    },
    { key: 'buchungen', header: 'Gebucht', align: 'right', cell: (zeile) => <Amount value={zeile.buchungen} /> },
    {
      key: 'uva',
      header: 'UVA',
      align: 'right',
      cell: (zeile) => (
        <span className="grid justify-items-end">
          {zeile.uva === null ? '–' : <Amount value={zeile.uva} />}
          {zeile.kennzahl ? <span className="text-sm text-ink-muted">KZ {zeile.kennzahl}</span> : null}
        </span>
      ),
    },
    { key: 'stimmt', header: 'Abgleich', align: 'right', hideOnPhone: true, cell: (zeile) => <Abgleich zeile={zeile} /> },
  ]

  const uva = quartal.uvaStatus ? uvaStatusText[quartal.uvaStatus] : null

  return (
    <section aria-labelledby={`vergleich-${quartal.kennung}`} className="grid gap-3">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <h3 id={`vergleich-${quartal.kennung}`}>{quartal.bezeichnung}</h3>
        {quartal.zeilen > 0 ? <Badge tone={quartal.stimmt ? 'accent' : 'warning'}>{quartal.stimmt ? 'stimmt' : 'weicht ab'}</Badge> : null}
      </div>

      <p className="text-[0.9375rem] text-ink-muted">
        {formatCount(quartal.zeilen, 'Zeile', 'Zeilen')} übernommen · {quartal.bestaetigt} bestätigt · {quartal.entfernt} abgelehnt oder gelöscht
        {quartal.offen > 0 ? ` · ${quartal.offen} offen` : ''}
      </p>

      {quartal.offenImGemeldeten > 0 ? (
        <Notice kind="error">
          {quartal.offenImGemeldeten === 1 ? 'Eine offene Einnahme gehört' : `${quartal.offenImGemeldeten} offene Einnahmen gehören`} in diesen schon gemeldeten Zeitraum. Im Eingang
          lässt sich {quartal.offenImGemeldeten === 1 ? 'sie' : 'keine davon'} mehr bestätigen; nur noch als Nachtrag auf der Seite UVA mit einer Berichtigung buchen oder ablehnen.
        </Notice>
      ) : null}

      {quartal.offen > 0 ? (
        <Notice kind="warning">
          Erst {quartal.offen === 1 ? 'den offenen Vorschlag' : `die ${quartal.offen} offenen Vorschläge`} im{' '}
          <Link to="/m/$mandantId/eingang" params={{ mandantId }}>
            Eingang
          </Link>{' '}
          bestätigen, dann melden – eine Einnahme in einem schon gemeldeten Quartal lässt sich nur noch als Nachtrag buchen.
        </Notice>
      ) : null}

      {uva ? (
        <p className="text-[0.9375rem]">
          <Link to="/m/$mandantId/uva" params={{ mandantId }} search={{ jahr, zeitraum: quartal.kennung }}>
            UVA {quartal.bezeichnung}: {uva}
          </Link>
        </p>
      ) : null}

      <DataTable caption={`Vergleich ${quartal.bezeichnung}: Mappe, Buchungen und UVA`} columns={columns} rows={quartal.werte} rowKey={(zeile) => zeile.bedeutung} dense />

      {quartal.erklaerungen.length > 0 ? (
        <div className="grid gap-1.5">
          <p className="text-sm font-semibold">Erklärungen</p>
          <ul className="grid gap-1 text-sm text-ink-muted">
            {quartal.erklaerungen.map((erklaerung) => (
              <li key={`${erklaerung.quelle}-${erklaerung.text}`} className="[overflow-wrap:anywhere]">
                <span className="text-ink">{erklaerung.quelle}:</span> {erklaerung.text} <span className="whitespace-nowrap tabular-nums">(netto {formatEuro(erklaerung.netto)}</span>
                , <span className="whitespace-nowrap tabular-nums">USt {formatEuro(erklaerung.umsatzsteuer)})</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </section>
  )
}

/** „stimmt“, or the difference the server found. */
function Abgleich({ zeile }: { zeile: UebernahmeVergleichsZeile }) {
  if (zeile.stimmt) return <Badge tone="accent">stimmt</Badge>
  return (
    <Badge tone="warning">
      {zeile.differenz === null ? (
        'weicht ab'
      ) : (
        <>
          <span className="sr-only">Differenz </span>
          <span className="tabular-nums">{formatEuro(zeile.differenz)}</span>
        </>
      )}
    </Badge>
  )
}
