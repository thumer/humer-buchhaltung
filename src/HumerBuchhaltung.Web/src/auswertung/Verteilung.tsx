import type { EinnahmenAusgabenRechnung } from '../api/einnahmenAusgaben.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { Stat } from '../ui/Figures.tsx'
import { formatDate, formatEuro, formatNumber, formatPercent } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'

/** The share of each Beteiligter right below the result; each opens how the result was divided. */
export function Anteile({ rechnung, onOpen }: { rechnung: EinnahmenAusgabenRechnung; onOpen: () => void }) {
  const { verteilung, jahr } = rechnung
  if (verteilung.anteile.length === 0) {
    return (
      <Notice className="mt-3">
        Für {jahr} ist keine Verteilung auf Beteiligte hinterlegt. Wer welchen Anteil hat, steht in den Stammdaten unter „Personen“.
      </Notice>
    )
  }

  // With one key for the whole year its percentages are the shares; with a change they differ by person and period.
  const einziger = verteilung.abschnitte.length === 1 ? verteilung.abschnitte[0] : undefined
  const prozent = (personId: string) => einziger?.anteile.find((anteil) => anteil.personId === personId)?.prozent

  return (
    <div className="mt-3 grid gap-3 sm:grid-cols-2">
      {verteilung.anteile.map((anteil) => {
        const satz = prozent(anteil.personId)
        return (
          <Stat
            key={anteil.personId}
            size="sm"
            label={satz === undefined ? anteil.name : `${anteil.name}, ${formatPercent(satz)}`}
            amount={anteil.betrag}
            sub={anteil.grundfreibetrag > 0 ? `Nach Grundfreibetrag (${formatEuro(anteil.grundfreibetrag)}): ${formatEuro(anteil.nachGrundfreibetrag)}` : undefined}
            onOpen={onOpen}
            openHint="Aufteilung anzeigen"
          />
        )
      })}
    </div>
  )
}

/** How the result was divided: the keys of the year with their days, the rounding, and the Grundfreibetrag. */
export function VerteilungDialog({ rechnung, onClose }: { rechnung: EinnahmenAusgabenRechnung; onClose: () => void }) {
  const { verteilung, jahr, ergebnis } = rechnung
  const erster = verteilung.abschnitte[0]
  const spaeterBegonnen = erster !== undefined && verteilung.tageVerteilt < verteilung.tageImJahr

  return (
    <Dialog
      size="lg"
      title={`Aufteilung ${jahr}`}
      description={
        verteilung.unterjaehrig
          ? `Die Anteile haben sich ${jahr} geändert. Jede Verteilung zählt für die Tage, an denen sie galt; so wird das Ergebnis von ${formatEuro(ergebnis)} nach Tagen aufgeteilt.`
          : `Das Ergebnis von ${formatEuro(ergebnis)} wird nach der Verteilung aufgeteilt, die ${jahr} gegolten hat.`
      }
      onClose={onClose}
    >
      <DataTable
        caption={`Verteilungen ${jahr}`}
        dense
        rows={verteilung.abschnitte}
        rowKey={(abschnitt) => abschnitt.von}
        columns={[
          {
            key: 'zeitraum',
            header: 'Gilt',
            cell: (abschnitt) => (
              <span className="grid">
                <span className="tabular-nums">
                  {formatDate(abschnitt.von)} bis {formatDate(abschnitt.bis)}
                </span>
                <span className="text-sm text-ink-muted">{abschnitt.tage === 1 ? '1 Tag' : `${abschnitt.tage} Tage`}</span>
              </span>
            ),
          },
          {
            key: 'anteile',
            header: 'Anteile',
            cell: (abschnitt) => abschnitt.anteile.map((anteil) => `${anteil.name} ${formatPercent(anteil.prozent)}`).join(', '),
          },
        ]}
      />

      {spaeterBegonnen ? (
        <Notice className="mt-4">
          Die erste Verteilung gilt erst ab {formatDate(erster.von)}. Aufgeteilt wird nach den {verteilung.tageVerteilt} Tagen ab dann; für die Zeit davor ist niemand beteiligt.
        </Notice>
      ) : null}

      <ul className="mt-5 grid gap-2">
        {verteilung.anteile.map((anteil) => (
          <li key={anteil.personId} className="flex flex-wrap items-baseline justify-between gap-x-6 border-b border-line pb-2">
            <span className="grid">
              <span>{anteil.name}</span>
              {anteil.grundfreibetrag > 0 ? (
                <span className="text-sm text-ink-muted">
                  abzüglich Grundfreibetrag {formatEuro(anteil.grundfreibetrag)}, bleiben {formatEuro(anteil.nachGrundfreibetrag)}
                </span>
              ) : null}
            </span>
            <Amount value={anteil.betrag} className="font-semibold" />
          </li>
        ))}
      </ul>

      <p className="mt-4 text-sm text-ink-muted">
        Jeder Anteil wird auf den Cent abgeschnitten. Fehlt dann ein Cent zum Ergebnis, bekommt ihn, wer den größten abgeschnittenen Rest hat, bei Gleichstand wer zuerst
        genannt ist (der größere Anteil, dann nach dem Namen). So ergeben die Anteile zusammen genau das Ergebnis.
      </p>
      {verteilung.grundfreibetrag ? (
        <p className="mt-3 text-sm text-ink-muted">
          Der Grundfreibetrag ({formatPercent(verteilung.grundfreibetrag.prozent)} des Gewinns, bemessen höchstens von{' '}
          {formatNumber(verteilung.grundfreibetrag.hoechstBemessungsgrundlage)} € für den ganzen Betrieb) wird nach den Anteilen am Gewinn aufgeteilt, ebenfalls auf den
          Cent. Gezeigt ist nur der Grundfreibetrag, kein investitionsbedingter Gewinnfreibetrag.
        </p>
      ) : null}
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}
