import { Link } from '@tanstack/react-router'
import { ScanText } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import type { Beleg } from '../../../api/belege.ts'
import type { BelegErkennung, BelegerkennungStatus } from '../../../api/belegerkennung.ts'
import { errorText } from '../../../api/queries.ts'
import { Button, buttonLook, TextButton } from '../../../ui/Button.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { formatDateTime } from '../../../ui/format.ts'
import { SicherheitBadge } from '../../components/StatusBadge.tsx'
import type { BuchungFeld, FeldSicherheit } from '../../buchung/werte.ts'
import type { BuchungEingabe, SteuerschluesselKey } from '../../model.ts'
import { startVon } from './stapel.ts'

// The Belegerkennung in the Belegprüfung: one calm action „Erkennen“ beside the Angaben (the
// primary action stays „Buchen“), what was read with how sure it is, what was not found, and the
// way on – into the Eingang when a Vorschlag was handed in, into the form here when not.

/** The form's start from a kept result: what is known, the rest as a new Beleg starts. Positions only with amounts. */
export function eingabeAusErkennung(ergebnis: BelegErkennung, beleg: Pick<Beleg, 'herkunft' | 'eingegangenAm'>): BuchungEingabe {
  const start = startVon(beleg)
  const buchung = ergebnis.buchung
  return {
    ...start,
    art: buchung.art ?? start.art,
    partnerId: buchung.geschaeftspartnerId ?? '',
    belegnummer: buchung.belegnummer ?? '',
    belegdatum: buchung.belegdatum ?? start.belegdatum,
    leistungsdatum: buchung.leistungsdatum ?? undefined,
    zahlungsdatum: buchung.zahlungsdatum ?? undefined,
    zahlungsweg: buchung.zahlungsweg ?? start.zahlungsweg,
    anlageId: buchung.technischeAnlageId ?? undefined,
    positionen: buchung.positionen.flatMap((position) =>
      position.brutto === null || position.umsatzsteuer === null
        ? []
        : [
            {
              bezeichnung: position.bezeichnung ?? '',
              kategorieId: position.kategorieId ?? '',
              steuerschluessel: (position.steuerschluessel ?? '') as SteuerschluesselKey,
              netto: position.netto ?? position.brutto - position.umsatzsteuer,
              ust: position.umsatzsteuer,
              brutto: position.brutto,
            },
          ],
    ),
  }
}

/** The marks of the form: the fields named as the form names them; sure ones show no mark there. */
export function sicherheitAusErkennung(ergebnis: BelegErkennung): FeldSicherheit {
  return Object.fromEntries(ergebnis.felder.map((feld) => [feld.feld as BuchungFeld, feld.sicherheit]))
}

/**
 * The sentence above the form and the action „Erkennen“: off when not set up, busy while it reads
 * (it takes seconds), the refusal in words when it failed, and „Neu erkennen“ once there is a result –
 * which asks first, because reading again is charged again and replaces the kept result.
 */
export function ErkennungLeiste({
  status,
  ergebnis,
  laeuft,
  fehler,
  schonErkannt,
  gesperrt,
  onErkennen,
}: {
  status: BelegerkennungStatus | undefined
  ergebnis: BelegErkennung | null | undefined
  laeuft: boolean
  fehler: unknown
  /** The server refused because the Beleg was read already; reading again replaces that result. */
  schonErkannt: boolean
  gesperrt: boolean
  onErkennen: (ersetzen: boolean) => void
}) {
  const [nachfragen, setNachfragen] = useState(false)
  const knopf = useRef<HTMLButtonElement>(null)

  function nochEinmal(lesen: boolean) {
    setNachfragen(false)
    knopf.current?.focus()
    if (lesen) onErkennen(true)
  }

  if (!status?.verfuegbar) {
    return (
      <p className="rounded-card bg-sunken px-4 py-3 text-[0.9375rem]">
        {status === undefined
          ? 'Partner, Belegnummer, Datum und Betrag bitte vom Original übernehmen. Es zählt erst, was gebucht ist.'
          : 'Die Belegerkennung ist nicht eingerichtet: Partner, Belegnummer, Datum und Betrag bitte vom Original übernehmen. Es zählt erst, was gebucht ist.'}
      </p>
    )
  }

  return (
    <div className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-3 rounded-card bg-sunken px-4 py-3">
        <p className="min-w-0 flex-1 basis-60 text-[0.9375rem]" role="status">
          {laeuft
            ? 'Der Beleg wird gelesen – das dauert einige Sekunden.'
            : ergebnis
              ? `Erkannt am ${formatDateTime(ergebnis.erkanntAm)}. Die Angaben unten sind vorbereitet; bitte mit dem Original vergleichen.`
              : 'Die Angaben vom Original übernehmen – oder den Beleg lesen lassen. Gebucht wird erst, was eine Person bestätigt.'}
        </p>
        {/* One button for every state, so that the keyboard focus stays on it while it reads and after. */}
        <Button
          ref={knopf}
          size="sm"
          variant={ergebnis ? 'ghost' : 'secondary'}
          disabled={gesperrt}
          aria-disabled={laeuft}
          aria-busy={laeuft}
          aria-expanded={ergebnis ? nachfragen : undefined}
          onClick={() => {
            if (laeuft) return
            if (ergebnis) setNachfragen(true)
            else onErkennen(false)
          }}
        >
          <ScanText aria-hidden="true" className="size-4" />
          {laeuft ? 'Wird gelesen …' : ergebnis ? 'Neu erkennen' : 'Erkennen'}
        </Button>
      </div>
      {nachfragen && ergebnis ? (
        <Notice kind="warning">
          <span className="grid gap-2">
            <span>
              Der Beleg wurde am {formatDateTime(ergebnis.erkanntAm)} schon gelesen; das Ergebnis steht unten. Noch einmal lesen kostet wieder (Azure rechnet
              je Seite ab) und ersetzt es{ergebnis.vorschlagOffen ? ' samt dem Vorschlag im Eingang' : ''}.
            </span>
            <span className="flex flex-wrap gap-x-5 gap-y-2">
              <TextButton onClick={() => nochEinmal(true)}>Noch einmal lesen</TextButton>
              <TextButton onClick={() => nochEinmal(false)}>Abbrechen</TextButton>
            </span>
          </span>
        </Notice>
      ) : schonErkannt ? (
        <Notice kind="warning">
          {errorText(fehler)}{' '}
          <TextButton disabled={laeuft} onClick={() => onErkennen(true)}>
            Noch einmal lesen
          </TextButton>
        </Notice>
      ) : fehler ? (
        <Notice kind="error">{errorText(fehler)}</Notice>
      ) : null}
    </div>
  )
}

