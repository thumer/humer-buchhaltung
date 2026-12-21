import { Link } from '@tanstack/react-router'
import type { BuchungUva } from '../../api/buchungen.ts'
import { Notice } from '../../ui/Feedback.tsx'
import { formatDate } from '../../ui/format.ts'

/** The year of a period key such as „2026-Q2“. */
const jahrDerKennung = (kennung: string) => Number(kennung.slice(0, 4))

/**
 * Where an opened Buchung that can be changed stands against the UVA, as the server says it (`BuchungView.uva`): part of a
 * report, or counting in a reported period without being in its report. Calm information, never a lock
 * (docs/AENDERN-STATT-STORNO.md); nothing while its period is not reported.
 */
export function UvaHinweis({ mandantId, uva }: { mandantId: string; uva: BuchungUva }) {
  const ziel = uva.enthaltenIn ?? (uva.gemeldet ? uva.zeitraum : null)
  if (!ziel) return null
  const enthalten = uva.enthaltenIn !== null
  const bezeichnung = (enthalten ? uva.enthaltenInBezeichnung : uva.bezeichnung) ?? ''
  // The day of the report belongs to the period the Buchung counts in now; after a move it would name another report.
  const verschoben = enthalten && uva.zeitraum !== uva.enthaltenIn
  const am = uva.gemeldetAm && !verschoben ? formatDate(uva.gemeldetAm) : null

  return (
    <Notice>
      {enthalten ? (
        <>
          Gemeldet mit der UVA {bezeichnung}
          {am ? ` am ${am}` : ''}. Sie können die Buchung trotzdem ändern oder löschen – die Meldung bleibt, wie sie ist, und die UVA zeigt den Unterschied.
        </>
      ) : (
        <>
          Das {bezeichnung} ist schon gemeldet{am ? ` (am ${am})` : ''}; diese Buchung ist in der Meldung nicht enthalten. Sie zählt trotzdem dort, und die UVA zeigt
          den Unterschied.
        </>
      )}
      {enthalten && uva.weichtAb ? (
        <span className="mt-1 block font-medium">
          {verschoben
            ? `Seit der Meldung geändert: Sie zählt jetzt ${uva.bezeichnung ? `im ${uva.bezeichnung}` : 'in keinem Zeitraum'} – die UVA zeigt den Unterschied.`
            : /* A change that moves no reported figure (the net amount of an Ausgabe) shows no difference there. */
              'Seit der Meldung geändert. Ändert das einen gemeldeten Wert, zeigt die UVA den Unterschied.'}
        </span>
      ) : null}
      <span className="mt-1 block">
        <Link to="/m/$mandantId/uva" params={{ mandantId }} search={{ jahr: jahrDerKennung(ziel), zeitraum: ziel }}>
          Zur UVA {bezeichnung}
        </Link>
      </span>
    </Notice>
  )
}
