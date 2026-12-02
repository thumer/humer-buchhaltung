import { Sparkles } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { useDurchsehen, type Pruefung } from '../api/pruefung.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDateTime } from '../ui/format.ts'
import { Section } from '../ui/Layout.tsx'

/**
 * The review of the scope by the language model, below the fixed rules: only on a click, with a sentence where the data go and
 * that it costs tokens; then when it ran, how much it saw, whether the Buchungen changed since, and its conjectures
 * (`children`). The conjectures count apart and never make the Prüfung unclean.
 */
export function KiDurchsicht({ mandantId, pruefung, children }: { mandantId: string; pruefung: Pruefung; children: ReactNode }) {
  const durchsehen = useDurchsehen(mandantId)
  const [meldung, setMeldung] = useState<{ kind: 'warning' | 'error'; text: string } | null>(null)
  const { durchsicht } = pruefung
  const letzte = durchsicht.letzte
  const laeuft = durchsicht.laeuft || durchsehen.isPending

  function starten() {
    setMeldung(null)
    durchsehen.mutate(
      { jahr: pruefung.jahr, zeitraum: pruefung.zeitraum },
      {
        onSuccess: (ergebnis) => setMeldung(ergebnis.problem ? { kind: 'warning', text: ergebnis.problem } : null),
        onError: (error) => setMeldung({ kind: 'error', text: errorText(error, 'Die Durchsicht ging nicht durch.') }),
      },
    )
  }

  return (
    <Section
      title={pruefung.zahlen.vermutungen > 0 ? `Von der KI vermutet (${pruefung.zahlen.vermutungen})` : 'Von der KI vermutet'}
      lead="Vermutungen eines Sprachmodells, keine Prüfung nach Regeln. Sie zählen nicht dazu, ob die Prüfung sauber ist; gerechnet oder geändert wird dabei nichts."
    >
      <div className="grid gap-4">
        {durchsicht.verfuegbar ? (
          <div className="grid gap-3 rounded-card border border-line p-4">
            <p className="text-sm text-ink-muted">
              Auf Wunsch sieht ein Sprachmodell die Buchungen von {pruefung.bezeichnung} zusätzlich auf Unplausibles durch. Dafür gehen diese Buchungen
              (Datum, Partner, Kategorie, Beträge, Texte) an das Sprachmodell in Azure (EU); das kostet Tokens aus dem Monatslimit des Assistenten.
            </p>
            {letzte ? (
              <p className="text-sm">
                Zuletzt durchgesehen {formatDateTime(letzte.am)}
                {letzte.von ? ` von ${letzte.von}` : ''}: {formatCount(letzte.durchgesehen, 'Buchung', 'Buchungen')},{' '}
                {letzte.vermutungen === 0 ? 'nichts vermutet' : formatCount(letzte.vermutungen, 'Vermutung', 'Vermutungen')}.
              </p>
            ) : null}
            {letzte && letzte.durchgesehen < letzte.gesamt ? (
              <Notice kind="info">
                Durchgesehen wurden nur die ersten {letzte.durchgesehen} von {letzte.gesamt} Buchungen (nach Belegdatum). Für den Rest bitte einzelne
                Voranmeldungszeiträume durchsehen lassen.
              </Notice>
            ) : null}
            {letzte?.geaendert ? (
              <Notice kind="warning">Seit dieser Durchsicht haben sich Buchungen geändert. Die Vermutungen beziehen sich auf den Stand davor.</Notice>
            ) : null}
            {meldung ? <Notice kind={meldung.kind}>{meldung.text}</Notice> : null}
            <div className="flex flex-wrap [&>button]:whitespace-nowrap">
              <Button onClick={starten} disabled={laeuft}>
                <Sparkles aria-hidden="true" className="size-4" />
                {laeuft ? 'Die KI sieht durch …' : letzte ? 'Erneut von der KI durchsehen lassen' : 'Zusätzlich von der KI durchsehen lassen'}
              </Button>
            </div>
          </div>
        ) : (
          <Notice kind="info">Die Durchsicht durch die KI ist nicht eingerichtet. Die festen Regeln prüfen wie gewohnt.</Notice>
        )}
        {children}
      </div>
    </Section>
  )
}