/** What was read, how sure, what was not found, the hints – and what is missing for a Vorschlag. */
export function ErkennungErgebnis({ ergebnis }: { ergebnis: BelegErkennung }) {
  const felder = ergebnis.felder.filter((feld) => feld.text)
  return (
    <section aria-label="Ergebnis der Belegerkennung" className="grid gap-4">
      {ergebnis.hinweise.length > 0 ? (
        <Notice kind="warning">
          <ul className="grid list-disc gap-1 pl-5">
            {ergebnis.hinweise.map((hinweis) => (
              <li key={hinweis}>{hinweis}</li>
            ))}
          </ul>
        </Notice>
      ) : null}

      <details className="group rounded-card border border-line px-4 py-3" open={ergebnis.vorschlagOffen}>
        <summary className="cursor-pointer text-[0.9375rem] font-medium">
          Erkannt: {felder.length} {felder.length === 1 ? 'Angabe' : 'Angaben'}
          {ergebnis.nichtGefunden.length > 0 ? `, nicht gefunden: ${ergebnis.nichtGefunden.length}` : ''}
        </summary>
        <dl className="mt-3 grid gap-3 text-[0.9375rem]">
          {felder.map((feld) => (
            <div key={feld.feld} className="grid min-w-0 gap-0.5">
              <dt className="text-sm text-ink-muted">{feld.label}</dt>
              <dd className="flex min-w-0 flex-wrap items-baseline gap-x-3 gap-y-1">
                <span className="min-w-0 [overflow-wrap:anywhere]">{feld.text}</span>
                <SicherheitBadge sicherheit={feld.sicherheit} />
              </dd>
            </div>
          ))}
        </dl>
        {ergebnis.nichtGefunden.length > 0 ? (
          <div className="mt-4 grid gap-1 text-[0.9375rem]">
            <h4 className="text-base">Nicht gefunden</h4>
            <ul className="grid list-disc gap-1 pl-5 text-ink-muted">
              {ergebnis.nichtGefunden.map((feld) => (
                <li key={feld.feld}>
                  {feld.label}
                  {feld.gelesen ? ` (gelesen: „${feld.gelesen}“)` : ''}
                </li>
              ))}
            </ul>
          </div>
        ) : null}
        <p className="mt-4 text-sm text-ink-muted">
          {ergebnis.quelle}
          {ergebnis.seiten ? `, ${ergebnis.seiten === 1 ? 'eine Seite' : `${ergebnis.seiten} Seiten`}` : ''}.
        </p>
      </details>

      {!ergebnis.vorschlagId && ergebnis.fehltFuerVorschlag.length > 0 ? (
        <p className="text-[0.9375rem] text-ink-muted">
          Für einen Vorschlag im Eingang fehlt: {ergebnis.fehltFuerVorschlag.join(', ')}. Bitte unten ergänzen und buchen.
        </p>
      ) : null}
    </section>
  )
}

/**
 * The Beleg went with a Vorschlag to the Eingang: confirmed or corrected there. Here only the way
 * there, the next Beleg, or – if it is better done here – taking the Vorschlag back.
 */
export function ImEingang({
  mandantId,
  ergebnis,
  beschaeftigt,
  onWeiter,
  onHierBearbeiten,
}: {
  mandantId: string
  ergebnis: BelegErkennung
  beschaeftigt: boolean
  onWeiter: () => void
  onHierBearbeiten: () => void
}) {
  // The action that led here is gone; the keyboard continues from this sentence.
  const anfang = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (document.activeElement === null || document.activeElement === document.body) anfang.current?.focus({ preventScroll: true })
  }, [])

  return (
    <div className="grid gap-4">
      <div ref={anfang} tabIndex={-1} className="grid outline-none">
        <Notice kind="success">Erkannt und als Vorschlag in den Eingang gelegt. Dort wird er geprüft und bestätigt; gebucht ist noch nichts.</Notice>
      </div>
      <ErkennungErgebnis ergebnis={ergebnis} />
      <div className="flex flex-wrap gap-3 max-sm:[&>*]:flex-1">
        <Link
          to="/m/$mandantId/eingang"
          params={{ mandantId }}
          search={{ vorgang: ergebnis.vorschlagId ?? undefined }}
          className={buttonLook({ variant: 'primary' })}
        >
          Im Eingang prüfen
        </Link>
        <Button disabled={beschaeftigt} onClick={onWeiter}>
          Nächster Beleg
        </Button>
      </div>
      <p className="text-sm text-ink-muted">
        Lieber hier bearbeiten?{' '}
        <TextButton disabled={beschaeftigt} onClick={onHierBearbeiten}>
          Vorschlag zurücknehmen und die Angaben hier übernehmen
        </TextButton>
      </p>
    </div>
  )
}
