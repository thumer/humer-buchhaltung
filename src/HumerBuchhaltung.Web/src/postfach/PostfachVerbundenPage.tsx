import { useQueryClient, type QueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useEffect, useState } from 'react'
import { postfachVerbindenAbschliessen, postfachVerwaltungKeys, type PostfachVerbindungView } from '../api/postfach.ts'
import { errorText } from '../api/queries.ts'
import { buttonLook } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { PageHeader } from '../ui/Layout.tsx'

/** What the provider sent back. `abgebrochen`: it reported an error (the person declined, say). */
interface Rueckkehr {
  state: string | null
  code: string | null
  abgebrochen: boolean
}

// Taken once per arrival: the first read removes the values from the address, so a second read (React renders twice
// while developing) finds nothing there any more and gets the values taken before.
let genommen: Rueckkehr = { state: null, code: null, abgebrochen: false }

/**
 * Reads `code`, `state` and `error` from the fragment of the address – where the provider puts them, so that they never
 * reach a server log – and, should a provider use the query instead, from there. Removes both from the address bar and
 * the history at once; the browser's history entry keeps its state for the router.
 */
function nimmRueckkehr(): Rueckkehr {
  const fragment = new URLSearchParams(window.location.hash.replace(/^#/, ''))
  const abfrage = new URLSearchParams(window.location.search)
  const wert = (name: string) => fragment.get(name) ?? abfrage.get(name)
  if (wert('code') === null && wert('state') === null && wert('error') === null) return genommen
  genommen = { state: wert('state'), code: wert('code'), abgebrochen: wert('error') !== null }
  window.history.replaceState(window.history.state, '', window.location.pathname)
  return genommen
}

// One completion per sign-in: a second render, effect or mount gets the same answer instead of handing the code in again.
const abschluesse = new Map<string, Promise<PostfachVerbindungView>>()

function abschliessen(client: QueryClient, state: string, code: string): Promise<PostfachVerbindungView> {
  let laufend = abschluesse.get(state)
  if (!laufend) {
    laufend = postfachVerbindenAbschliessen(state, code).then((verbindung) => {
      void client.invalidateQueries({ queryKey: postfachVerwaltungKeys.all })
      return verbindung
    })
    abschluesse.set(state, laufend)
  }
  return laufend
}

type Ergebnis = { verbunden: PostfachVerbindungView } | { fehler: string }

/**
 * Where the provider sends the browser back after the owner of the mailbox signed in and allowed reading. Hands the code
 * in exactly once and says whether the mailbox is connected; the next step is assigning its folders.
 */
export function PostfachVerbundenPage() {
  const client = useQueryClient()
  const [rueckkehr] = useState(nimmRueckkehr)
  const [ergebnis, setErgebnis] = useState<Ergebnis | null>(null)
  const { state, code } = rueckkehr
  const vollstaendig = !rueckkehr.abgebrochen && state !== null && state !== '' && code !== null && code !== ''

  useEffect(() => {
    if (!vollstaendig || !state || !code) return
    let aktiv = true
    abschliessen(client, state, code).then(
      (verbunden) => {
        if (aktiv) setErgebnis({ verbunden })
      },
      (error: unknown) => {
        if (aktiv) setErgebnis({ fehler: errorText(error, 'Das Postfach konnte nicht verbunden werden. Bitte noch einmal verbinden.') })
      },
    )
    return () => {
      aktiv = false
    }
  }, [client, vollstaendig, state, code])

  const zurueck = (
    <Link to="/verwaltung/postfach" className={buttonLook()}>
      Zurück zur Verwaltung
    </Link>
  )

  return (
    <>
      <PageHeader title="Postfach verbinden" />
      <div className="mt-8 grid max-w-prose justify-items-start gap-4">
        {!vollstaendig ? (
          <>
            <Notice kind="warning">Die Anmeldung wurde abgebrochen oder ist unvollständig. Bitte noch einmal verbinden.</Notice>
            {zurueck}
          </>
        ) : !ergebnis ? (
          <Loading>Postfach wird verbunden …</Loading>
        ) : 'fehler' in ergebnis ? (
          <>
            <Notice kind="error">{ergebnis.fehler}</Notice>
            {zurueck}
          </>
        ) : (
          <>
            <Notice kind="success">{ergebnis.verbunden.konto} ist verbunden.</Notice>
            {ergebnis.verbunden.hinweis ? <p className="text-ink-muted">{ergebnis.verbunden.hinweis}</p> : null}
            {/* Connected again, an account keeps its folders; a new one gets them assigned next. */}
            {ergebnis.verbunden.ordner === 0 ? (
              <p className="text-ink-muted">Jetzt jedem Mandanten seinen Ordner in diesem Postfach zuordnen; erst dann wird abgeholt.</p>
            ) : null}
            <Link to="/verwaltung/postfach" className={buttonLook({ variant: 'primary' })}>
              {ergebnis.verbunden.ordner === 0 ? 'Ordner zuordnen' : 'Zur Verwaltung'}
            </Link>
          </>
        )}
      </div>
    </>
  )
}
