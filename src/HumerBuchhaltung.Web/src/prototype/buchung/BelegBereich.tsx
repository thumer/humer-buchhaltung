import { Link } from '@tanstack/react-router'
import { FileText } from 'lucide-react'
import { useEffect, useId, useRef, useState } from 'react'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { SelectField } from '../../ui/Field.tsx'
import { FilePicker } from '../../ui/FilePicker.tsx'
import { formatBytes, formatDate } from '../../ui/format.ts'
import { BelegPreview } from '../components/BelegPreview.tsx'
import type { Beleg, Herkunft } from '../model.ts'
import { useFokusDanach } from './useFokusDanach.ts'

/** A file chosen in this browser: shown through a blob: address, never uploaded. */
export interface LokaleDatei {
  url: string
  name: string
  groesse: number
  bild: boolean
}

const artTexte: Record<Beleg['art'], string> = { Rechnung: 'Rechnung', Gutschrift: 'Gutschrift', Foto: 'Kassenbon' }
const quellTexte: Record<Herkunft, string> = { Manuell: 'von Hand', Email: 'per E-Mail', Bank: 'von der Bank', Upload: 'hochgeladen', Foto: 'fotografiert' }

/**
 * The document beside the form: a stored Beleg, a file just chosen, a place to choose one, or,
 * for a Buchung booked without, the Belege waiting in the Belegprüfung to attach. On a phone the
 * document stays folded until wanted, so that the fields come first.
 */
export function BelegBereich(
  props:
    | { art: 'beleg'; beleg: Beleg; fokus?: boolean }
    | { art: 'neu'; lokal: LokaleDatei | null; onLokal: (datei: File | null) => void }
    | { art: 'zuordnen'; belege: readonly Beleg[] | undefined; onZuordnen: (belegId: string) => Promise<void> },
) {
  return (
    <div className="grid gap-3">
      {props.art === 'beleg' ? (
        <GespeicherterBeleg beleg={props.beleg} fokus={props.fokus} />
      ) : props.art === 'neu' ? (
        <NeuerBeleg lokal={props.lokal} onLokal={props.onLokal} />
      ) : (
        <Zuordnen belege={props.belege} onZuordnen={props.onZuordnen} />
      )}
    </div>
  )
}

function GespeicherterBeleg({ beleg, fokus }: { beleg: Beleg; fokus?: boolean }) {
  const [offen, setOffen] = useState(false)
  const ueberschrift = useRef<HTMLHeadingElement>(null)
  const id = useId()

  useEffect(() => {
    if (fokus) ueberschrift.current?.focus()
  }, [fokus])

  return (
    <>
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h2 ref={ueberschrift} tabIndex={-1} className="text-xl">
          Beleg
        </h2>
        <p className="text-sm text-ink-muted">
          {artTexte[beleg.art]} · {quellTexte[beleg.quelle]} am {formatDate(beleg.eingegangenAm)}
        </p>
      </div>
      <div className="lg:hidden">
        <Button size="sm" aria-expanded={offen} aria-controls={id} onClick={() => setOffen((current) => !current)}>
          {offen ? 'Beleg ausblenden' : 'Beleg anzeigen'}
        </Button>
      </div>
      <div id={id} className={offen ? undefined : 'max-lg:hidden'}>
        <BelegPreview beleg={beleg} />
      </div>
    </>
  )
}

function NeuerBeleg({ lokal, onLokal }: { lokal: LokaleDatei | null; onLokal: (datei: File | null) => void }) {
  const mandantId = useMandantId()
  const pickerId = useId()
  const fokusDanach = useFokusDanach()

  if (!lokal) {
    return (
      <>
        <FilePicker
          id={pickerId}
          label="Beleg"
          prompt="Beleg wählen"
          hint="PDF oder Foto. Im Entwurf nur zur Ansicht – abgelegt wird die Datei noch nicht."
          onFiles={(files) => onLokal(files[0] ?? null)}
        />
        <p className="text-sm text-ink-muted">
          Liegt der Beleg schon in der Anwendung?{' '}
          <Link to="/m/$mandantId/belege" params={{ mandantId }}>
            In der Belegprüfung auswählen
          </Link>
        </p>
      </>
    )
  }

  return (
    <>
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h2 className="text-xl">Beleg</h2>
        <TextButton
          onClick={() => {
            onLokal(null)
            // The button disappears with the file; the picker takes its place.
            fokusDanach(() => document.getElementById(pickerId)?.focus())
          }}
        >
          Datei entfernen
        </TextButton>
      </div>
      {lokal.bild ? (
        <img src={lokal.url} alt={`Gewählter Beleg ${lokal.name}`} className="max-h-[70dvh] w-full rounded-card border border-line object-contain" />
      ) : (
        <div className="flex items-center gap-3 rounded-card border border-line bg-surface px-4 py-4">
          <FileText aria-hidden="true" className="size-7 shrink-0 text-accent" />
          <span className="grid min-w-0">
            <span className="truncate font-semibold">{lokal.name}</span>
            <span className="text-sm text-ink-muted">
              {formatBytes(lokal.groesse)} ·{' '}
              <a href={lokal.url} target="_blank" rel="noopener">
                in neuem Tab öffnen
              </a>
            </span>
          </span>
        </div>
      )}
      <Notice>
        Nur in diesem Browserfenster zu sehen: Der Entwurf legt noch keine Dateien ab. Gespeichert wird die Buchung deshalb ohne Beleg; sie erscheint dann unter
        „ohne Beleg“.
      </Notice>
    </>
  )
}

function Zuordnen({ belege, onZuordnen }: { belege: readonly Beleg[] | undefined; onZuordnen: (belegId: string) => Promise<void> }) {
  const [gewaehlt, setGewaehlt] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  return (
    <>
      <h2 className="text-xl">Beleg</h2>
      <p className="text-ink-muted">Zu dieser Buchung gibt es noch keinen Beleg. Einer, der in der Belegprüfung wartet, lässt sich hier zuordnen.</p>
      {belege && belege.length > 0 ? (
        <form
          className="grid gap-3"
          onSubmit={(event) => {
            event.preventDefault()
            if (!gewaehlt) {
              setFehler('Bitte zuerst einen Beleg wählen.')
              return
            }
            setLaeuft(true)
            setFehler(null)
            onZuordnen(gewaehlt).catch((error: unknown) => {
              setFehler(error instanceof Error ? error.message : 'Das hat nicht geklappt. Bitte noch einmal versuchen.')
              setLaeuft(false)
            })
          }}
        >
          <SelectField label="Beleg aus der Belegprüfung" value={gewaehlt} error={fehler ?? undefined} onChange={(event) => setGewaehlt(event.target.value)}>
            <option value="">Bitte wählen</option>
            {belege.map((beleg) => (
              <option key={beleg.id} value={beleg.id}>
                {beleg.aussteller.name}, {beleg.nummer || 'ohne Nummer'}, {formatDate(beleg.datum)}
              </option>
            ))}
          </SelectField>
          <div>
            <Button type="submit" disabled={laeuft}>
              {laeuft ? 'Wird zugeordnet …' : 'Zuordnen'}
            </Button>
          </div>
        </form>
      ) : belege ? (
        <p className="text-sm text-ink-muted">Gerade wartet keiner. Hochgeladene oder fotografierte Belege erscheinen zuerst in der Belegprüfung.</p>
      ) : null}
    </>
  )
}
