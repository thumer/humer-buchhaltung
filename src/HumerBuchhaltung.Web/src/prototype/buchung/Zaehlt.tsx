import { useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useRef, useState } from 'react'
import { buchungenKeys, useSetEaJahr, type Zaehlauskunft } from '../../api/buchungen.ts'
import { einnahmenAusgabenKeys } from '../../api/einnahmenAusgaben.ts'
import { pruefungQuery, type Pruefhinweis } from '../../api/pruefung.ts'
import { errorText } from '../../api/queries.ts'
import { EntscheidenDialog } from '../../pruefung/EntscheidenDialog.tsx'
import { Button } from '../../ui/Button.tsx'
import { cx } from '../../ui/cx.ts'
import { Notice } from '../../ui/Feedback.tsx'
import { useToast } from '../../ui/Toast.tsx'

// Which day decides where a Buchung counts (docs/WELCHER-TAG-ZAEHLT.md), as the server says it in `Zaehlauskunft`. Nothing
// here works out a period or builds the sentence: the screens show the server's words and offer the person's decision at
// the turn of the year.

/** The words in front of the server's sentence, the same on every screen. */
export const zaehltLabel = 'Welcher Tag zählt'

/**
 * The server's sentence for an opened Buchung, calmly under its heading: which day decided, the UVA period, the year of the
 * Einnahmen-Ausgaben-Rechnung. Nothing when the server has none (a Privatperson: neither UVA nor Einnahmen-Ausgaben-Rechnung).
 */
export function ZaehltAngabe({ zaehlt, className }: { zaehlt: Zaehlauskunft | null | undefined; className?: string }) {
  if (!zaehlt?.satz) return null
  return (
    <dl className={cx('grid gap-0.5', className)}>
      <dt className="text-sm text-ink-muted">{zaehltLabel}</dt>
      <dd className="[overflow-wrap:anywhere]">{zaehlt.satz}</dd>
    </dl>
  )
}

/** The Buchung the decision is about, in the version that was read. */
export interface JahreswechselBuchung {
  id: string
  belegnummer: string
  version: number
}

type Jahreswechsel = NonNullable<Zaehlauskunft['jahreswechsel']>

/**
 * A payment within 15 days of the turn of the year that may count in the other year (§ 19 EStG): the server's sentence and
 * the decision. Undecided: assign it to the year it belongs to, or keep it in the year of payment „bewusst so“ – the same
 * decision the Prüfung records. Assigned: take the assignment back. Kept in the year of payment: assign it after all.
 * `aenderbar` false (a closed year) shows only the sentence.
 */
export function JahreswechselEntscheidung({
  mandantId,
  buchung,
  jahreswechsel,
  aenderbar,
  className,
}: {
  mandantId: string
  buchung: JahreswechselBuchung
  jahreswechsel: Jahreswechsel
  aenderbar: boolean
  className?: string
}) {
  return (
    <div className={cx('grid gap-3 rounded-control bg-sunken px-3.5 py-3 [overflow-wrap:anywhere]', className)}>
      <p>{jahreswechsel.satz}</p>
      {aenderbar ? <JahreswechselAktionen mandantId={mandantId} buchung={buchung} jahreswechsel={jahreswechsel} /> : null}
    </div>
  )
}

/**
 * The buttons of the decision at the turn of the year, for the opened Buchung and for the list of the undecided ones. Each
 * change says in a toast what happened and can be taken back there; whatever shows Buchungen or a statement reloads.
 */
