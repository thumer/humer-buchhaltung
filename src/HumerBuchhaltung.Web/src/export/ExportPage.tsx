import { useQuery } from '@tanstack/react-query'
import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { ApiError } from '../api/client.ts'
import { exportPfad, herunterladen, jahresmappeHerunterladen, jahresmappeUmfangQuery, type ExportArt, type Heruntergeladen, type JahresmappeUmfang } from '../api/export.ts'
import { uvaJahrQuery } from '../api/uva.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { CheckField, FieldGroup, SelectField } from '../ui/Field.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { formatBytes, formatCount } from '../ui/format.ts'
import { Card, PageHeader } from '../ui/Layout.tsx'

// Exports of the chosen year: one choice what, one switch for the justifications, one action.
// The Jahresmappe can be large; while it arrives the page shows how far it has come and can stop it.

interface Wahl {
  art: ExportArt
  titel: string
  text: string
  /** Label of the one main action. */
  aktion: string
  begruendungen: boolean
}

const wahlen: Wahl[] = [
  {
    art: 'jahresmappe',
    titel: 'Jahresmappe (ZIP)',
    text: 'Alles zusammen: die Auswertungen als Excel und PDF, jeder Beleg des Jahres nach Quartal geordnet und ein Belegverzeichnis.',
    aktion: 'Jahresmappe herunterladen',
    begruendungen: true,
  },
  {
    art: 'excel',
    titel: 'Excel-Arbeitsmappe',
    text: 'Übersicht, Einnahmen-Ausgaben-Rechnung, UVA je Zeitraum und Anlagenverzeichnis im Aufbau der bisherigen Mappen.',
    aktion: 'Excel-Mappe herunterladen',
    begruendungen: true,
  },
  {
    art: 'einnahmen-ausgaben',
    titel: 'Einnahmen-Ausgaben-Rechnung (PDF)',
    text: 'Zum Ablegen oder Weitergeben: Ergebnis, Aufteilung, jede Zeile mit ihren Posten.',
    aktion: 'PDF herunterladen',
    begruendungen: true,
  },
  {
    art: 'uva',
    titel: 'UVA eines Zeitraums (PDF)',
    text: 'Die Kennzahlen mit ihren Posten; ein gemeldeter Zeitraum mit den gemeldeten Zahlen.',
    aktion: 'PDF herunterladen',
    begruendungen: false,
  },
  {
    art: 'anlagenverzeichnis',
    titel: 'Anlagenverzeichnis (PDF)',
    text: 'Das Verzeichnis des Jahres, im Anhang der Abschreibungsplan jedes Wirtschaftsguts.',
    aktion: 'PDF herunterladen',
    begruendungen: false,
  },
]

type Zustand =
  | { stand: 'bereit' }
  | { stand: 'laedt' }
  | { stand: 'fertig'; datei: Heruntergeladen }
  | { stand: 'gestartet' }
  | { stand: 'fehler'; text: string }

export function ExportPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  // Another year or Mandant starts afresh.
  return <Export key={`${mandantId}-${jahr}`} mandantId={mandantId} jahr={jahr} />
}

