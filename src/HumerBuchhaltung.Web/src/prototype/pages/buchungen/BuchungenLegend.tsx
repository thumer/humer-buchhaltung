import { GitCompareArrows, Landmark, Undo2 } from 'lucide-react'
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
      <p>
        Beleg → Buchung → Zahlung. Ein Beleg, der noch nicht gebucht ist, zählt nirgends; er wartet unter „Belege“. Aus ihm wird eine Buchung, und
        diese zählt, sobald sie bezahlt ist – {ohneUva ? 'im Jahr der Zahlung' : 'im Quartal und im Jahr der Zahlung'}. Die Zahlung belegt eine
        Bankzeile, oder sie ist von Hand eingetragen (bar, privat ausgelegt oder ein Zahlungstag ohne Bankzeile).
      </p>
      <dl className="grid gap-2.5">
        <Entry term="Datum">
          {ohneUva
            ? 'Der Tag, der zählt: bei Einnahmen der Zahlungseingang, bei Ausgaben die Zahlung, frühestens aber das Belegdatum. Ist noch nicht bezahlt, steht das Belegdatum da – gezählt wird erst mit der Zahlung.'
            : 'Der Tag, der das Quartal bestimmt: bei Einnahmen der Zahlungseingang, bei Ausgaben die Zahlung, frühestens aber das Belegdatum. Ist noch nicht bezahlt, steht das Belegdatum da – das Quartal steht dann noch nicht fest.'}
        </Entry>
        <Entry term={<span className="text-sm font-normal text-ink-muted">Beleg vom … – {ohneUva ? 'zählt im Jahr …' : 'zählt im …'}</span>}>
          Das Belegdatum liegt {ohneUva ? 'in einem anderen Jahr' : 'in einem anderen Zeitraum'} als dem, in dem die Buchung zählt – etwa eine Rechnung vom
          November, die erst im Jänner bezahlt wurde. Welcher Tag entscheidet, steht in der geöffneten Buchung.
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
        <Entry term={<Badge tone="warning">unbezahlt</Badge>}>Die Buchung ist noch nicht bezahlt und zählt deshalb noch nicht. Ein Klick führt zur Zahlung der Buchung.</Entry>
        <Entry
          term={
            <>
              <Landmark aria-hidden="true" className="size-4" /> Bank
            </>
          }
        >
          Über die Bank bezahlt: eine Bankzeile belegt die Zahlung, eine Zahl daneben sagt, wie viele es sind. Ohne Zeichen ist bar, privat ausgelegt
          oder als Entnahme bezahlt.
        </Entry>
        <Entry term={<Badge>ohne Bankzeile</Badge>}>
          Als über die Bank bezahlt eingetragen, aber noch keine Bankzeile zugeordnet – der Zahlungstag wurde von Hand eingegeben und ist noch nicht
          belegt. Zugeordnet wird auf der Seite „Bank“.
        </Entry>
        <Entry term={<Badge tone="warning">Kein Beleg</Badge>}>
          Zu dieser Buchung ist noch kein Beleg abgelegt; ein Klick führt dorthin, wo er nachgereicht wird. Ein Storno braucht keinen eigenen.
        </Entry>
        <Entry term={<Badge tone="warning">Möglicherweise doppelt</Badge>}>
          Diese Buchung und eine andere zählen wahrscheinlich denselben Geschäftsfall zweimal – etwa einmal aus der Bankzeile und einmal aus dem Beleg
          gebucht. Ein Klick führt zu „Mögliche Doppelte“: Dort stehen beide nebeneinander, und Sie entscheiden, ob sie zu einer Buchung zusammengeführt
          werden oder ob es zwei verschiedene Fälle sind.
        </Entry>
        <Entry term="von Hand · aus Beleg · aus Bankzeile">Woher die Buchung stammt, klein bei der Beleg-Nr.</Entry>
        <Entry term="40 % privat">Ein Teil der Ausgabe ist privat; bei verschiedenen Anteilen je Position steht „Privatanteil“.</Entry>
        {ohneUva ? null : (
          <>
            <Entry term={<StatusBadge status="Gemeldet" />}>
              In einer UVA gemeldet. Die Buchung bleibt änderbar und löschbar bis zum Jahresabschluss; die Meldung bleibt, wie sie ist.
            </Entry>
            <Entry
              term={
                <span className="inline-flex items-center gap-1 text-sm">
                  <GitCompareArrows aria-hidden="true" className="size-3.5" /> seit Meldung geändert
                </span>
              }
            >
              Die Buchung ist anders, als sie gemeldet wurde, oder zählt jetzt in einem anderen Zeitraum; „nach Meldung dazugekommen“: erst nach der Meldung ihres
              Zeitraums erfasst. Die Seite „UVA“ zeigt den Unterschied.
            </Entry>
          </>
        )}
        <Entry
          term={
            <>
              <StatusBadge status="Festgeschrieben" />
              <Badge>Jahr abgeschlossen</Badge>
            </>
          }
        >
          Das Jahr ist abgeschlossen: Die Buchung bleibt, wie sie ist. Korrigiert wird nur noch mit einem Storno im offenen Jahr.
        </Entry>
        <Entry
          term={
            <>
              <Undo2 aria-hidden="true" className="size-3.5" /> Storno
            </>
          }
        >
          Hebt eine Buchung mit umgekehrten Beträgen auf. Das Original bleibt unverändert stehen; beide tragen dieselbe Beleg-Nr. und verweisen aufeinander.
          Neu storniert wird nur noch eine Buchung eines abgeschlossenen Jahres; im offenen Jahr wird stattdessen geändert oder gelöscht.
        </Entry>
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
