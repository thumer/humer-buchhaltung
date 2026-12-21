import { ChevronRight } from 'lucide-react'
import { useState } from 'react'
import type { UvaJahr, UvaZeitraum } from '../../../api/uva.ts'
import { Disclosure } from '../../../ui/Disclosure.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Amount, RowButton, RowList, RowTitle, Section } from '../../../ui/Layout.tsx'
import { VergleichTabelle, VergleichZahlen } from './Vergleich.tsx'
import { unterschiedText } from './uva.ts'

/** Where a period stands, in a few words: reported when, or why not yet. */
function standText(zeitraum: UvaZeitraum): string {
  if (zeitraum.gemeldet) {
    return zeitraum.status === 'Berichtigt' ? `berichtigt am ${formatDate(zeitraum.gemeldet.gemeldetAm)}` : `gemeldet am ${formatDate(zeitraum.gemeldet.gemeldetAm)}`
  }
  if (zeitraum.vorDerAnwendung) return 'vor der Anwendung, außerhalb gemeldet'
  if (zeitraum.lage === 'Kommend') return `beginnt am ${formatDate(zeitraum.von)}`
  if (zeitraum.lage === 'Laufend') return `nicht gemeldet, läuft bis ${formatDate(zeitraum.bis)}`
  return `nicht gemeldet, fällig am ${formatDate(zeitraum.faelligAm)}`
}

/** At the end of a row: the difference of a reported period to its report, or that it matches. */
function Unterschied({ zeitraum }: { zeitraum: UvaZeitraum }) {
  if (!zeitraum.gemeldet || zeitraum.differenz == null) return null
  if (zeitraum.differenz === 0) return <span className="text-ink-muted">stimmt überein</span>
  return (
    <span className="grid justify-items-end">
      <span className="text-sm text-ink-muted">Unterschied</span>
      <Amount value={zeitraum.differenz} className="font-semibold" />
      <span className="sr-only">, {unterschiedText(zeitraum.differenz)}</span>
    </span>
  )
}

/**
 * The periods of the year with where each stands and, once reported, its difference to the report; below, the reported
 * periods together as reported against the books. Periods not reported yet are named, so the total is not taken for the
 * whole year. Choosing a period shows it above.
 */
export function JahrUeberblick({ daten, onWaehlen }: { daten: UvaJahr; onWaehlen: (kennung: string) => void }) {
  const [jeKennzahl, setJeKennzahl] = useState(false)
  const { jahr, zeitraeume, vergleich } = daten
  const nichtGemeldet = (daten.nichtGemeldet ?? []).map((kennung) => zeitraeume.find((zeitraum) => zeitraum.kennung === kennung)?.bezeichnung ?? kennung)
  if (zeitraeume.length === 0) return null

  return (
    <Section title={`Das Jahr ${jahr}`} lead="Je Zeitraum, ob er gemeldet ist und ob die Bücher heute noch mit der Meldung übereinstimmen.">
      <RowList>
        {zeitraeume.map((zeitraum) => (
          <RowButton key={zeitraum.kennung} onClick={() => onWaehlen(zeitraum.kennung)}>
            <RowTitle title={zeitraum.bezeichnung} sub={standText(zeitraum)} />
            <span className="ml-auto flex shrink-0 items-center gap-2 text-right">
              <Unterschied zeitraum={zeitraum} />
              <ChevronRight aria-hidden="true" className="size-5 text-ink-muted" />
            </span>
          </RowButton>
        ))}
      </RowList>

      {vergleich ? (
        <div className="mt-6 grid gap-3">
          <h3>Gemeldete Zeiträume zusammen</h3>
          {nichtGemeldet.length > 0 ? (
            <Notice>
              Noch nicht gemeldet: {nichtGemeldet.join(', ')}. Die Summe enthält nur die gemeldeten Zeiträume und ist deshalb nicht das ganze Jahr.
            </Notice>
          ) : null}
          <VergleichZahlen ergebnis={vergleich.ergebnis} size="sm" />
          {vergleich.hatUnterschied ? (
            <p className="text-ink-muted">
              Ein Unterschied ist kein Fehler. Er wird mit einer berichtigten UVA gemeldet oder mit der Jahreserklärung ausgeglichen – was für Sie gilt, klärt die
              Steuerberatung.
            </p>
          ) : (
            <p className="text-ink-muted">Die Bücher stimmen mit allem überein, was gemeldet ist.</p>
          )}
          <Disclosure label="Je Kennzahl" summary="Gemeldet, laut Büchern und Unterschied für jede Kennzahl des Jahres." open={jeKennzahl} onOpenChange={setJeKennzahl}>
            <VergleichTabelle kennzahlen={vergleich.kennzahlen} caption={`Gemeldet und laut Büchern je Kennzahl, ${jahr}`} />
          </Disclosure>
        </div>
      ) : zeitraeume.some((zeitraum) => !zeitraum.vorDerAnwendung) ? (
        <p className="mt-4 text-ink-muted">In {jahr} ist noch kein Zeitraum gemeldet.</p>
      ) : null}
    </Section>
  )
}
