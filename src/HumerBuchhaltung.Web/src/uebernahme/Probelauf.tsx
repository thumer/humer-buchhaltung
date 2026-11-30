import type { UebernahmeMappenSummen, UebernahmeNichtZugeordnet, UebernahmeProbe, UebernahmeProbeQuartal, UebernahmeProbeZeile } from '../api/uebernahme.ts'
import { Badge, Notice } from '../ui/Feedback.tsx'
import { CheckField } from '../ui/Field.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { statusText, zaehlen, zeilenSatz } from './texte.ts'

/**
 * Step 2: what the Übernahme would do, quarter by quarter. Nothing is stored yet. Changed rows whose
 * Vorschlag is still open can be ticked to replace it.
 */
export function Probelauf({
  probe,
  ersetzen,
  onErsetzenChange,
  fehlerErsetzen,
}: {
  probe: UebernahmeProbe
  ersetzen: ReadonlySet<string>
  onErsetzenChange: (key: string, ersetzen: boolean) => void
  /** Sentences of the server about the rows to replace. */
  fehlerErsetzen: readonly string[]
}) {
  return (
    <div className="grid gap-6">
      <Notice kind="info">
        {probe.neu + probe.geaendert > 0
          ? 'Probelauf: Noch ist nichts gespeichert. Erst „Übernehmen“ unten legt die neuen Zeilen als Vorschläge im Eingang an.'
          : 'Probelauf: Diese Datei bringt nichts Neues; gespeichert wird nichts.'}
      </Notice>

      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        <Zahl label="neu" wert={probe.neu} />
        <Zahl label="schon übernommen" wert={probe.schonUebernommen} />
        <Zahl label="geändert" wert={probe.geaendert} />
        <Zahl label="nicht übernommen" wert={probe.nichtUebernommen} />
      </dl>

      {fehlerErsetzen.length > 0 ? (
        <Notice kind="error">
          {fehlerErsetzen.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}

      {probe.quartale.map((quartal) => (
        <Quartal key={quartal.quartal} quartal={quartal} ersetzen={ersetzen} onErsetzenChange={onErsetzenChange} />
      ))}
    </div>
  )
}

function Zahl({ label, wert }: { label: string; wert: number }) {
  return (
    <div className="grid gap-0.5 rounded-control border border-line bg-surface px-3 py-2">
      <dt className="text-sm text-ink-muted">{label}</dt>
      <dd className="text-xl font-semibold tabular-nums">{wert}</dd>
    </div>
  )
}

function Quartal({
  quartal,
  ersetzen,
  onErsetzenChange,
}: {
  quartal: UebernahmeProbeQuartal
  ersetzen: ReadonlySet<string>
  onErsetzenChange: (key: string, ersetzen: boolean) => void
}) {
  const anzahl = zaehlen(quartal.zeilen)
  const columns: Column<UebernahmeProbeZeile>[] = [
    { key: 'quelle', header: 'Quelle', hideOnPhone: true, cell: (zeile) => <span className="whitespace-nowrap">{zeile.quelle}</span> },
    { key: 'datum', header: 'Datum', hideOnPhone: true, cell: (zeile) => (zeile.zahlungsdatum ? <span className="whitespace-nowrap">{formatDate(zeile.zahlungsdatum)}</span> : '–') },
    { key: 'partner', header: 'Partner', hideOnPhone: true, cell: (zeile) => <span className="[overflow-wrap:anywhere]">{zeile.partner ?? '–'}</span> },
    {
      key: 'text',
      header: 'Text',
      cell: (zeile) => <ZeilenText zeile={zeile} ersetzen={ersetzen.has(zeile.key)} onErsetzenChange={(wert) => onErsetzenChange(zeile.key, wert)} />,
    },
    { key: 'netto', header: 'Netto', align: 'right', cell: (zeile) => <Amount value={zeile.netto} /> },
    { key: 'ust', header: 'USt', align: 'right', hideOnPhone: true, cell: (zeile) => <Amount value={zeile.umsatzsteuer} /> },
    { key: 'status', header: 'Status', hideOnPhone: true, cell: (zeile) => <StatusBadge zeile={zeile} /> },
  ]

  return (
    <section aria-labelledby={`probe-q${quartal.quartal}`} className="grid gap-3">
      <div>
        <h3 id={`probe-q${quartal.quartal}`}>{quartal.bezeichnung}</h3>
        <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {[
            quartal.datei,
            `${anzahl.Neu} neu`,
            `${anzahl.SchonUebernommen} schon übernommen`,
            `${anzahl.Geaendert} geändert`,
            `${anzahl.NichtUebernommen} nicht übernommen`,
          ]
            .filter(Boolean)
            .join(' · ')}
        </p>
        <MappenSummen mappe={quartal.mappe} />
      </div>

      {quartal.hinweise.length > 0 ? (
        <Notice kind="info">
          {quartal.hinweise.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}

      <DataTable
        caption={`Zeilen der Mappe, ${quartal.bezeichnung}`}
        columns={columns}
        rows={quartal.zeilen}
        rowKey={(zeile) => zeile.key}
        rowTone={(zeile) => (zeile.status === 'SchonUebernommen' || zeile.status === 'NichtUebernommen' ? 'quiet' : undefined)}
        dense
        empty="In diesem Quartal hat die Mappe keine Zeilen."
      />

      {quartal.nichtZugeordnet.length > 0 ? <NichtZugeordnet zeilen={quartal.nichtZugeordnet} /> : null}
    </section>
  )
}

function MappenSummen({ mappe }: { mappe: UebernahmeMappenSummen }) {
  const teile = [
    mappe.einnahmenNetto !== null ? `Einnahmen netto ${formatEuro(mappe.einnahmenNetto)}` : null,
    mappe.ausgabenNetto !== null ? `Ausgaben netto ${formatEuro(mappe.ausgabenNetto)}` : null,
    mappe.vorsteuer !== null ? `Vorsteuer ${formatEuro(mappe.vorsteuer)}` : null,
  ].filter(Boolean)
  if (teile.length === 0) return null
  return <p className="text-sm text-ink-muted tabular-nums">Summen laut Mappe: {teile.join(' · ')}</p>
}

function StatusBadge({ zeile }: { zeile: UebernahmeProbeZeile }) {
  const status = statusText[zeile.status]
  return <Badge tone={status.tone}>{status.label}</Badge>
}

/** The text of a row with everything a person should read about it: on a phone also partner, day and source. */
function ZeilenText({ zeile, ersetzen, onErsetzenChange }: { zeile: UebernahmeProbeZeile; ersetzen: boolean; onErsetzenChange: (ersetzen: boolean) => void }) {
  // A row not taken over usually brings its reason from the server; then the own sentence would repeat it.
  const satz = zeile.status === 'NichtUebernommen' && zeile.hinweise.length > 0 ? null : zeilenSatz(zeile)
  const unterwegs = [zeile.partner, zeile.zahlungsdatum ? formatDate(zeile.zahlungsdatum) : null, zeile.quelle].filter(Boolean).join(' · ')
  return (
    <div className="grid min-w-40 gap-1">
      <span className="[overflow-wrap:anywhere]">{zeile.bezeichnung ?? (zeile.abschnitt === 'Eigenleistung' ? 'Eigenleistung' : '–')}</span>
      <span className="text-sm text-ink-muted [overflow-wrap:anywhere] sm:hidden">{unterwegs}</span>
      <span className="sm:hidden">
        <StatusBadge zeile={zeile} />
      </span>
      {satz ? <span className="text-sm text-ink-muted">{satz}</span> : null}
      {zeile.hinweise.map((hinweis) => (
        <span key={hinweis} className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {hinweis}
        </span>
      ))}
      {zeile.status === 'Geaendert' && zeile.ersetzbar ? (
        <CheckField
          className="mt-1 text-[0.9375rem]"
          label="Vorschlag ersetzen"
          hint={ersetzen ? 'Der offene Vorschlag im Eingang wird durch diese Zeile ersetzt.' : 'Ohne Häkchen bleibt der bisherige Vorschlag im Eingang.'}
          checked={ersetzen}
          onChange={(event) => onErsetzenChange(event.target.checked)}
        />
      ) : null}
    </div>
  )
}

function NichtZugeordnet({ zeilen }: { zeilen: readonly UebernahmeNichtZugeordnet[] }) {
  return (
    <div className="grid gap-2 rounded-control bg-sunken px-3.5 py-3">
      <p className="text-sm">Diese Zeilen der Mappe hat das Werkzeug nicht zugeordnet; sie werden nicht übernommen.</p>
      <ul className="grid gap-2 text-sm">
        {zeilen.map((zeile) => (
          <li key={zeile.quelle} className="grid gap-0.5">
            <span>
              <span className="font-semibold">{zeile.quelle}</span> – {zeile.grund}
            </span>
            {zeile.zellen.length > 0 ? <span className="text-ink-muted [overflow-wrap:anywhere]">{zeile.zellen.join(' · ')}</span> : null}
          </li>
        ))}
      </ul>
    </div>
  )
}
