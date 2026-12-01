import { Undo2 } from 'lucide-react'
import type { ReactNode } from 'react'
import { Badge } from '../../../ui/Feedback.tsx'
import { Kbd } from '../../../ui/Keyboard.tsx'
import { StatusBadge } from '../../components/StatusBadge.tsx'
import { ArtIcon } from './BuchungenTable.tsx'

function Entry({ term, children }: { term: ReactNode; children: ReactNode }) {
  return (
    <div className="grid gap-1 sm:grid-cols-[11rem_1fr] sm:gap-4">
      <dt className="flex flex-wrap items-center gap-1.5 font-medium text-ink">{term}</dt>
      <dd>{children}</dd>
    </div>
  )
}

/** What the columns and marks of the list mean, right below it: no term without an explanation. */
export function BuchungenLegend({ ohneUva }: { ohneUva?: boolean }) {
  return (
    <section aria-labelledby="buchungen-legende" className="grid gap-3 text-sm text-ink-muted">
      <h2 id="buchungen-legende" className="text-base font-semibold text-ink">
        So ist die Liste zu lesen
      </h2>
      <dl className="grid gap-2.5">
        <Entry term="Datum">
          {ohneUva
            ? 'Der Tag, der zählt: bei Einnahmen der Zahlungseingang, bei Ausgaben die Zahlung, frühestens aber das Belegdatum. Ist noch nicht bezahlt, steht das Belegdatum mit „(offen)“ da – gezählt wird erst mit der Zahlung.'
            : 'Der Tag, der das Quartal bestimmt: bei Einnahmen der Zahlungseingang, bei Ausgaben die Zahlung, frühestens aber das Belegdatum. Ist noch nicht bezahlt, steht das Belegdatum mit „(offen)“ da – das Quartal steht dann noch nicht fest.'}
        </Entry>
        <Entry
          term={
            <>
              <ArtIcon art="Einnahme" /> <ArtIcon art="Ausgabe" />
            </>
          }
        >
          Einnahme und Ausgabe. Ausgaben stehen mit Minus, damit jede Summe unten „Einnahmen minus Ausgaben“ ergibt.
        </Entry>
        <Entry term="Netto · USt · Brutto">
          {ohneUva
            ? 'Die Beträge laut Beleg, bei mehreren Positionen zusammengezählt. Ohne Vorsteuerabzug (Kleinunternehmer) ist die Umsatzsteuer auf einer Ausgabe Teil der Ausgabe; es zählt der Betrag brutto.'
            : 'Die Beträge laut Beleg, bei mehreren Positionen zusammengezählt. Die Summe der USt ist Umsatzsteuer der Einnahmen minus Umsatzsteuer auf den Ausgaben; was an das Finanzamt geht, rechnet die UVA (dort zählen zum Beispiel Privatanteile nicht).'}
        </Entry>
        <Entry
          term={
            <>
              <StatusBadge status="Geprueft" />
              {ohneUva ? null : <StatusBadge status="Gemeldet" />}
            </>
          }
        >
          {ohneUva
            ? 'Geprüft heißt bestätigt und noch änderbar; korrigiert wird eine gesperrte Buchung mit einem Storno.'
            : 'Geprüft heißt bestätigt und noch änderbar. Gemeldet heißt: in einer abgegebenen UVA enthalten und gesperrt – korrigiert wird mit einem Storno.'}
        </Entry>
        <Entry
          term={
            <>
              <Undo2 aria-hidden="true" className="size-3.5" /> Storno
            </>
          }
        >
          Hebt eine Buchung mit umgekehrten Beträgen auf. Das Original bleibt unverändert stehen; beide tragen dieselbe Beleg-Nr. und verweisen
          aufeinander.
        </Entry>
        <Entry term={<Badge tone="warning">Kein Beleg</Badge>}>Zu dieser Buchung ist noch kein Beleg abgelegt. Ein Storno braucht keinen eigenen.</Entry>
      </dl>
      <p className="flex flex-wrap items-center gap-x-5 gap-y-2 pointer-coarse:hidden">
        <span className="inline-flex items-center gap-1.5">
          <Kbd combo="ArrowUp" />
          <Kbd combo="ArrowDown" /> Zeile wechseln
        </span>
        <span className="inline-flex items-center gap-1.5">
          <Kbd combo="Enter" /> Buchung öffnen
        </span>
        <span className="inline-flex items-center gap-1.5">
          <Kbd combo="n" /> neue Buchung
        </span>
        <span className="inline-flex items-center gap-1.5">
          <Kbd combo="/" /> zur Suche
        </span>
      </p>
    </section>
  )
}