function Export({ mandantId, jahr }: { mandantId: string; jahr: number }) {
  const [art, setArt] = useState<ExportArt>('jahresmappe')
  const [begruendungen, setBegruendungen] = useState(false)
  const [zeitraum, setZeitraum] = useState('')
  const [zustand, setZustand] = useState<Zustand>({ stand: 'bereit' })
  const abbruch = useRef<AbortController | null>(null)
  const umfang = useQuery({ ...jahresmappeUmfangQuery(mandantId, jahr), retry: false })
  const uva = useQuery({ ...uvaJahrQuery(mandantId, jahr), enabled: art === 'uva' })
  const zeitraeume = (uva.data?.zeitraeume ?? []).filter((periode) => periode.lage !== 'Kommend')
  const gewaehlt = wahlen.find((wahl) => wahl.art === art)!
  const zeitraumGewaehlt = zeitraum || zeitraeume.at(-1)?.kennung || ''
  const laedt = zustand.stand === 'laedt'

  // Leaving the page, or choosing another year, stops a download that is still running.
  useEffect(() => {
    const laufend = abbruch
    return () => laufend.current?.abort()
  }, [])

  async function exportieren() {
    if (art === 'uva' && !zeitraumGewaehlt) {
      setZustand({ stand: 'fehler', text: 'Bitte zuerst einen Zeitraum wählen.' })
      return
    }

    const pfad = exportPfad(mandantId, { art, jahr, begruendungen, zeitraum: zeitraumGewaehlt })
    if (art === 'jahresmappe') {
      await jahresmappeStarten(pfad)
      return
    }

    const controller = new AbortController()
    abbruch.current = controller
    setZustand({ stand: 'laedt' })
    try {
      const datei = await herunterladen(pfad, { signal: controller.signal })
      setZustand({ stand: 'fertig', datei })
    } catch (error) {
      if (error instanceof DOMException && error.name === 'AbortError') {
        setZustand({ stand: 'bereit' })
        return
      }

      setZustand({ stand: 'fehler', text: error instanceof ApiError ? error.message : 'Der Export ist nicht gelungen. Bitte noch einmal versuchen.' })
    } finally {
      abbruch.current = null
    }
  }

  // The Jahresmappe goes straight from the server to the browser's download folder (it can be up to
  // 2 GB). An error after the click would only show as a failed download there, so everything that
  // can be checked is checked right before: rule set, size, a Mappe still running.
  async function jahresmappeStarten(pfad: string) {
    setZustand({ stand: 'laedt' })
    const frisch = await umfang.refetch()
    if (frisch.error || !frisch.data) {
      setZustand({ stand: 'fehler', text: frisch.error instanceof ApiError ? frisch.error.message : 'Der Umfang der Jahresmappe ließ sich nicht prüfen. Bitte noch einmal versuchen.' })
      return
    }

    if (frisch.data.zuGross) {
      setZustand({ stand: 'fehler', text: 'Die Jahresmappe wäre zu groß. Bitte die Auswertungen einzeln herunterladen; jeder Beleg lässt sich bei seiner Buchung oder in der Belegprüfung einzeln speichern.' })
      return
    }

    if (frisch.data.laeuft) {
      setZustand({ stand: 'fehler', text: 'Für Sie wird gerade schon eine Jahresmappe erstellt. Bitte warten, bis dieser Download in der Download-Liste des Browsers fertig ist, und es dann noch einmal versuchen.' })
      return
    }

    jahresmappeHerunterladen(pfad)
    setZustand({ stand: 'gestartet' })
  }

  return (
    <>
      <PageHeader
        title="Export"
        lead={`Die Auswertungen von ${jahr} als Dateien: zum Ablegen, zum Weitergeben oder neben die bisherigen Mappen gelegt. Die Zahlen sind die der Anwendung im Moment des Exports; ein anderes Jahr ist oben rechts zu wählen.`}
      />

      <Card className="mt-6 grid gap-6 p-4 sm:p-6">
        <FieldGroup legend={`Was soll aus ${jahr} exportiert werden?`}>
          <div className="grid gap-2">
            {wahlen.map((wahl) => (
              <Auswahl key={wahl.art} name="export-art" checked={art === wahl.art} disabled={laedt} onChange={() => setArt(wahl.art)} titel={wahl.titel}>
                {wahl.text}
                {wahl.art === 'jahresmappe' ? <UmfangText umfang={umfang.data} fehler={umfang.error} laedt={umfang.isPending} /> : null}
              </Auswahl>
            ))}
          </div>
        </FieldGroup>

        {art === 'uva' ? (
          uva.isPending ? (
            <Loading>Die Zeiträume werden geladen …</Loading>
          ) : zeitraeume.length === 0 ? (
            <Notice kind="warning">Für {jahr} hat noch kein Voranmeldungszeitraum begonnen, oder der Mandant meldet keine UVA.</Notice>
          ) : (
            <SelectField label="Zeitraum" value={zeitraumGewaehlt} disabled={laedt} onChange={(event) => setZeitraum(event.target.value)}>
              {zeitraeume.map((periode) => (
                <option key={periode.kennung} value={periode.kennung}>
                  {periode.bezeichnung}
                  {periode.status === 'Offen' ? (periode.lage === 'Laufend' ? ' – läuft noch' : ' – noch nicht gemeldet') : ' – gemeldet'}
                </option>
              ))}
            </SelectField>
          )
        ) : null}

        {gewaehlt.begruendungen ? (
          <CheckField
            label="Mit Begründungen der Ausgaben"
            hint={
              art === 'einnahmen-ausgaben'
                ? 'Neben jeder Ausgabe steht ihre Begründung.'
                : 'Ein zusätzliches Blatt „Begründungen“ listet jede Ausgabe mit ihrer Begründung, wie die bisherige zweite Mappe.'
            }
            checked={begruendungen}
            disabled={laedt}
            onChange={(event) => setBegruendungen(event.target.checked)}
          />
        ) : null}

        <div className="grid justify-items-start gap-4">
          {laedt ? (
            <Fortschritt art={art} onAbbrechen={() => abbruch.current?.abort()} />
          ) : (
            <Button variant="primary" onClick={() => void exportieren()} disabled={art === 'jahresmappe' && umfang.data?.zuGross === true}>
              {gewaehlt.aktion}
            </Button>
          )}

          {zustand.stand === 'fertig' ? (
            <Notice kind="success">
              „{zustand.datei.fileName}“ ({formatBytes(zustand.datei.bytes)}) ist heruntergeladen; der Browser legt die Datei in seinen Download-Ordner.
            </Notice>
          ) : null}
          {zustand.stand === 'gestartet' ? (
            <Notice kind="success">
              Die Jahresmappe wird erstellt und vom Browser direkt in den Download-Ordner geladen; wie weit sie ist, zeigt die Download-Liste des Browsers. Meldet der Browser dort einen
              Fehler, bitte hier noch einmal herunterladen.
            </Notice>
          ) : null}
          {zustand.stand === 'fehler' ? <Notice kind="error">{zustand.text}</Notice> : null}
        </div>
      </Card>
    </>
  )
}