export function JahreswechselAktionen({
  mandantId,
  buchung,
  jahreswechsel,
  size,
  fokusSonst,
}: {
  mandantId: string
  buchung: JahreswechselBuchung
  jahreswechsel: Jahreswechsel
  size?: 'sm'
  /** Where the focus goes when the decision took these buttons away (a list that moves the row elsewhere). */
  fokusSonst?: () => HTMLElement | null
}) {
  const zuordnen = useSetEaJahr(mandantId)
  const queryClient = useQueryClient()
  const toast = useToast()
  const aktionen = useRef<HTMLDivElement>(null)
  // A refusal; `zurPruefung`: the hint was not found, the Prüfung itself is the way on.
  const [fehler, setFehler] = useState<{ text: string; zurPruefung?: boolean } | null>(null)
  const [bewusst, setBewusst] = useState<Pruefhinweis | null>(null)
  const [suchtHinweis, setSuchtHinweis] = useState(false)
  const { zahlungsjahr, zieljahr, entscheidung } = jahreswechsel
  const beschaeftigt = zuordnen.isPending || suchtHinweis

  /**
   * After a change, once what shows it has reloaded: the button that was used may be gone, so the focus goes to the one that
   * took its place, or – when the row itself went elsewhere – where the page says.
   */
  function fokusZurAktion() {
    window.setTimeout(() => {
      if (document.activeElement && document.activeElement !== document.body && document.activeElement.isConnected) return
      const knopf = aktionen.current?.isConnected ? aktionen.current.querySelector<HTMLButtonElement>('button:not(:disabled)') : null
      if (knopf) knopf.focus()
      else fokusSonst?.()?.focus()
    }, 0)
  }

  // Awaited rather than through the callbacks of `mutate`: a list may move the row away while it reloads, and the toast
  // and the focus must come all the same. The call resolves once Buchungen and statements have reloaded.
  async function setze(jahr: number | null) {
    setFehler(null)
    try {
      const neu = await zuordnen.mutateAsync({ id: buchung.id, jahr, version: buchung.version })
      fokusZurAktion()
      toast({
        text:
          jahr === null
            ? `„${buchung.belegnummer}“ zählt wieder im Jahr der Zahlung (${zahlungsjahr}).`
            : `„${buchung.belegnummer}“ zählt jetzt in der Einnahmen-Ausgaben-Rechnung ${jahr}.`,
        undo: () =>
          zuordnen.mutate({ id: buchung.id, jahr: jahr === null ? zieljahr : null, version: neu.version }, { onError: (error) => toast({ text: errorText(error) }) }),
      })
    } catch (error) {
      setFehler({ text: errorText(error, 'Das hat nicht geklappt. Bitte die Seite neu laden.') })
    }
  }

  /**
   * „Im Jahr der Zahlung lassen“ is the Prüfung's decision „bewusst so“ about its hint „Jahreswechsel“ for this Buchung. The
   * hint and its key come from the Prüfung of the year of payment (asking for it records a run, as opening the Prüfung does);
   * the decision itself goes through the Prüfung's own dialog, with a reason.
   */
  async function imZahlungsjahrLassen() {
    setFehler(null)
    setSuchtHinweis(true)
    try {
      const pruefung = await queryClient.fetchQuery(pruefungQuery(mandantId, zahlungsjahr, undefined))
      const hinweis = pruefung.offen.find(
        (eintrag) => eintrag.regel === 'Jahreswechsel' && eintrag.verweise.some((verweis) => verweis.art === 'Buchung' && verweis.kennung === buchung.id),
      )
      if (hinweis) setBewusst(hinweis)
      else setFehler({ text: `In der Prüfung ${zahlungsjahr} steht dazu gerade kein Hinweis; dort lässt sich nachsehen, was sie sagt.`, zurPruefung: true })
    } catch (error) {
      setFehler({ text: errorText(error, 'Die Prüfung ließ sich gerade nicht laden. Bitte noch einmal versuchen.') })
    } finally {
      setSuchtHinweis(false)
    }
  }

  async function vermerkt() {
    setBewusst(null)
    toast({ text: `„${buchung.belegnummer}“ bleibt im Jahr der Zahlung (${zahlungsjahr}). Zurücknehmen lässt sich das in der Prüfung ${zahlungsjahr}.` })
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
      queryClient.invalidateQueries({ queryKey: einnahmenAusgabenKeys.all(mandantId) }),
    ])
    fokusZurAktion()
  }

  return (
    <div className="grid gap-2">
      <div ref={aktionen} className="flex flex-wrap gap-2 max-sm:[&>*]:flex-1">
        {entscheidung === 'Zugeordnet' ? (
          <Button size={size} onClick={() => void setze(null)} disabled={beschaeftigt}>
            Zuordnung zurücknehmen
          </Button>
        ) : (
          <Button size={size} onClick={() => void setze(zieljahr)} disabled={beschaeftigt}>
            {entscheidung === 'ImZahlungsjahr' ? `Doch dem Jahr ${zieljahr} zuordnen` : `Dem Jahr ${zieljahr} zuordnen`}
          </Button>
        )}
        {entscheidung === 'Offen' ? (
          <Button size={size} onClick={() => void imZahlungsjahrLassen()} disabled={beschaeftigt}>
            {suchtHinweis ? 'Einen Moment …' : `Im Jahr ${zahlungsjahr} lassen …`}
          </Button>
        ) : null}
      </div>
      {fehler ? (
        <Notice kind="error">
          {fehler.text}{' '}
          {fehler.zurPruefung ? (
            <Link to="/m/$mandantId/pruefung" params={{ mandantId }} search={{ jahr: zahlungsjahr }}>
              Zur Prüfung {zahlungsjahr}
            </Link>
          ) : null}
        </Notice>
      ) : null}
      {bewusst ? <EntscheidenDialog mandantId={mandantId} jahr={zahlungsjahr} zeitraum={undefined} hinweise={[bewusst]} onDone={() => void vermerkt()} onClose={() => setBewusst(null)} /> : null}
    </div>
  )
}
