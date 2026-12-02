import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { useSetEaJahr } from '../api/buchungen.ts'
import type { EinnahmenAusgabenRechnung, JahreswechselPosten } from '../api/einnahmenAusgaben.ts'
import { errorText } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { Button } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate } from '../ui/format.ts'
import { Amount, Row, RowList, RowTitle, Section } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'

/**
 * Payments within 15 days of a turn of the year for a Leistung of the other year, their Kategorien marked regelmäßig
 * wiederkehrend. The year of payment counts, as the family always did; each may be assigned to the year it belongs to
 * on purpose, one at a time, and the assignment taken back. Shown on the statements of both years concerned.
 */
export function Jahreswechsel({ rechnung }: { rechnung: EinnahmenAusgabenRechnung }) {
  if (rechnung.jahreswechsel.length === 0) return null
  return (
    <Section
      title="Zahlungen um den Jahreswechsel"
      lead={`Gezählt wird im Jahr der Zahlung. Regelmäßig wiederkehrende Zahlungen, die bis zu 15 Tage vor oder nach dem Jahreswechsel fließen und zum anderen Jahr gehören, lassen sich hier bewusst jenem Jahr zuordnen (§ 19 EStG).`}
    >
      <RowList>
        {rechnung.jahreswechsel.map((posten) => (
          <Zeile key={posten.buchungId} posten={posten} jahr={rechnung.jahr} />
        ))}
      </RowList>
    </Section>
  )
}

function Zeile({ posten, jahr }: { posten: JahreswechselPosten; jahr: number }) {
  const mandantId = useMandantId()
  const zuordnen = useSetEaJahr(mandantId)
  const toast = useToast()
  const [fehler, setFehler] = useState<string | null>(null)
  const zaehltIn = posten.zugeordnet ? posten.zieljahr : posten.zahlungsjahr
  const hier = zaehltIn === jahr

  function aendern(neu: number | null) {
    setFehler(null)
    zuordnen.mutate(
      { id: posten.buchungId, jahr: neu, version: posten.version },
      {
        onSuccess: () =>
          toast({
            text: neu === null ? `„${posten.belegnummer}“ zählt wieder im Jahr der Zahlung (${posten.zahlungsjahr}).` : `„${posten.belegnummer}“ zählt jetzt im Jahr ${neu}.`,
            undo: () => zuordnen.mutate({ id: posten.buchungId, jahr: neu === null ? posten.zieljahr : null, version: posten.version + 1 }),
          }),
        onError: (error) => setFehler(errorText(error, 'Das hat nicht geklappt. Bitte die Seite neu laden.')),
      },
    )
  }

  const titel = [posten.partner, posten.text].filter(Boolean).join(' · ')
  const stand = posten.zugeordnet
    ? `Dem Jahr ${posten.zieljahr} zugeordnet`
    : `Zählt ${posten.zahlungsjahr}, im Jahr der Zahlung`

  return (
    <Row>
      <RowTitle
        title={
          <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: posten.buchungId }}>
            {titel || posten.belegnummer}
          </Link>
        }
        sub={
          <>
            {posten.seite} {posten.belegnummer} · Leistung {formatDate(posten.leistungsdatum)} · bezahlt {formatDate(posten.zahlungsdatum)} ·{' '}
            <span className={hier ? 'font-semibold text-ink' : undefined}>{stand}</span>
            {hier ? null : ` – in ${jahr} nicht enthalten`}
          </>
        }
      />
      <span className="flex flex-wrap items-center justify-end gap-x-4 gap-y-2">
        <Amount value={posten.betrag} />
        {!posten.aenderbar ? (
          <span className="text-sm text-ink-muted">Jahr abgeschlossen</span>
        ) : posten.zugeordnet ? (
          <Button size="sm" onClick={() => aendern(null)} disabled={zuordnen.isPending}>
            Zurücknehmen
          </Button>
        ) : (
          <Button size="sm" onClick={() => aendern(posten.zieljahr)} disabled={zuordnen.isPending}>
            Dem Jahr {posten.zieljahr} zuordnen
          </Button>
        )}
      </span>
      {fehler ? (
        <Notice kind="error" className="w-full">
          {fehler}
        </Notice>
      ) : null}
    </Row>
  )
}