/** One choice as a card: the whole card is the label, the radio button stays visible and reachable with the keyboard. */
function Auswahl({
  name,
  checked,
  disabled,
  onChange,
  titel,
  children,
}: {
  name: string
  checked: boolean
  disabled: boolean
  onChange: () => void
  titel: string
  children: ReactNode
}) {
  const id = useId()
  return (
    <label
      htmlFor={id}
      className="grid cursor-pointer grid-cols-[auto_1fr] items-start gap-3 rounded-control border border-line p-3 has-[:checked]:border-accent has-[:checked]:bg-accent-soft has-[:disabled]:cursor-not-allowed"
    >
      <input id={id} type="radio" name={name} checked={checked} disabled={disabled} onChange={onChange} className="mt-1 size-5 accent-accent" />
      <span className="grid gap-0.5">
        <span className="font-semibold">{titel}</span>
        <span className="text-sm text-ink-muted">{children}</span>
      </span>
    </label>
  )
}

function UmfangText({ umfang, fehler, laedt }: { umfang: JahresmappeUmfang | undefined; fehler: Error | null; laedt: boolean }) {
  if (laedt) return null
  if (fehler || !umfang) {
    return <span className="mt-1 block">{fehler instanceof ApiError ? fehler.message : null}</span>
  }

  const teile = [
    formatCount(umfang.buchungen, 'Buchung', 'Buchungen'),
    `${formatCount(umfang.belege, 'Beleg', 'Belege')} (${formatBytes(umfang.bytes)})`,
  ]
  const hinweise = [
    umfang.buchungenOhneBeleg > 0 ? `${formatCount(umfang.buchungenOhneBeleg, 'Buchung', 'Buchungen')} ohne Beleg` : null,
    umfang.belegeOhneBuchung > 0 ? `${formatCount(umfang.belegeOhneBuchung, 'Beleg', 'Belege')} noch ohne bestätigte Buchung (eigener Ordner): ${wartet(umfang)}` : null,
    umfang.verworfeneBelege > 0 ? `${formatCount(umfang.verworfeneBelege, 'verworfener Beleg bleibt', 'verworfene Belege bleiben')} draußen` : null,
  ].filter(Boolean)

  return (
    <span className="mt-1 block">
      {teile.join(', ')}.{hinweise.length > 0 ? ` ${hinweise.join('; ')}.` : null}
      {umfang.laeuft ? <span className="mt-1 block font-semibold">Für Sie wird gerade eine Jahresmappe erstellt.</span> : null}
      {umfang.zuGross ? (
        <span className="mt-1 block font-semibold text-danger">
          Zu groß für eine Mappe (höchstens {formatCount(umfang.maxBelege, 'Beleg', 'Belege')} und {formatBytes(umfang.maxBytes)}). Bitte die Auswertungen einzeln herunterladen.
        </span>
      ) : null}
    </span>
  )
}

/** Where the Belege without a confirmed Buchung wait: in the Belegprüfung, or at a Vorschlag in the Eingang. */
function wartet(umfang: JahresmappeUmfang): string {
  const amVorschlag = umfang.belegeAnVorschlaegen
  const inPruefung = umfang.belegeOhneBuchung - amVorschlag
  return [
    inPruefung > 0 ? `${inPruefung} in der Belegprüfung` : null,
    amVorschlag > 0 ? `${amVorschlag} an einem Vorschlag im Eingang` : null,
  ]
    .filter(Boolean)
    .join(', ')
}

/** While a file is made: a busy line that can be stopped. The Jahresmappe shows its progress in the browser's own download list. */
function Fortschritt({ art, onAbbrechen }: { art: ExportArt; onAbbrechen: () => void }) {
  return (
    <div className="grid w-full max-w-md gap-3">
      <Loading>{art === 'jahresmappe' ? 'Der Umfang der Jahresmappe wird geprüft …' : 'Die Datei wird erstellt …'}</Loading>
      {art === 'jahresmappe' ? null : (
        <div>
          <TextButton onClick={onAbbrechen}>Abbrechen</TextButton>
        </div>
      )}
    </div>
  )
}