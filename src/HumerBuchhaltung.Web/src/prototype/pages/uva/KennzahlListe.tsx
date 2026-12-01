import { Check, ChevronRight, Copy } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { CheckField } from '../../../ui/Field.tsx'
import { Progress } from '../../../ui/Figures.tsx'
import { Kbd, keyShortcuts, useHotkey } from '../../../ui/Keyboard.tsx'
import { formatCount, formatEuro } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import type { UvaKennzahl } from '../../../api/uva.ts'
import { eintragKey, fuerFinanzOnline, inZwischenablage, zumEintragen } from './uva.ts'

export interface Abhaken {
  /** `eintragKey` of every figure ticked as typed. */
  eingetragen: ReadonlySet<string>
  onChange: (eingetragen: Set<string>) => void
  /** Called when the last figure was ticked: the focus goes on from there. */
  onFertig: () => void
}

const copyKey = 'k'
const tickKey = 'e'

/**
 * The figures of the form in FinanzOnline order, to be typed off one after the other. Each
 * amount opens its items; each can be copied in the format FinanzOnline takes. With `abhaken`
 * (an open period) every figure can be ticked once typed, the next one is marked, and the
 * focus moves on to it: K copies and E ticks the next figure.
 */
/** Which sum of a figure opens: the amount, or for 022 and 029 the tax beside it. */
export type KennzahlTeil = 'betrag' | 'steuer'

export function KennzahlListe({
  kennzahlen,
  abhaken,
  onOpen,
}: {
  kennzahlen: readonly UvaKennzahl[]
  abhaken?: Abhaken
  onOpen: (kennzahl: UvaKennzahl, teil: KennzahlTeil) => void
}) {
  const toast = useToast()
  const copyButtons = useRef(new Map<string, HTMLButtonElement>())
  const [kopiert, setKopiert] = useState<string | null>(null)
  const [meldung, setMeldung] = useState('')

  useEffect(() => {
    if (kopiert === null) return
    const timer = setTimeout(() => setKopiert(null), 2500)
    return () => clearTimeout(timer)
  }, [kopiert])

  const zuTippen = kennzahlen.filter(zumEintragen)
  const getippt = (kennzahl: UvaKennzahl) => abhaken?.eingetragen.has(eintragKey(kennzahl)) ?? false
  const naechste = abhaken ? zuTippen.find((kennzahl) => !getippt(kennzahl)) : undefined
  const erledigt = zuTippen.filter(getippt).length

  async function kopieren(id: string, betrag: number, was: string) {
    const text = fuerFinanzOnline(betrag)
    if (await inZwischenablage(text)) {
      setKopiert(id)
      setMeldung(`${was} kopiert: ${text}`)
    } else {
      toast({ text: 'Kopieren hat nicht geklappt. Bitte den Betrag abtippen.' })
    }
  }

  function setGetippt(kennzahl: UvaKennzahl, checked: boolean) {
    if (!abhaken) return
    const next = new Set(abhaken.eingetragen)
    if (checked) next.add(eintragKey(kennzahl))
    else next.delete(eintragKey(kennzahl))
    abhaken.onChange(next)
    if (!checked) return
    // On to the next figure still to type, so that the place is never lost.
    const offen = (entry: UvaKennzahl) => !next.has(eintragKey(entry))
    const folgende = zuTippen.slice(zuTippen.indexOf(kennzahl) + 1).find(offen) ?? zuTippen.find(offen)
    if (folgende) copyButtons.current.get(folgende.nummer)?.focus()
    else abhaken.onFertig()
  }

  useHotkey(
    copyKey,
    () => {
      if (!naechste) return
      copyButtons.current.get(naechste.nummer)?.focus()
      void kopieren(naechste.nummer, naechste.betrag, `Kennzahl ${naechste.nummer}`)
    },
    { enabled: naechste !== undefined },
  )
  useHotkey(tickKey, () => naechste && setGetippt(naechste, true), { enabled: naechste !== undefined })

  return (
    <div className="grid gap-4">
      {abhaken && zuTippen.length > 0 ? (
        <Progress
          label="In FinanzOnline eingetragen"
          value={erledigt}
          max={zuTippen.length}
          valueText={erledigt === zuTippen.length ? `Alle ${zuTippen.length} eingetragen` : `${erledigt} von ${zuTippen.length}`}
        />
      ) : null}

      <ol className="grid gap-3">
        {kennzahlen.map((kennzahl) =>
          zumEintragen(kennzahl) ? (
            <KennzahlZeile
              key={kennzahl.nummer}
              kennzahl={kennzahl}
              naechste={kennzahl === naechste}
              abhakbar={abhaken !== undefined}
              getippt={getippt(kennzahl)}
              kopiert={kopiert}
              copyRef={(element) => {
                if (element) copyButtons.current.set(kennzahl.nummer, element)
                else copyButtons.current.delete(kennzahl.nummer)
              }}
              onOpen={() => onOpen(kennzahl, 'betrag')}
              onSteuerOpen={() => onOpen(kennzahl, 'steuer')}
              onKopieren={(id, betrag, was) => void kopieren(id, betrag, was)}
              onGetippt={(checked) => setGetippt(kennzahl, checked)}
            />
          ) : (
            <LeereZeile key={kennzahl.nummer} kennzahl={kennzahl} onOpen={() => onOpen(kennzahl, 'betrag')} />
          ),
        )}
      </ol>

      <p className="sr-only" aria-live="polite">
        {meldung}
      </p>
    </div>
  )
}

