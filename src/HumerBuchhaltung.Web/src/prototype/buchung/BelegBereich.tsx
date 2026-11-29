import { Link } from '@tanstack/react-router'
import { useEffect, useId, useRef, useState } from 'react'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { SelectField } from '../../ui/Field.tsx'
import { FilePicker } from '../../ui/FilePicker.tsx'
import { formatDate } from '../../ui/format.ts'
import { BelegDateiPreview, belegHerkunft, BelegPreview } from '../components/BelegPreview.tsx'
import type { Beleg, BelegDatei } from '../model.ts'
import { useFokusDanach } from './useFokusDanach.ts'


/**
 * The document beside the form: a stored Beleg, a file just chosen, a place to choose one, or,
 * for a Buchung booked without, the Belege waiting in the Belegprüfung to attach. On a phone the
 * document stays folded until wanted, so that the fields come first.
 */
export function BelegBereich(
  props:
    | { art: 'beleg'; beleg: Beleg; fokus?: boolean }
    | { art: 'neu'; datei: BelegDatei | null; onDatei: (datei: File | null) => void }
    | { art: 'zuordnen'; belege: readonly Beleg[] | undefined; onZuordnen: (belegId: string) => Promise<void> },
) {
  return (
    <div className="grid gap-3">
      {props.art === 'beleg' ? (
        <GespeicherterBeleg beleg={props.beleg} fokus={props.fokus} />
      ) : props.art === 'neu' ? (
        <NeuerBeleg datei={props.datei} onDatei={props.onDatei} />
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
          {belegHerkunft(beleg)}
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

function NeuerBeleg({ datei, onDatei }: { datei: BelegDatei | null; onDatei: (datei: File | null) => void }) {
  const mandantId = useMandantId()
  const pickerId = useId()
  const fokusDanach = useFokusDanach()

  if (!datei) {
    return (
      <>
        <FilePicker
          id={pickerId}
          label="Beleg"
          prompt="Beleg wählen"
          hint="PDF oder Foto; beim Speichern wird die Datei zum Beleg der Buchung."
          onFiles={(files) => onDatei(files[0] ?? null)}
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
            onDatei(null)
            // The button disappears with the file; the picker takes its place.
            fokusDanach(() => document.getElementById(pickerId)?.focus())
          }}
        >
          Datei entfernen
        </TextButton>
      </div>
      <BelegDateiPreview datei={datei} />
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
