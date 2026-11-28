import { useEffect, useState } from 'react'
import { type Zustand, zustandLesen } from './api/zustand.ts'

type Ladezustand =
  | { art: 'laedt' }
  | { art: 'bereit'; zustand: Zustand }
  | { art: 'fehler'; meldung: string }

export function App() {
  const [lage, setLage] = useState<Ladezustand>({ art: 'laedt' })

  useEffect(() => {
    const abbruch = new AbortController()
    zustandLesen(abbruch.signal)
      .then((zustand) => setLage({ art: 'bereit', zustand }))
      .catch((fehler: unknown) => {
        if (abbruch.signal.aborted) return
        setLage({
          art: 'fehler',
          meldung: fehler instanceof Error ? fehler.message : 'Unbekannter Fehler.',
        })
      })
    return () => abbruch.abort()
  }, [])

  return (
    <main className="buehne">
      <section className="karte" aria-labelledby="titel">
        <p className="vorzeile">Familie Humer</p>
        <h1 id="titel">Humer Buchhaltung</h1>
        <p className="hinweis">
          Das Grundgerüst steht. Anmeldung, Mandanten und Erfassung folgen mit den nächsten
          Arbeitspaketen.
        </p>
        <Statuszeile lage={lage} />
      </section>
    </main>
  )
}

function Statuszeile({ lage }: { lage: Ladezustand }) {
  switch (lage.art) {
    case 'laedt':
      return (
        <p className="status" role="status">
          Verbindung zur Anwendung wird geprüft …
        </p>
      )
    case 'fehler':
      return (
        <p className="status status-fehler" role="alert">
          Die Anwendung ist nicht erreichbar. {lage.meldung} Läuft die API auf Port 5280?
        </p>
      )
    case 'bereit':
      return (
        <dl className="status status-ok">
          <div>
            <dt>Zustand</dt>
            <dd>{lage.zustand.status === 'ok' ? 'Läuft' : lage.zustand.status}</dd>
          </div>
          <div>
            <dt>Betriebsmodus</dt>
            <dd>{lage.zustand.modus === 'Demo' ? 'Demo (fiktive Daten)' : 'Normal'}</dd>
          </div>
          <div>
            <dt>Version</dt>
            <dd>{lage.zustand.version}</dd>
          </div>
        </dl>
      )
  }
}
