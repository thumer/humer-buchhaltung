import { Link } from '@tanstack/react-router'
import type { ReactNode } from 'react'
import type { AssistentNachricht, AssistentVerweis } from '../api/assistent.ts'
import { validatePruefungSuche } from '../pruefung/suche.ts'
import { ChatBubble, chipLook } from '../ui/Chat.tsx'
import { formatDateTime } from '../ui/format.ts'
import { KarteAnsicht } from './Karte.tsx'
import { nachrichtArten, teileAus, verweisArten } from './texte.ts'

/**
 * One message of a thread. A question stands on the right with its author; an answer on the left, its marks as links to the
 * Vorgänge (only those the server let stand), then its cards and, quietly, what the Assistent looked at.
 */
export function Nachricht({ mandantId, threadId, nachricht }: { mandantId: string; threadId: string; nachricht: AssistentNachricht }) {
  const frage = nachricht.rolle === 'Person'
  const kopf = frage ? (nachricht.verfasser ?? 'Person') : 'Assistent'
  const art = nachrichtArten[nachricht.art]
  return (
    <ChatBubble
      seite={frage ? 'rechts' : 'links'}
      leise={nachricht.art === 'Fehler' || nachricht.art === 'Limit'}
      kopf={
        <>
          <span className="font-semibold text-ink">{kopf}</span> · {formatDateTime(nachricht.erstelltAm)}
          {art ? ` · ${art}` : null}
        </>
      }
      danach={
        <>
          {nachricht.karten.length > 0 ? (
            <ul className="grid w-full max-w-[42rem] gap-3">
              {nachricht.karten.map((karte) => (
                <li key={karte.id}>
                  <KarteAnsicht mandantId={mandantId} threadId={threadId} karte={karte} />
                </li>
              ))}
            </ul>
          ) : null}
          {nachricht.schritte.length > 0 ? <p className="text-xs text-ink-muted">Dafür: {nachricht.schritte.join(', ')}</p> : null}
        </>
      }
    >
      <AntwortText mandantId={mandantId} text={nachricht.text} verweise={nachricht.verweise} />
    </ChatBubble>
  )
}

function AntwortText({ mandantId, text, verweise }: { mandantId: string; text: string; verweise: AssistentVerweis[] }) {
  return teileAus(text).map((teil, index) => {
    const verweis = teil.ref ? verweise.find((entry) => entry.ref === teil.ref) : undefined
    return verweis ? <VerweisLink key={index} mandantId={mandantId} verweis={verweis} /> : <span key={index}>{teil.text}</span>
  })
}

/** A cited Vorgang as a link to its page, with the year of the Vorgang in the address. */
export function VerweisLink({ mandantId, verweis }: { mandantId: string; verweis: AssistentVerweis }) {
  const jahr = verweis.jahr ?? undefined
  const inhalt: ReactNode = (
    <>
      <span className="sr-only">{verweisArten[verweis.art]}: </span>
      <span className="truncate">{verweis.bezeichnung}</span>
    </>
  )
  const props = { className: chipLook(), title: `${verweisArten[verweis.art]} öffnen` }
  switch (verweis.art) {
    case 'Buchung':
      return (
        <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: verweis.kennung }} search={{ jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Vorschlag':
      return (
        <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: verweis.kennung, jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Beleg':
      return (
        <Link to="/m/$mandantId/belege" params={{ mandantId }} search={{ beleg: verweis.kennung, jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Uva':
      return (
        <Link to="/m/$mandantId/uva" params={{ mandantId }} search={{ zeitraum: verweis.kennung, jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Wirtschaftsgut':
      return (
        <Link to="/m/$mandantId/anlagen" params={{ mandantId }} search={{ wirtschaftsgut: verweis.kennung, jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Rechnung':
      return (
        <Link to="/m/$mandantId/rechnungen/$rechnungId" params={{ mandantId, rechnungId: verweis.kennung }} search={{ jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Vermittlungsfall':
      return (
        <Link to="/m/$mandantId/vermittlungsfaelle" params={{ mandantId }} {...props}>
          {inhalt}
        </Link>
      )
    case 'EinnahmenAusgaben':
      return (
        <Link to="/m/$mandantId/einnahmen-ausgaben" params={{ mandantId }} search={{ jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Fahrten':
      return (
        <Link to="/m/$mandantId/fahrten" params={{ mandantId }} search={{ jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Eigenverbrauch':
      return (
        <Link to="/m/$mandantId/eigenverbrauch" params={{ mandantId }} search={{ jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Veranlagung':
      return (
        <Link to="/m/$mandantId/veranlagung" params={{ mandantId }} search={{ jahr }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Pruefung':
      // The Kennung is the year or a period („2026-Q3“); the address keeps only a period.
      return (
        <Link to="/m/$mandantId/pruefung" params={{ mandantId }} search={{ jahr, ...validatePruefungSuche({ zeitraum: verweis.kennung }) }} {...props}>
          {inhalt}
        </Link>
      )
    case 'Unterlage':
    case 'EigeneUnterlage': {
      // Deleted for good since: the citation stays as written, without a way to a Unterlage that is no longer there.
      // Inline and wrapping rather than a truncated chip, so the whole name stays readable on a narrow screen.
      if (verweis.nichtMehrHinterlegt) {
        return (
          <span className="mx-0.5 box-decoration-clone rounded-control border border-dashed border-line bg-sunken px-1.5 py-0.5 text-sm text-ink-muted">
            <span className="sr-only">{verweisArten[verweis.art]}: </span>
            {verweis.bezeichnung} <span className="text-xs whitespace-nowrap">(nicht mehr hinterlegt)</span>
          </span>
        )
      }

      // „<Unterlage>:<Abschnitt>“: the version opens with the cited section marked.
      const [unterlageId = '', abschnitt = ''] = verweis.kennung.split(':')
      return (
        <Link
          to="/m/$mandantId/assistent/unterlagen/$bereich/$unterlageId"
          params={{ mandantId, bereich: verweis.art === 'Unterlage' ? 'allgemein' : 'eigen', unterlageId }}
          hash={`abschnitt-${abschnitt}`}
          {...props}
        >
          {inhalt}
        </Link>
      )
    }
    case 'Geschaeftspartner':
    case 'Kategorie':
      return (
        <Link
          to="/m/$mandantId/stammdaten/$section"
          params={{ mandantId, section: verweis.art === 'Kategorie' ? 'kategorien' : 'partner' }}
          {...props}
        >
          {inhalt}
        </Link>
      )
  }
}
