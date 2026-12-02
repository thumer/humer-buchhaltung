import { useState, type ReactNode } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  maxAuszugBytes,
  useImportiereAuszug,
  useVorschauAuszug,
  type BankauszugVorschau,
  type BankimportErgebnis,
  type BankkontoStand,
  type BankVorschauZeile,
} from '../api/bank.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField } from '../ui/Field.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import { formatCount, formatDate } from '../ui/format.ts'
import { Amount, Card } from '../ui/Layout.tsx'
import { formatIban } from './texte.ts'

const beispielName = 'beispiel-auszug.csv'

let beispiel: Promise<string> | undefined

/** The invented statement of the demo, fetched only when asked for: not part of the main bundle, never loaded outside the demo. */
function beispielLaden(): Promise<string> {
  beispiel ??= import('./beispiel-auszug.csv?raw').then((modul) => modul.default)
  return beispiel
}

/** Offers a text as a file to save, from the page's own address so that the security headers allow it. */
function alsDateiSpeichern(text: string, name: string) {
  const url = URL.createObjectURL(new Blob([text], { type: 'text/csv' }))
  const link = document.createElement('a')
  link.href = url
  link.download = name
  link.rel = 'noopener'
  document.body.append(link)
  link.click()
  link.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000)
}

/** A refusal of the server in sentences: the reasons a file was not read, else its one sentence. */
function saetze(error: unknown): { titel?: string; saetze: string[] } {
  if (error instanceof ApiError) {
    const datei = error.fieldErrors['datei']
    if (datei && datei.length > 0) return { titel: error.title, saetze: [...datei] }
    const andere = Object.values(error.fieldErrors).flat()
    if (andere.length > 0) return { saetze: andere }
  }
  return { saetze: [errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.')] }
}

type Stand = { schritt: 'wahl'; fehler: { titel?: string; saetze: string[] } | null } | { schritt: 'vorschau'; datei: File; vorschau: BankauszugVorschau }

/**
 * Importing a statement of one account: choose the file (the CSV export of Mein ELBA, or its PDF list), look at what it
 * would do – new, known already, questionable – and import exactly that file. Questionable lines are taken only when
 * ticked. Nothing is stored before „Importieren“.
 */
export function AuszugImport({
  mandantId,
  konto,
  demo,
  onImportiert,
  onAbbrechen,
}: {
  mandantId: string
  konto: BankkontoStand
  demo: boolean
  onImportiert: (ergebnis: BankimportErgebnis) => void
  onAbbrechen?: () => void
}) {
  const vorschau = useVorschauAuszug(mandantId)
  const importieren = useImportiereAuszug(mandantId)
  const [stand, setStand] = useState<Stand>({ schritt: 'wahl', fehler: null })
  const [fraglich, setFraglich] = useState<ReadonlySet<string>>(new Set())
  const [importFehler, setImportFehler] = useState<{ titel?: string; saetze: string[] } | null>(null)
  // A new key empties the picker, so that the same file can be chosen again after a refusal.
  const [runde, setRunde] = useState(0)

  function ansehen(datei: File) {
    if (datei.size > maxAuszugBytes) {
      setStand({ schritt: 'wahl', fehler: { saetze: ['Die Datei ist größer als 5 MB. Bitte in Mein ELBA einen kürzeren Zeitraum exportieren.'] } })
      setRunde((n) => n + 1)
      return
    }
    setStand({ schritt: 'wahl', fehler: null })
    vorschau.mutate(
      { kontoId: konto.id, file: datei },
      {
        onSuccess: (ergebnis) => {
          setFraglich(new Set())
          setImportFehler(null)
          setStand({ schritt: 'vorschau', datei, vorschau: ergebnis })
        },
        onError: (error) => {
          setStand({ schritt: 'wahl', fehler: saetze(error) })
          setRunde((n) => n + 1)
        },
      },
    )
  }

  async function mitBeispiel(tun: (text: string) => void) {
    try {
      tun(await beispielLaden())
    } catch {
      beispiel = undefined
      setStand({ schritt: 'wahl', fehler: { saetze: ['Der Beispielauszug ließ sich nicht laden. Bitte die Seite neu laden und noch einmal versuchen.'] } })
    }
  }

  function neuWaehlen() {
    setStand({ schritt: 'wahl', fehler: null })
    setRunde((n) => n + 1)
  }

  if (stand.schritt === 'vorschau') {
    const { datei, vorschau: daten } = stand
    const anzahl = daten.neu + fraglich.size
    return (
      <Card className="grid gap-5 p-5 sm:p-6">
        <Vorschau vorschau={daten} dateiName={datei.name} fraglich={fraglich} onFraglichChange={setFraglich} />
        {importFehler ? (
          <Notice kind="error">
            {importFehler.titel ? <span className="block font-semibold">{importFehler.titel}</span> : null}
            {importFehler.saetze.map((satz) => (
              <span key={satz} className="block">
                {satz}
              </span>
            ))}
          </Notice>
        ) : null}
        <p className="text-ink-muted">
          {anzahl === 0
            ? 'Diese Datei bringt nichts Neues; importiert würde nichts.'
            : `Importiert ${anzahl === 1 ? 'wird 1 Zeile' : `werden ${anzahl} Zeilen`}${fraglich.size > 0 ? `, davon ${fraglich.size} fraglich` : ''}. Danach stehen sie unten zum Klären.`}
        </p>
        <div className="flex flex-wrap items-center justify-end gap-2 max-sm:[&>button]:flex-1">
          <Button onClick={neuWaehlen} disabled={importieren.isPending}>
            Andere Datei
          </Button>
          {onAbbrechen ? (
            <Button onClick={onAbbrechen} disabled={importieren.isPending}>
              Abbrechen
            </Button>
          ) : null}
          <Button
            variant="primary"
            disabled={importieren.isPending || anzahl === 0}
            onClick={() => {
              setImportFehler(null)
              importieren.mutate(
                { kontoId: konto.id, file: datei, pruefsumme: daten.pruefsumme, fraglichUebernehmen: [...fraglich] },
                { onSuccess: onImportiert, onError: (error) => setImportFehler(saetze(error)) },
              )
            }}
          >
            {importieren.isPending ? 'Wird importiert …' : 'Importieren'}
          </Button>
        </div>
      </Card>
    )
  }

  const fehler = stand.fehler
  return (
    <Card className="grid gap-4 p-5 sm:p-6">
      <FilePicker
        key={runde}
        label={`Auszug für ${konto.label}`}
        accept=".csv,.pdf,text/csv,application/pdf"
        acceptText="eine CSV-Datei oder ein PDF"
        prompt="Auszug wählen"
        hint={`CSV-Export aus Mein ELBA (Hauptweg) oder PDF-Umsatzliste, höchstens 5 MB. Konto ${formatIban(konto.iban)}. Nach dem Wählen folgt die Vorschau; gespeichert wird dabei nichts.`}
        error={fehler && fehler.saetze.length === 1 && !fehler.titel ? fehler.saetze[0] : undefined}
        disabled={vorschau.isPending}
        onFiles={([datei]) => {
          if (datei) ansehen(datei)
        }}
      />

      {fehler && (fehler.saetze.length > 1 || fehler.titel) ? (
        <Notice kind="error">
          <span className="block font-semibold">{fehler.titel ?? 'Diese Datei lässt sich so nicht importieren:'}</span>
          {fehler.saetze.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}

      {vorschau.isPending ? <Loading>Der Auszug wird gelesen …</Loading> : null}

      {demo ? (
        <div className="grid justify-items-start gap-2 rounded-control bg-sunken px-3.5 py-3">
          <p className="text-sm text-ink-muted">Im Demo-Modus gibt es einen erfundenen Beispielauszug, um den Ablauf auszuprobieren.</p>
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
            <Button
              size="sm"
              disabled={vorschau.isPending}
              onClick={() => void mitBeispiel((text) => ansehen(new File([text], beispielName, { type: 'text/csv' })))}
            >
              Beispielauszug verwenden
            </Button>
            <TextButton onClick={() => void mitBeispiel((text) => alsDateiSpeichern(text, beispielName))}>Beispielauszug herunterladen</TextButton>
          </div>
        </div>
      ) : null}

      {onAbbrechen ? (
        <div className="flex justify-end">
          <Button onClick={onAbbrechen}>Abbrechen</Button>
        </div>
      ) : null}
    </Card>
  )
}

/** What the file would bring: counts, period and sums, then the new and questionable lines; known ones folded away. */
function Vorschau({
  vorschau,
  dateiName,
  fraglich,
  onFraglichChange,
}: {
  vorschau: BankauszugVorschau
  dateiName: string
  fraglich: ReadonlySet<string>
  onFraglichChange: (fraglich: ReadonlySet<string>) => void
}) {
  const [bekannteOffen, setBekannteOffen] = useState(false)
  const neue = vorschau.zeilen.filter((zeile) => zeile.stand === 'Neu')
  const fragliche = vorschau.zeilen.filter((zeile) => zeile.stand === 'Fraglich')
  const bekannte = vorschau.zeilen.filter((zeile) => zeile.stand === 'SchonVorhanden')
  const kontrolle = vorschau.kontrolle

  function umschalten(fingerabdruck: string, an: boolean) {
    const naechste = new Set(fraglich)
    if (an) naechste.add(fingerabdruck)
    else naechste.delete(fingerabdruck)
    onFraglichChange(naechste)
  }

  return (
    <div className="grid gap-5">
      <div>
        <h3 className="text-lg font-semibold">Vorschau</h3>
        <p className="mt-1 text-ink-muted [overflow-wrap:anywhere]">
          {dateiName} · {vorschau.art === 'Pdf' ? 'PDF-Umsatzliste' : 'CSV aus Mein ELBA'} · {formatDate(vorschau.von)} bis {formatDate(vorschau.bis)} ·{' '}
          {formatCount(vorschau.anzahl, 'Zeile', 'Zeilen')}
        </p>
      </div>

      {vorschau.dateiSchonImportiert ? <Notice kind="warning">Diese Datei wurde schon einmal importiert. Verdoppelt wird nichts: Bekannte Zeilen bleiben, wie sie sind.</Notice> : null}

      {vorschau.ausPdf ? (
        <Notice kind="warning">
          <span className="block">Aus PDF gelesen – bitte Summe und Anzahl mit dem Auszug vergleichen.</span>
          {kontrolle ? (
            <span className="mt-1 block text-sm">
              Laut PDF:{' '}
              {[
                kontrolle.anfangssaldo !== null ? <>Anfangssaldo <Amount value={kontrolle.anfangssaldo} /></> : null,
                kontrolle.gutschriften !== null ? <>Gutschriften <Amount value={kontrolle.gutschriften} /></> : null,
                kontrolle.lastschriften !== null ? <>Lastschriften <Amount value={kontrolle.lastschriften} /></> : null,
                kontrolle.endsaldo !== null ? <>Endsaldo <Amount value={kontrolle.endsaldo} /></> : null,
              ]
                .filter(Boolean)
                .map((teil, index) => (
                  <span key={index}>
                    {index > 0 ? ' · ' : null}
                    {teil}
                  </span>
                ))}{' '}
              – die gelesenen Zeilen stimmen damit überein.
            </span>
          ) : null}
          {vorschau.nichtGegengeprueft ? (
            <span className="mt-1 block text-sm font-semibold">Nicht gegengeprüft: Das PDF nennt weder Kontostände noch Summen. Bitte jede Zeile mit dem Auszug vergleichen oder die Umsätze als CSV exportieren.</span>
          ) : null}
        </Notice>
      ) : null}

      {vorschau.kontoNichtGenannt ? (
        <Notice kind="warning">Die Datei nennt kein Konto – bitte prüfen, dass sie zum gewählten Konto gehört.</Notice>
      ) : null}

      <dl className="grid grid-cols-2 gap-x-6 gap-y-3 sm:grid-cols-5">
        <Kennzahl label="Neu" wert={String(vorschau.neu)} />
        <Kennzahl label="Schon vorhanden" wert={String(vorschau.schonVorhanden)} />
        <Kennzahl label="Fraglich" wert={String(vorschau.fraglich)} />
        <Kennzahl label="Eingänge" wert={<Amount value={vorschau.summeEingaenge} />} />
        <Kennzahl label="Ausgänge" wert={<Amount value={vorschau.summeAusgaenge} />} />
      </dl>

      {fragliche.length > 0 ? (
        <section className="grid gap-2">
          <h4 className="font-semibold">Fraglich</h4>
          <p className="text-sm text-ink-muted">
            Diese Zeilen gleichen einer schon importierten. Meist ist es dieselbe; nur wenn es wirklich eine zweite Zahlung ist, „trotzdem übernehmen“ wählen.
          </p>
          <ul className="divide-y divide-line rounded-card border border-line">
            {fragliche.map((zeile) => (
              <li key={zeile.fingerabdruck} className="grid gap-2 px-4 py-3">
                <ZeileKurz zeile={zeile} />
                {zeile.vorhanden ? (
                  <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
                    Schon vorhanden: {formatDate(zeile.vorhanden.buchungsdatum)} · <Amount value={zeile.vorhanden.betrag} /> · {zeile.vorhanden.text}
                  </p>
                ) : null}
                <CheckField
                  label="trotzdem übernehmen"
                  checked={fraglich.has(zeile.fingerabdruck)}
                  onChange={(event) => umschalten(zeile.fingerabdruck, event.target.checked)}
                />
              </li>
            ))}
          </ul>
        </section>
      ) : null}

      <section className="grid gap-2">
        <h4 className="font-semibold">Neu</h4>
        {neue.length === 0 ? (
          <p className="text-ink-muted">Keine neue Zeile in dieser Datei. Alles ist schon importiert.</p>
        ) : (
          <ul className="max-h-[28rem] divide-y divide-line overflow-y-auto rounded-card border border-line">
            {neue.map((zeile) => (
              <li key={zeile.fingerabdruck} className="px-4 py-3">
                <ZeileKurz zeile={zeile} />
              </li>
            ))}
          </ul>
        )}
      </section>

      {bekannte.length > 0 ? (
        <Disclosure
          label={`Schon vorhanden (${bekannte.length})`}
          summary="Diese Zeilen sind schon importiert und werden nicht noch einmal angelegt."
          open={bekannteOffen}
          onOpenChange={setBekannteOffen}
        >
          <ul className="max-h-[28rem] divide-y divide-line overflow-y-auto rounded-card border border-line">
            {bekannte.map((zeile) => (
              <li key={zeile.fingerabdruck} className="px-4 py-3 text-ink-muted">
                <ZeileKurz zeile={zeile} />
              </li>
            ))}
          </ul>
        </Disclosure>
      ) : null}
    </div>
  )
}

function Kennzahl({ label, wert }: { label: string; wert: ReactNode }) {
  return (
    <div className="grid gap-0.5">
      <dt className="text-sm text-ink-muted">{label}</dt>
      <dd className="text-lg font-semibold tabular-nums">{wert}</dd>
    </div>
  )
}

function ZeileKurz({ zeile }: { zeile: BankVorschauZeile }) {
  return (
    <div className="grid grid-cols-[minmax(0,1fr)_auto] items-baseline gap-x-4 gap-y-1">
      <span className="grid min-w-0 gap-0.5">
        <span className="text-sm text-ink-muted tabular-nums">
          {formatDate(zeile.buchungsdatum)}
          {zeile.stand === 'Fraglich' ? (
            <span className="ml-2 align-middle">
              <Badge tone="warning">fraglich</Badge>
            </span>
          ) : null}
        </span>
        <span className="line-clamp-2 [overflow-wrap:anywhere]">{zeile.gegenpartei ? `${zeile.gegenpartei} · ${zeile.text}` : zeile.text}</span>
      </span>
      <Amount value={zeile.betrag} className="text-right" />
    </div>
  )
}
