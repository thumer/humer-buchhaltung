import { useState } from 'react'
import type { UebernahmeDatei } from '../api/uebernahme.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import { alsDateiSpeichern, dateiLesen, textLesen, type Gelesen } from './texte.ts'

const beispielJahr = 2025
const beispielName = `beispiel-${beispielJahr}.json`

let beispiel: Promise<string> | undefined

/**
 * The invented example of the demo, fetched only when asked for: it is not part of the main bundle
 * and never loaded outside demo mode.
 */
function beispielLaden(): Promise<string> {
  beispiel ??= import('./beispiel-2025.json?raw').then((modul) => modul.default)
  return beispiel
}

/**
 * Step 1: the transfer file. Choosing it starts the trial run at once; a file that is too large or
 * no JSON is refused here with a sentence that says what to do, and so is a file the server refuses
 * (too large, wrong form). In demo mode an invented example file can be used straight away or saved.
 */
export function DateiWahl({
  demo,
  laeuft,
  fehler,
  onGelesen,
}: {
  demo: boolean
  /** The trial run is under way. */
  laeuft: boolean
  /** Sentences of the server about the file, from a refused trial run. */
  fehler: readonly string[]
  onGelesen: (datei: UebernahmeDatei, name: string) => void
}) {
  const [eigenerFehler, setEigenerFehler] = useState<string | null>(null)
  // A new key empties the picker, so that the same file can be chosen again after a refusal.
  const [runde, setRunde] = useState(0)

  function weiter(gelesen: Gelesen) {
    if ('fehler' in gelesen) {
      setEigenerFehler(gelesen.fehler)
      setRunde((n) => n + 1)
      return
    }
    setEigenerFehler(null)
    onGelesen(gelesen.datei, gelesen.name)
  }

  async function mitBeispiel(tun: (text: string) => void) {
    try {
      tun(await beispielLaden())
    } catch {
      beispiel = undefined
      setEigenerFehler('Die Beispieldatei ließ sich nicht laden. Bitte die Seite neu laden und noch einmal versuchen.')
    }
  }

  const alleFehler = eigenerFehler ? [eigenerFehler] : fehler

  return (
    <div className="grid gap-4">
      <FilePicker
        key={runde}
        label="Übernahmedatei"
        accept=".json,application/json"
        acceptText="eine JSON-Datei"
        prompt="Übernahmedatei wählen"
        hint="Die Datei, die hb-uebernahme aus den Mappen eines Jahres geschrieben hat, höchstens 5 MB. Nach dem Wählen folgt sofort der Probelauf; gespeichert wird dabei nichts."
        error={alleFehler.length === 1 ? alleFehler[0] : undefined}
        disabled={laeuft}
        onFiles={([file]) => {
          if (file) void dateiLesen(file).then(weiter)
        }}
      />

      {alleFehler.length > 1 ? (
        <Notice kind="error">
          <span className="block font-semibold">Diese Datei lässt sich so nicht übernehmen:</span>
          {alleFehler.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
          <span className="mt-1 block">Bitte die Mappe prüfen, mit hb-uebernahme neu umwandeln und die neue Datei wählen.</span>
        </Notice>
      ) : null}

      {laeuft ? <Loading>Der Probelauf läuft …</Loading> : null}

      {demo ? (
        <div className="grid justify-items-start gap-2 rounded-control bg-sunken px-3.5 py-3">
          <p className="text-sm text-ink-muted">Im Demo-Modus gibt es eine erfundene Beispieldatei für {beispielJahr}, um den Ablauf auszuprobieren.</p>
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
            <Button size="sm" disabled={laeuft} onClick={() => void mitBeispiel((text) => weiter(textLesen(text, beispielName)))}>
              Beispieldatei verwenden
            </Button>
            <TextButton onClick={() => void mitBeispiel((text) => alsDateiSpeichern(text, beispielName))}>Beispieldatei herunterladen</TextButton>
          </div>
        </div>
      ) : null}
    </div>
  )
}
