import { Link } from '@tanstack/react-router'
import { ExternalLink } from 'lucide-react'
import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import type { BuchungKurzform, GeschaeftsfallTreffer } from '../../api/buchungen.ts'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { cx } from '../../ui/cx.ts'
import { Dialog } from '../../ui/Dialog.tsx'
import { Badge, Notice } from '../../ui/Feedback.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { toCents } from '../calc.ts'
import { buchungHerkunft } from './herkunftTexte.ts'

// The stop before a second Buchung of the same business case (docs/DOPPELTE.md): the server refused to book because a
// likely counterpart exists. Here the person decides – „Gehört zusammen“, the recommended way, never creates the second
// Buchung; „Ist etwas anderes – trotzdem buchen“ repeats the request with `trotzdemSpeichern`.

/** What is being entered, as the decision shows it beside each counterpart. */
export interface NeuEingegeben {
  partnerName: string
  belegnummer: string
  belegdatum: string
  /** As on the Beleg, with the sign of the Buchung; null while not known. */
  brutto: number | null
  zahlungsdatum: string | null
  hatBeleg: boolean
  hatBankzeile: boolean
  /** Where it comes from, in few words: „aus Beleg“, „aus Bankzeile“, „von Hand“. */
  herkunft: string
}

/** What „Gehört zusammen“ does where the person is. Always with existing calls; never a second Buchung. */
export interface Zusammenlegen {
  /** The words of the button; „Gehört zusammen“ unless the step needs other ones. */
  label?: string
  /** One or two sentences what happens with the counterpart chosen; may hold a choice such as the day of payment. */
  satz: (treffer: GeschaeftsfallTreffer, neu: NeuEingegeben) => ReactNode
  /** Does it. Rejects with the server's refusal, which the decision shows; on success the page moves on by itself. */
  ausfuehren: (treffer: GeschaeftsfallTreffer, neu: NeuEingegeben) => Promise<void>
}

/** „Gehört zusammen“ where nothing can be carried over: nothing is saved, the existing Buchung opens. */
export function zurBestehendenBuchung(oeffnen: (buchungId: string) => Promise<void>): Zusammenlegen {
  return {
    label: 'Gehört zusammen – zur bestehenden Buchung',
    satz: () => 'Es wird nichts gespeichert; die bestehende Buchung öffnet sich hier. Fehlt ihr etwas, lässt es sich dort ergänzen.',
    ausfuehren: (treffer) => oeffnen(treffer.buchung.id),
  }
}

/** Whether the existing Buchung differs from what was entered in its total; then the sentence says which amount stays. */
export function betragWeichtAb(treffer: GeschaeftsfallTreffer, neu: NeuEingegeben): boolean {
  return neu.brutto !== null && toCents(neu.brutto) !== toCents(treffer.buchung.brutto)
}

/** The sentence that the amount typed is discarded, when it differs from the existing Buchung. */
export function betragSatz(treffer: GeschaeftsfallTreffer, neu: NeuEingegeben): string {
  return betragWeichtAb(treffer, neu) && neu.brutto !== null
    ? ` Der Betrag im Formular (${formatEuro(neu.brutto)}) weicht ab; es bleibt der der Buchung (${formatEuro(treffer.buchung.brutto)}).`
    : ''
}

/** „Beleg schon gebucht“ when the same Belegnummer stopped it, else „Wahrscheinlich schon gebucht“ – as the server titles it. */
/**
 * Back from the decision without one, the focus goes to `ziel` (the way back into it) when nothing holds it: the button
 * the dialog was opened from is usually the one saving had disabled. Runs after the dialog is gone, so its focus trap
 * cannot take the focus back.
 */
export function useFokusNachEntscheidung(offen: boolean, ziel: () => HTMLElement | null | undefined) {
  const warOffen = useRef(offen)
  useEffect(() => {
    const unbesetzt = document.activeElement === null || document.activeElement === document.body
    if (warOffen.current && !offen && unbesetzt) ziel()?.focus()
    warOffen.current = offen
  })
}

export function stopTitel(error: unknown): string {
  return error instanceof ApiError && error.title ? error.title : 'Wahrscheinlich schon gebucht'
}

/**
 * The decision after the stop, in a dialog that takes the focus: what is being entered beside each counterpart (best first;
 * with several the person picks one, the first is preselected), the server's reasons, a link to open each in a new tab, and
 * the two ways out with words that say what happens. Escape or „Zurück“ closes it and changes nothing.
 */
