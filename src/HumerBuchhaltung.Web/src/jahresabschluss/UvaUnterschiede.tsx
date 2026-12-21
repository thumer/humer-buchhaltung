import { useNavigate } from '@tanstack/react-router'
import { useState } from 'react'
import type { JahresabschlussStand } from '../api/jahresabschluss.ts'
import { VergleichTabelle, VergleichZahlen } from '../prototype/pages/uva/Vergleich.tsx'
import { unterschiedText } from '../prototype/pages/uva/uva.ts'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { Amount, Section } from '../ui/Layout.tsx'
import { DataTable } from '../ui/Table.tsx'

/**
 * Before closing: each reported period whose books differ from its report, with Kennzahl 095 as reported, by the books
 * and the difference, and the reported periods of the year together. A note, never a hindrance – closing leaves it as it
 * is. Each period leads to its UVA. Nothing while every report matches the books.
 */
export function UvaUnterschiede({ mandantId, stand }: { mandantId: string; stand: JahresabschlussStand }) {
  const navigate = useNavigate()
  const [jeKennzahl, setJeKennzahl] = useState(false)
  const differenzen = stand.uvaDifferenzen ?? []
  const vergleich = stand.uvaVergleich ?? null
  if (differenzen.length === 0 && !vergleich?.hatUnterschied) return null
  const jahr = stand.jahr

  return (
    <Section title="UVA: gemeldet und laut Büchern" lead="Kennzahl 095 je gemeldetem Zeitraum: Zahllast positiv, Guthaben mit Minus. Eine Zeile führt zur UVA des Zeitraums.">
      <Notice>
        Hinweis, kein Hindernis: Seit der Meldung haben sich Buchungen geändert. Ein Unterschied wird mit einer berichtigten UVA gemeldet oder mit der Jahreserklärung
        ausgeglichen – was für Sie gilt, klärt die Steuerberatung. Das Jahr lässt sich trotzdem abschließen; danach bleibt alles, wie es ist.
      </Notice>

      {differenzen.length > 0 ? (
        <div className="mt-4">
          <DataTable
            caption={`Gemeldete Zeiträume ${jahr} mit Unterschied zur Meldung`}
            dense
            rows={differenzen}
            rowKey={(entry) => entry.kennung}
            onOpen={(entry) => void navigate({ to: '/m/$mandantId/uva', params: { mandantId }, search: { jahr, zeitraum: entry.kennung } })}
            columns={[
              {
                key: 'zeitraum',
                header: 'Zeitraum',
                cell: (entry) => (
                  <span className="grid">
                    <span className="font-semibold">{entry.bezeichnung}</span>
                    <span className="text-sm text-ink-muted">{unterschiedText(entry.differenz)}</span>
                  </span>
                ),
              },
              { key: 'gemeldet', header: 'Gemeldet', align: 'right', hideOnPhone: true, cell: (entry) => <Amount value={entry.gemeldet} /> },
              { key: 'lautBuechern', header: 'Laut Büchern', align: 'right', hideOnPhone: true, cell: (entry) => <Amount value={entry.lautBuechern} /> },
              {
                key: 'unterschied',
                header: 'Unterschied',
                align: 'right',
                cell: (entry) => (
                  <span className="grid justify-items-end gap-0.5">
                    <Amount value={entry.differenz} className="font-semibold" />
                    {/* On a phone the columns of reported and booked figures are left out; their values stand here. */}
                    <span className="text-sm text-ink-muted sm:hidden">
                      gemeldet <Amount value={entry.gemeldet} />
                    </span>
                    <span className="text-sm text-ink-muted sm:hidden">
                      laut Büchern <Amount value={entry.lautBuechern} />
                    </span>
                  </span>
                ),
              },
            ]}
          />
        </div>
      ) : null}

      {vergleich ? (
        <div className="mt-6 grid gap-3">
          <h3>Gemeldete Zeiträume {jahr} zusammen</h3>
          <VergleichZahlen ergebnis={vergleich.ergebnis} size="sm" />
          <Disclosure label="Je Kennzahl" summary={`Gemeldet, laut Büchern und Unterschied für jede Kennzahl von ${jahr}.`} open={jeKennzahl} onOpenChange={setJeKennzahl}>
            <VergleichTabelle kennzahlen={vergleich.kennzahlen} caption={`Gemeldet und laut Büchern je Kennzahl, ${jahr}`} />
          </Disclosure>
        </div>
      ) : null}
    </Section>
  )
}