function KennzahlNummer({ nummer, leise }: { nummer: string; leise?: boolean }) {
  return (
    <span className="flex items-baseline gap-1.5 sm:grid sm:gap-0">
      <span className="text-xs font-semibold tracking-wide text-ink-muted" aria-hidden="true">
        KZ
      </span>
      <span className="sr-only">Kennzahl </span>
      <span className={cx('font-semibold tracking-tight tabular-nums', leise ? 'text-lg text-ink-muted' : 'text-2xl')}>{nummer}</span>
    </span>
  )
}

function KennzahlZeile({
  kennzahl,
  naechste,
  abhakbar,
  getippt,
  kopiert,
  copyRef,
  onOpen,
  onSteuerOpen,
  onKopieren,
  onGetippt,
}: {
  kennzahl: UvaKennzahl
  naechste: boolean
  abhakbar: boolean
  getippt: boolean
  kopiert: string | null
  copyRef: (element: HTMLButtonElement | null) => void
  onOpen: () => void
  onSteuerOpen: () => void
  onKopieren: (id: string, betrag: number, was: string) => void
  onGetippt: (checked: boolean) => void
}) {
  const { nummer, label, erklaerung, betrag, steuer, posten } = kennzahl
  const steuerId = `${nummer}-steuer`
  const mitSteuer = steuer !== null && steuer !== 0

  return (
    <li
      aria-current={naechste ? 'step' : undefined}
      className={cx(
        'rounded-card border transition-colors',
        naechste ? 'border-accent bg-surface shadow-[inset_3px_0_0_var(--color-accent)]' : getippt ? 'border-line bg-sunken' : 'border-line bg-surface',
      )}
    >
      <div className="grid gap-x-5 gap-y-3 px-4 pt-4 pb-3 sm:grid-cols-[3rem_minmax(0,1fr)_auto] sm:px-5">
        <KennzahlNummer nummer={nummer} />
        <div className="min-w-0">
          <h3 className="[overflow-wrap:anywhere]">{label}</h3>
          <p className="mt-0.5 text-sm text-ink-muted">{erklaerung}</p>
          {naechste ? <p className="mt-2 text-sm font-semibold text-accent">Als Nächstes eintragen</p> : null}
          {getippt ? (
            <p className="mt-2 flex items-center gap-1 text-sm font-semibold text-ink-muted">
              <Check aria-hidden="true" className="size-4" /> Eingetragen
            </p>
          ) : null}
        </div>
        <div className="grid content-start justify-items-end gap-1 text-right">
          <button
            type="button"
            onClick={onOpen}
            className="group -mx-2 grid justify-items-end rounded-control px-2 py-1 hover:bg-sunken"
          >
            <Amount value={betrag} emphasis className={getippt ? 'text-ink-muted' : undefined} />
            <span className="flex items-center gap-0.5 text-sm text-ink-muted group-hover:text-ink">
              aus {formatCount(posten.length, 'Posten', 'Posten')}
              <ChevronRight aria-hidden="true" className="size-4" />
            </span>
            <span className="sr-only">, Einzelposten anzeigen</span>
          </button>
          {(nummer === '095' || kennzahl.rolle === 'UmsatzsteuerBerichtigung' || kennzahl.rolle === 'VorsteuerBerichtigung') && betrag < 0 ? (
            <span className="text-sm font-semibold">Mit Minuszeichen eintragen</span>
          ) : null}
          {kennzahl.rechnerischBetrag != null ? <span className="text-sm text-ink-muted">rechnerisch {formatEuro(kennzahl.rechnerischBetrag)}</span> : null}
          {mitSteuer ? (
            <button type="button" onClick={onSteuerOpen} className="group -mx-2 flex items-center gap-1 rounded-control px-2 py-1 text-sm text-ink-muted hover:bg-sunken">
              Steuer daneben <Amount value={steuer ?? 0} className="text-base font-semibold text-ink" />
              <ChevronRight aria-hidden="true" className="size-4 group-hover:text-ink" />
              <span className="sr-only">, Einzelposten der Steuer anzeigen</span>
            </button>
          ) : null}
        </div>
      </div>

      <div className="flex flex-wrap items-center justify-end gap-x-5 gap-y-2 border-t border-line px-4 py-2.5 sm:px-5">
        <Button
          ref={copyRef}
          size="sm"
          onClick={() => onKopieren(nummer, betrag, `Kennzahl ${nummer}`)}
          aria-keyshortcuts={naechste ? keyShortcuts(copyKey) : undefined}
        >
          {kopiert === nummer ? <Check aria-hidden="true" className="size-4" /> : <Copy aria-hidden="true" className="size-4" />}
          {kopiert === nummer ? 'Kopiert' : 'Betrag kopieren'}
          <span className="sr-only"> – Kennzahl {nummer}</span>
          {naechste ? <Kbd combo={copyKey} /> : null}
        </Button>
        {mitSteuer ? (
          <TextButton onClick={() => onKopieren(steuerId, steuer ?? 0, `Steuer zu Kennzahl ${nummer}`)} className="text-sm">
            {kopiert === steuerId ? 'Steuer kopiert' : 'Steuer kopieren'}
            <span className="sr-only"> – Kennzahl {nummer}</span>
          </TextButton>
        ) : null}
        {abhakbar ? (
          <CheckField
            checked={getippt}
            onChange={(event) => onGetippt(event.target.checked)}
            aria-keyshortcuts={naechste ? keyShortcuts(tickKey) : undefined}
            label={
              <span className="inline-flex items-center gap-2">
                Eingetragen
                <span className="sr-only"> – Kennzahl {nummer}</span>
                {naechste ? <Kbd combo={tickKey} className="text-ink-muted" /> : null}
              </span>
            }
          />
        ) : null}
      </div>
    </li>
  )
}