export function SchonGebucht({
  mandantId,
  titel = 'Wahrscheinlich schon gebucht',
  satz,
  neu,
  treffer,
  zusammen,
  zurueckLabel = 'Zurück zum Formular',
  onTrotzdem,
  onClose,
}: {
  mandantId: string
  titel?: string
  /** The server's sentence; shown only when it names no counterpart. */
  satz?: string
  neu: NeuEingegeben
  treffer: readonly GeschaeftsfallTreffer[]
  zusammen: Zusammenlegen
  zurueckLabel?: string
  /** „Ist etwas anderes – trotzdem buchen“: the same request once more with `trotzdemSpeichern`; the page shows what follows. */
  onTrotzdem: () => void
  onClose: () => void
}) {
  const id = useId()
  const [gewaehltId, setGewaehltId] = useState(treffer[0]?.buchung.id)
  const [laeuft, setLaeuft] = useState(false)
  const [fehler, setFehler] = useState<string | null>(null)
  const gewaehlt = treffer.find((eintrag) => eintrag.buchung.id === gewaehltId) ?? treffer[0]
  const mehrere = treffer.length > 1

  async function zusammenlegen() {
    if (!gewaehlt || laeuft) return
    setFehler(null)
    setLaeuft(true)
    try {
      await zusammen.ausfuehren(gewaehlt, neu)
    } catch (error) {
      setFehler(errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.'))
    } finally {
      setLaeuft(false)
    }
  }

  return (
    <Dialog
      title={titel}
      description={
        treffer.length > 0
          ? 'Diesen Geschäftsfall gibt es wahrscheinlich schon. Zweimal gebucht, zählt er doppelt.'
          : (satz ?? 'Diesen Geschäftsfall gibt es wahrscheinlich schon. Zweimal gebucht, zählt er doppelt.')
      }
      size="lg"
      onClose={onClose}
    >
      <div className="grid gap-6">
        <section aria-labelledby={`${id}-neu`} className="grid gap-2">
          <h3 id={`${id}-neu`} className="text-sm font-semibold text-ink-muted">
            Wird gerade eingegeben
          </h3>
          <div className="rounded-card border border-line bg-sunken p-4">
            <Seite
              partnerName={neu.partnerName}
              belegnummer={neu.belegnummer}
              belegdatum={neu.belegdatum}
              brutto={neu.brutto}
              herkunft={neu.herkunft}
              hatBeleg={neu.hatBeleg}
              hatBankzeile={neu.hatBankzeile}
              zahlungsdatum={neu.zahlungsdatum}
            />
          </div>
        </section>

        {treffer.length > 0 ? (
          <fieldset className="grid gap-2">
            <legend className="mb-2 text-sm font-semibold text-ink-muted">
              {mehrere ? `Schon gebucht – ${treffer.length} passen; welche gehört dazu?` : 'Schon gebucht'}
            </legend>
            <ul className="grid gap-2">
              {treffer.map((eintrag) => (
                <li key={eintrag.buchung.id}>
                  <Gegenstueck
                    mandantId={mandantId}
                    treffer={eintrag}
                    name={`${id}-wahl`}
                    waehlbar={mehrere}
                    gewaehlt={eintrag.buchung.id === gewaehlt?.buchung.id}
                    onWaehlen={() => {
                      setGewaehltId(eintrag.buchung.id)
                      setFehler(null)
                    }}
                  />
                </li>
              ))}
            </ul>
          </fieldset>
        ) : null}

        <div className="grid gap-5 border-t border-line pt-5">
          {gewaehlt ? (
            <div className="grid gap-1.5">
              <Button variant="primary" autoFocus disabled={laeuft} onClick={() => void zusammenlegen()} className="max-sm:w-full sm:justify-self-start">
                {laeuft ? 'Einen Moment …' : (zusammen.label ?? 'Gehört zusammen')}
              </Button>
              <div className="grid max-w-prose gap-3 text-sm text-ink-muted">{zusammen.satz(gewaehlt, neu)}</div>
            </div>
          ) : null}
          {fehler ? <Notice kind="error">{fehler}</Notice> : null}
          <div className="grid gap-1.5">
            <Button autoFocus={!gewaehlt} disabled={laeuft} onClick={onTrotzdem} className="max-sm:w-full sm:justify-self-start">
              Ist etwas anderes – trotzdem buchen
            </Button>
            <p className="max-w-prose text-sm text-ink-muted">
              Bucht die Eingabe als eigenen Geschäftsfall. Nur wählen, wenn es wirklich ein zweiter ist – etwa dieselbe Gebühr eines anderen Monats.
            </p>
          </div>
          <p>
            <TextButton onClick={onClose} disabled={laeuft}>
              {zurueckLabel}
            </TextButton>
          </p>
        </div>
      </div>
    </Dialog>
  )
}

/** One existing Buchung the rule took for the same business case: how sure and why, and the way to look at it. */
function Gegenstueck({
  mandantId,
  treffer,
  name,
  waehlbar,
  gewaehlt,
  onWaehlen,
}: {
  mandantId: string
  treffer: GeschaeftsfallTreffer
  name: string
  waehlbar: boolean
  gewaehlt: boolean
  onWaehlen: () => void
}) {
  const inputId = useId()
  const buchung = treffer.buchung
  const inhalt = <Kurzform buchung={buchung} treffer={treffer} />
  return (
    <div className={cx('grid gap-2 rounded-card border p-4', waehlbar && gewaehlt ? 'border-accent bg-accent-soft' : 'border-line bg-surface')}>
      {waehlbar ? (
        <label htmlFor={inputId} className="grid cursor-pointer grid-cols-[auto_minmax(0,1fr)] items-start gap-3">
          <input id={inputId} type="radio" name={name} checked={gewaehlt} onChange={onWaehlen} className="mt-1 size-5 accent-accent" />
          {inhalt}
        </label>
      ) : (
        inhalt
      )}
      <p className={cx(waehlbar && 'pl-8')}>
        <Link
          to="/m/$mandantId/buchungen/$buchungId"
          params={{ mandantId, buchungId: buchung.id }}
          target="_blank"
          rel="noopener"
          className="inline-flex min-h-11 items-center gap-1.5 sm:min-h-0"
        >
          Buchung {buchung.belegnummer} ansehen
          <ExternalLink aria-hidden="true" className="size-4" />
          <span className="sr-only">(öffnet in neuem Tab)</span>
        </Link>
      </p>
    </div>
  )
}

function Kurzform({ buchung, treffer }: { buchung: BuchungKurzform; treffer: GeschaeftsfallTreffer }) {
  return (
    <span className="grid gap-1.5">
      <Seite
        partnerName={buchung.partnerName}
        belegnummer={buchung.belegnummer}
        belegdatum={buchung.belegdatum}
        brutto={buchung.brutto}
        herkunft={buchung.rechnung ? `aus Rechnung ${buchung.rechnung.nummer ?? ''}`.trim() : buchungHerkunft[buchung.herkunft].kurz}
        hatBeleg={buchung.hatBeleg}
        hatBankzeile={buchung.hatBankzeile}
        zahlungsdatum={buchung.zahlungsdatum}
        vorschlag={buchung.status === 'Vorschlag'}
      />
      <span className="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm">
        <Badge tone={treffer.staerke === 'Sicher' ? 'warning' : 'neutral'}>{treffer.staerke === 'Sicher' ? 'sicher derselbe' : 'wahrscheinlich derselbe'}</Badge>
        {treffer.gruende.length > 0 ? <span className="[overflow-wrap:anywhere]">{treffer.gruende.map((grund) => grund.text).join(', ')}</span> : null}
      </span>
    </span>
  )
}

/** One side of the comparison in two lines: partner, number and amount; date, origin, Beleg and payment. */
function Seite({
  partnerName,
  belegnummer,
  belegdatum,
  brutto,
  herkunft,
  hatBeleg,
  hatBankzeile,
  zahlungsdatum,
  vorschlag = false,
}: {
  partnerName: string
  belegnummer: string
  belegdatum: string
  brutto: number | null
  herkunft: string
  hatBeleg: boolean
  hatBankzeile: boolean
  zahlungsdatum: string | null
  vorschlag?: boolean
}) {
  const teile = [
    /^\d{4}-\d{2}-\d{2}$/.test(belegdatum) ? `vom ${formatDate(belegdatum)}` : null,
    vorschlag ? `Vorschlag, ${herkunft}` : herkunft,
    hatBeleg ? 'hat Beleg' : 'kein Beleg',
    hatBankzeile ? 'Bankzeile' : zahlungsdatum ? `bezahlt am ${formatDate(zahlungsdatum)}, keine Bankzeile` : 'unbezahlt',
  ].filter((teil): teil is string => Boolean(teil))
  return (
    <span className="grid gap-0.5">
      <span className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
        <span className="min-w-0 font-semibold [overflow-wrap:anywhere]">
          {partnerName || 'ohne Partner'} · {belegnummer || 'ohne Belegnummer'}
        </span>
        {brutto !== null ? <Amount value={brutto} className="font-semibold" /> : null}
      </span>
      <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{teile.join(' · ')}</span>
    </span>
  )
}
