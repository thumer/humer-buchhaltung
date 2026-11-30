import { useState } from 'react'
import type { UebernahmeDatei } from '../api/uebernahme.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import beispielText from './beispiel-2025.json?raw'
import { alsDateiSpeichern, dateiLesen, textLesen, type Gelesen } from './texte.ts'

const beispielName = 'beispiel-2025.json'

/**
 * Step 1: the transfer file. Choosing it starts the trial run at once; a file that is too large or
 * no JSON is refused here with a sentence that says what to do. In demo mode an invented example
 * file can be used straight away or saved to look at.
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
          <p className="text-sm text-ink-muted">Im Demo-Modus gibt es eine erfundene Beispieldatei für {beispielJahr()}, um den Ablauf auszuprobieren.</p>
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
            <Button size="sm" disabled={laeuft} onClick={() => weiter(textLesen(beispielText, beispielName))}>
              Beispieldatei verwenden
            </Button>
            <TextButton onClick={() => alsDateiSpeichern(beispielText, beispielName)}>Beispieldatei herunterladen</TextButton>
          </div>
        </div>
      ) : null}
    </div>
  )
}

function beispielJahr(): number | string {
  const gelesen = textLesen(beispielText, beispielName)
  return 'datei' in gelesen ? gelesen.datei.jahr : ''
}