/** A field that stays empty on the form; listed so that the order matches FinanzOnline line by line. */
function LeereZeile({ kennzahl, onOpen }: { kennzahl: UvaKennzahl; onOpen: () => void }) {
  return (
    <li className="grid gap-x-5 gap-y-1 rounded-card border border-dashed border-line-strong px-4 py-3 sm:grid-cols-[3rem_minmax(0,1fr)_auto] sm:items-center sm:px-5">
      <KennzahlNummer nummer={kennzahl.nummer} leise />
      <div className="min-w-0">
        <p className="text-ink-muted [overflow-wrap:anywhere]">{kennzahl.label}</p>
        <p className="text-sm text-ink-muted">{kennzahl.erklaerung}</p>
      </div>
      <div className="grid justify-items-end gap-0.5 text-right">
        <span className="font-semibold text-ink-muted">Feld leer lassen</span>
        {/* Negative in the period: reported as zero (Ausfüllhilfe U 30a); the items stay to be seen. */}
        {kennzahl.rechnerischBetrag != null ? (
          <TextButton onClick={onOpen} className="text-sm">
            rechnerisch {formatEuro(kennzahl.rechnerischBetrag)}
            <span className="sr-only"> – Kennzahl {kennzahl.nummer}, Einzelposten anzeigen</span>
          </TextButton>
        ) : /* A Storno and its original in the same period add up to zero; their items can still be seen. */ kennzahl.posten.length > 0 ? (
          <TextButton onClick={onOpen} className="text-sm">
            {formatCount(kennzahl.posten.length, 'Posten ergibt', 'Posten ergeben')} zusammen 0
            <span className="sr-only"> – Kennzahl {kennzahl.nummer}</span>
          </TextButton>
        ) : null}
      </div>
    </li>
  )
}
