import { useIsFetching, useQuery } from '@tanstack/react-query'
import { Link, useLocation } from '@tanstack/react-router'
import { useEffect, useRef, useState } from 'react'
import { jahreswechselOffenQuery, useSetEaJahr, type BuchungView } from '../api/buchungen.ts'
import type { EinnahmenAusgabenRechnung, JahreswechselPosten } from '../api/einnahmenAusgaben.ts'
import { errorText } from '../api/queries.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { JahreswechselAktionen } from '../prototype/buchung/Zaehlt.tsx'
import { bruttoVon } from '../prototype/buchung/zahlungRegeln.ts'
import { Button } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatDate } from '../ui/format.ts'
import { Amount, Row, RowList, RowTitle, Section } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { jahreswechselAnker } from './texte.ts'


/**
 * Payments within 15 days of a turn of the year for a Leistung of the other year, their Kategorien marked regelmäßig
 * wiederkehrend. The year of payment counts, as the family always did; each may be assigned to the year it belongs to
 * on purpose, one at a time, and the assignment taken back. Shown on the statements of both years concerned.
 *
 * First those nobody decided about yet (`jahreswechselOffenQuery`, the server's list), each with both decisions – assign it,
 * or keep it in the year of payment „bewusst so“ – and the way to its Buchung; then the others as the statement lists them.
 * Nothing when there is neither.
 */
export function Jahreswechsel({ rechnung }: { rechnung: EinnahmenAusgabenRechnung }) {
  const mandantId = useMandantId()
  const offen = useQuery(jahreswechselOffenQuery(mandantId, rechnung.jahr))
  const unentschieden = offen.data?.buchungen.filter((buchung) => buchung.zaehlt?.jahreswechsel) ?? []
  const offeneIds = new Set(unentschieden.map((buchung) => buchung.id))
  const uebrige = rechnung.jahreswechsel.filter((posten) => !offeneIds.has(posten.buchungId))
  const bereit = rechnung.jahreswechsel.length > 0 || !offen.isPending
  useZumAnker(bereit && (unentschieden.length > 0 || uebrige.length > 0))

  if (unentschieden.length === 0 && uebrige.length === 0) return null
  return (
    <div id={jahreswechselAnker} tabIndex={-1} className="scroll-mt-20 outline-none">
      <Section
        title="Zahlungen um den Jahreswechsel"
        lead={`Gezählt wird im Jahr der Zahlung. Regelmäßig wiederkehrende Zahlungen, die bis zu 15 Tage vor oder nach dem Jahreswechsel fließen und zum anderen Jahr gehören, lassen sich hier bewusst jenem Jahr zuordnen (§ 19 EStG).`}
      >
        {unentschieden.length > 0 ? (
          <>
            <h3 className="mb-2 text-base font-semibold">Noch nicht entschieden</h3>
            <RowList>
              {unentschieden.map((buchung) => (
                <Unentschieden key={buchung.id} buchung={buchung} />
              ))}
            </RowList>
          </>
        ) : null}
        {uebrige.length > 0 ? (
          <>
            {unentschieden.length > 0 ? <h3 className="mt-6 mb-2 text-base font-semibold">Schon entschieden oder nicht mehr änderbar</h3> : null}
            <RowList>
              {uebrige.map((posten) => (
                <Zeile key={posten.buchungId} posten={posten} jahr={rechnung.jahr} />
              ))}
            </RowList>
          </>
        ) : null}
      </Section>
    </div>
  )
}

/** Arriving with #jahreswechsel (from „Was ist zu tun?“): once the section is there, to it, with the focus on it. */
function useZumAnker(da: boolean) {
  const hash = useLocation({ select: (location) => location.hash })
  const erledigt = useRef(false)
  // Wait until the rest of the page has loaded, or what loads above would push the section down again.
  const laedt = useIsFetching() > 0
  useEffect(() => {
    if (!da || laedt || hash !== jahreswechselAnker || erledigt.current) return
    const ziel = document.getElementById(jahreswechselAnker)
    if (!ziel) return
    erledigt.current = true
    ziel.focus({ preventScroll: true })
    ziel.scrollIntoView({ block: 'start' })
  }, [da, laedt, hash])
}

/** A payment nobody decided about: partner, Belegnummer, payment day, amount, the two years and both decisions. */
function Unentschieden({ buchung }: { buchung: BuchungView }) {
  const mandantId = useMandantId()
  const jahreswechsel = buchung.zaehlt?.jahreswechsel
  if (!jahreswechsel) return null
  const { zahlungsjahr, zieljahr } = jahreswechsel
  return (
    <Row>
      <RowTitle
        title={
          <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: buchung.id }}>
            {buchung.partnerName || buchung.belegnummer}
          </Link>
        }
        sub={
          <>
            {buchung.art} {buchung.belegnummer}
            {buchung.zahlungsdatum ? ` · bezahlt ${formatDate(buchung.zahlungsdatum)}` : null} · zählt {zahlungsjahr}, lässt sich {zieljahr} zuordnen
          </>
        }
      />
      <span className="flex flex-wrap items-center justify-end gap-x-4 gap-y-2">
        <Amount value={bruttoVon(buchung)} />
      </span>
      <div className="w-full">
        {/* Decided, the row moves to the other list: the focus waits at the section. */}
        <JahreswechselAktionen
          mandantId={mandantId}
          buchung={buchung}
          jahreswechsel={jahreswechsel}
          size="sm"
          fokusSonst={() => document.getElementById(jahreswechselAnker)}
        />
      </div>
    </Row>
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
        onSuccess: (geaendert) =>
          toast({
            text: neu === null ? `„${posten.belegnummer}“ zählt wieder im Jahr der Zahlung (${posten.zahlungsjahr}).` : `„${posten.belegnummer}“ zählt jetzt im Jahr ${neu}.`,
            undo: () => zuordnen.mutate({ id: posten.buchungId, jahr: neu === null ? posten.zieljahr : null, version: geaendert.version }),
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
