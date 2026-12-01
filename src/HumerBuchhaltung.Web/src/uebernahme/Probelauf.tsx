import type {
  UebernahmeFehlendeZeile,
  UebernahmeMappenSummen,
  UebernahmeNichtZugeordnet,
  UebernahmeProbe,
  UebernahmeProbeQuartal,
  UebernahmeProbeZeile,
} from '../api/uebernahme.ts'
import { Badge, Notice } from '../ui/Feedback.tsx'
import { CheckField } from '../ui/Field.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { DataTable, type Column } from '../ui/Table.tsx'
import { ersetzenErklaerung, standText, statusText, zaehlen, zeilenSatz } from './texte.ts'

/** What a person can tick in the trial run: changed rows to replace, removed rows to hand in again. */
export type Wahl = 'ersetzen' | 'erneut'

export interface Gewaehlt {
  ersetzen: ReadonlySet<string>
  erneut: ReadonlySet<string>
}

/**
 * Step 2: what the Übernahme would do, quarter by quarter. Nothing is stored yet. Changed rows whose
 * Vorschlag is still open can be ticked to replace it, removed rows to hand them in again.
 */
export function Probelauf({
  probe,
  gewaehlt,
  onWahl,
  fehler,
}: {
  probe: UebernahmeProbe
  gewaehlt: Gewaehlt
  onWahl: (wahl: Wahl, key: string, an: boolean) => void
  /** Sentences of the server about the ticked rows. */
  fehler: readonly string[]
}) {
  const waehlbar = probe.quartale.some((quartal) => quartal.zeilen.some((zeile) => zeile.ersetzbar || zeile.erneut))

  return (
    <div className="grid gap-6">
      {probe.speichert ? (
        <Notice kind="info">Probelauf: Noch ist nichts gespeichert. Erst „Übernehmen“ unten speichert, was die Datei bringt.</Notice>
      ) : (
        <Notice kind="info">
          <span className="block">Diese Datei ist genau die zuletzt übernommene; es gibt nichts zu tun.</span>
          {waehlbar ? (
            <span className="mt-1 block">Nur wenn unten eine Zeile zum Ersetzen oder zum erneuten Übernehmen angekreuzt ist, lässt sie sich noch einmal übernehmen.</span>
          ) : null}
        </Notice>
      )}

      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-3">
        <Zahl label="neu" wert={probe.neu} />
        <Zahl label="schon übernommen" wert={probe.schonUebernommen} />
        <Zahl label="verschoben" wert={probe.verschoben} />
        <Zahl label="geändert" wert={probe.geaendert} />
        <Zahl label="nicht übernommen" wert={probe.nichtUebernommen} />
        <Zahl label="nicht mehr in der Mappe" wert={probe.nichtMehrInDerMappe} />
      </dl>

      {fehler.length > 0 ? (
        <Notice kind="error">
          {fehler.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}

      {probe.quartale.map((quartal) => (
        <Quartal key={quartal.quartal} quartal={quartal} gewaehlt={gewaehlt} onWahl={onWahl} />
      ))}
    </div>
  )
}

function Zahl({ label, wert }: { label: string; wert: number }) {
  return (
    <div className="grid content-start gap-0.5 rounded-control border border-line bg-surface px-3 py-2">
      <dt className="text-sm text-ink-muted">{label}</dt>
      <dd className="text-xl font-semibold tabular-nums">{wert}</dd>
    </div>
  )
}

function Quartal({ quartal, gewaehlt, onWahl }: { quartal: UebernahmeProbeQuartal; gewaehlt: Gewaehlt; onWahl: (wahl: Wahl, key: string, an: boolean) => void }) {
  const anzahl = zaehlen(quartal.zeilen)
  const columns: Column<UebernahmeProbeZeile>[] = [
    { key: 'quelle', header: 'Quelle', hideOnPhone: true, cell: (zeile) => <span className="whitespace-nowrap">{zeile.quelle}</span> },
    { key: 'datum', header: 'Datum', hideOnPhone: true, cell: (zeile) => (zeile.zahlungsdatum ? <span className="whitespace-nowrap">{formatDate(zeile.zahlungsdatum)}</span> : '–') },
    { key: 'partner', header: 'Partner', hideOnPhone: true, cell: (zeile) => <span className="[overflow-wrap:anywhere]">{zeile.partner ?? '–'}</span> },
    { key: 'text', header: 'Text', cell: (zeile) => <ZeilenText zeile={zeile} gewaehlt={gewaehlt} onWahl={onWahl} /> },
    { key: 'netto', header: 'Netto', align: 'right', cell: (zeile) => <Amount value={zeile.netto} /> },
    { key: 'ust', header: 'USt', align: 'right', hideOnPhone: true, cell: (zeile) => <Amount value={zeile.umsatzsteuer} /> },
    { key: 'status', header: 'Status', hideOnPhone: true, cell: (zeile) => <StatusBadge zeile={zeile} /> },
  ]
  const zaehlung = [
    `${anzahl.Neu} neu`,
    anzahl.SchonUebernommen > 0 ? `${anzahl.SchonUebernommen} schon übernommen` : null,
    anzahl.Verschoben > 0 ? `${anzahl.Verschoben} verschoben` : null,
    anzahl.Geaendert > 0 ? `${anzahl.Geaendert} geändert` : null,
    anzahl.NichtUebernommen > 0 ? `${anzahl.NichtUebernommen} nicht übernommen` : null,
    quartal.nichtMehrInDerMappe.length > 0 ? `${quartal.nichtMehrInDerMappe.length} nicht mehr in der Mappe` : null,
  ]

  return (
    <section aria-labelledby={`probe-q${quartal.quartal}`} className="grid gap-3">
      <div>
        <h3 id={`probe-q${quartal.quartal}`}>{quartal.bezeichnung}</h3>
        <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">{[quartal.datei, ...zaehlung].filter(Boolean).join(' · ')}</p>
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
        rowTone={(zeile) => (zeile.status === 'Neu' || zeile.status === 'Geaendert' ? undefined : 'quiet')}
        dense
        empty="In diesem Quartal hat die Mappe keine Zeilen."
      />

      {quartal.nichtMehrInDerMappe.length > 0 ? <NichtMehrInDerMappe zeilen={quartal.nichtMehrInDerMappe} /> : null}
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
function ZeilenText({ zeile, gewaehlt, onWahl }: { zeile: UebernahmeProbeZeile; gewaehlt: Gewaehlt; onWahl: (wahl: Wahl, key: string, an: boolean) => void }) {
  // A row not taken over usually brings its reason from the server; then the own sentence would repeat it.
  const satz = zeile.status === 'NichtUebernommen' && zeile.hinweise.length > 0 ? null : zeilenSatz(zeile)
  const unterwegs = [zeile.partner, zeile.zahlungsdatum ? formatDate(zeile.zahlungsdatum) : null, zeile.quelle].filter(Boolean).join(' · ')
  const ersetzen = gewaehlt.ersetzen.has(zeile.key)
  const erneut = gewaehlt.erneut.has(zeile.key)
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
      {zeile.ersetzbar ? (
        <CheckField
          className="mt-1 text-[0.9375rem]"
          label="Vorschlag ersetzen"
          hint={`${ersetzenErklaerung}${ersetzen ? '' : ' Ohne Häkchen bleibt der bisherige Vorschlag unverändert.'}`}
          checked={ersetzen}
          onChange={(event) => onWahl('ersetzen', zeile.key, event.target.checked)}
        />
      ) : null}
      {zeile.erneut ? (
        <CheckField
          className="mt-1 text-[0.9375rem]"
          label="noch einmal übernehmen"
          hint={`Der frühere Vorschlag ist ${standText.Entfernt}. Mit Häkchen kommt die Zeile wieder als Vorschlag in den Eingang.`}
          checked={erneut}
          onChange={(event) => onWahl('erneut', zeile.key, event.target.checked)}
        />
      ) : null}
    </div>
  )
}

/** Rows taken over before that the file no longer has: nothing happens to them by itself. */
function NichtMehrInDerMappe({ zeilen }: { zeilen: readonly UebernahmeFehlendeZeile[] }) {
  return (
    <div className="grid gap-2 rounded-control bg-sunken px-3.5 py-3">
      <p className="text-sm font-semibold">Nicht mehr in der Mappe</p>
      <p className="text-sm">Diese Zeilen wurden früher übernommen, stehen aber nicht mehr in der Mappe. Von selbst ändert sich an ihnen nichts.</p>
      <ul className="grid gap-3 text-sm">
        {zeilen.map((zeile) => (
          <li key={zeile.key} className="grid gap-0.5">
            <span className="flex flex-wrap gap-x-3 gap-y-0.5">
              <span className="font-semibold">{zeile.quelle}</span>
              {zeile.belegnummer ? <span>{zeile.belegnummer}</span> : null}
              <span className="whitespace-nowrap tabular-nums">netto {formatEuro(zeile.netto)}</span>
              <span className="whitespace-nowrap tabular-nums">USt {formatEuro(zeile.umsatzsteuer)}</span>
            </span>
            <span className="text-ink-muted">Stand: {standText[zeile.stand]}</span>
            <span className="[overflow-wrap:anywhere]">{zeile.weg}</span>
          </li>
        ))}
      </ul>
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
