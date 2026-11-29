import { Trash2 } from 'lucide-react'
import { useId, useRef, useState } from 'react'
import { Controller, useFormContext, useWatch } from 'react-hook-form'
import { TextButton } from '../../ui/Button.tsx'
import { cx } from '../../ui/cx.ts'
import { Notice } from '../../ui/Feedback.tsx'
import { MoneyField, PercentField, SelectField, TextField } from '../../ui/Field.tsx'
import { formatEuro, formatPercent } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { abziehbareVorsteuer } from '../calc.ts'
import type { PrototypStammdaten, Sicherheit, SteuerschluesselKey } from '../model.ts'
import { steuerschluesselVon } from '../regelwerk.ts'
import { mitMarke } from './Teile.tsx'
import { useFokusDanach } from './useFokusDanach.ts'
import { berechneteBetraege, betraegeVon, betrieblicherAnteil, kategorieVon, ustWeichtAb, type BuchungWerte, type FeldSicherheit } from './werte.ts'

type MarkierbaresFeld = 'bezeichnung' | 'kategorieId' | 'steuerschluessel' | 'betrag' | 'ust'

/**
 * One position: what it is (Bezeichnung, Kategorie), its tax key and its amounts. The amount is
 * typed as on the Beleg; the tax follows from the key until the tax printed on the Beleg is typed.
 */
export function PositionFelder({
  index,
  anzahl,
  stammdaten,
  sicherheit,
  bearbeitet,
  onBearbeitet,
  onEntfernen,
}: {
  index: number
  anzahl: number
  stammdaten: PrototypStammdaten
  sicherheit?: FeldSicherheit
  /** Marks of fields the person has changed since are not shown any more. */
  bearbeitet: ReadonlySet<string>
  onBearbeitet: (key: string) => void
  onEntfernen: (index: number) => void
}) {
  const { control, register, setValue, getFieldState, formState } = useFormContext<BuchungWerte>()
  const art = useWatch({ control, name: 'art' })
  const betragsart = useWatch({ control, name: 'betragsart' })
  const position = useWatch({ control, name: `positionen.${index}` })
  const id = useId()
  const fokusDanach = useFokusDanach()
  const privatKnopf = useRef<HTMLButtonElement>(null)
  const [privatOffen, setPrivatOffen] = useState(position.privatanteilProzent !== null)
  const [privatFokus, setPrivatFokus] = useState(false)

  const name = <F extends keyof BuchungWerte['positionen'][number]>(feld: F) => `positionen.${index}.${feld}` as const
  const fehler = (feld: MarkierbaresFeld | 'privatanteilProzent') => getFieldState(name(feld), formState).error?.message

  // Recognition marks belong to the position the form started with, not to its place in the list.
  const markeKey = (feld: MarkierbaresFeld) => `p${position.ursprung}.${feld}`
  const marke = (feld: MarkierbaresFeld): Sicherheit | undefined => {
    const ursprung = position.ursprung
    if (ursprung === null || !sicherheit || bearbeitet.has(markeKey(feld))) return undefined
    const at = (key: 'bezeichnung' | 'kategorieId' | 'steuerschluessel' | 'netto' | 'ust' | 'brutto') => sicherheit[`positionen.${ursprung}.${key}`]
    if (feld !== 'betrag') return at(feld)
    // Netto and Brutto are both read; the one amount field shows the weaker.
    const netto = at('netto')
    const brutto = at('brutto')
    return netto === 'Niedrig' || brutto === 'Niedrig' ? 'Niedrig' : (netto ?? brutto)
  }
  const bearbeite = (feld: MarkierbaresFeld) => {
    if (marke(feld)) onBearbeitet(markeKey(feld))
  }

  const kategorien = stammdaten.kategorien.filter((kategorie) => kategorie.art === art)
  const schluessel = stammdaten.steuerschluessel.filter((entry) => entry.art === art)
  const kategorie = kategorieVon(stammdaten.kategorien, position.kategorieId)
  const gewaehlterSchluessel = position.steuerschluessel === '' ? undefined : steuerschluesselVon(position.steuerschluessel)
  const ohneSteuer = gewaehlterSchluessel?.satzProzent === 0
  const berechnet = berechneteBetraege(position, betragsart)
  const betraege = betraegeVon(position, betragsart)
  const angezeigteUst = position.ustManuell ? position.ust : (berechnet?.ust ?? null)
  const abweichung = ustWeichtAb(position, betragsart)

  const erklaerungId = `${id}-erklaerung`
  const schluesselFeldId = `${id}-schluessel`
  const schluesselFehler = fehler('steuerschluessel')

  return (
    <fieldset className={cx('relative grid gap-4', index > 0 && 'border-t border-line pt-6')}>
      {/* Floated, so that the legend takes part in the grid like any other row. */}
      <legend className="float-left flex min-h-11 items-center pr-14 text-[0.9375rem] font-semibold text-ink-muted">
        Position {index + 1}
        {anzahl > 1 ? <span className="sr-only">&nbsp;von {anzahl}</span> : null}
      </legend>
      {anzahl > 1 ? (
        <button
          type="button"
          aria-label={`Position ${index + 1} entfernen`}
          title="Position entfernen"
          onClick={() => onEntfernen(index)}
          className={cx(
            'absolute right-0 grid size-11 place-items-center rounded-control text-ink-muted hover:bg-sunken hover:text-danger',
            index > 0 ? 'top-6' : 'top-0',
          )}
        >
          <Trash2 aria-hidden="true" className="size-5" />
        </button>
      ) : null}

      <div className="grid items-start gap-4 sm:grid-cols-2">
        <TextField
          label="Bezeichnung"
          placeholder={kategorie?.name ?? 'z. B. Speisen'}
          autoComplete="off"
          error={fehler('bezeichnung')}
          hint={mitMarke(marke('bezeichnung'), 'Optional – sonst gilt der Name der Kategorie.')}
          {...register(name('bezeichnung'), { onChange: () => bearbeite('bezeichnung') })}
        />
        <SelectField
          label="Kategorie"
          error={fehler('kategorieId')}
          hint={mitMarke(marke('kategorieId'), undefined)}
          {...register(name('kategorieId'), { onChange: () => bearbeite('kategorieId') })}
        >
          <option value="">Bitte wählen</option>
          {kategorien.map((entry) => (
            <option key={entry.id} value={entry.id}>
              {entry.name}
            </option>
          ))}
        </SelectField>
      </div>

      <div className="grid items-start gap-4 sm:grid-cols-3">
        <SelectField
          id={schluesselFeldId}
          label="Steuerschlüssel"
          error={schluesselFehler}
          hint={mitMarke(marke('steuerschluessel'), undefined)}
          aria-describedby={[schluesselFehler ? `${schluesselFeldId}-error` : marke('steuerschluessel') ? `${schluesselFeldId}-hint` : null, erklaerungId].filter(Boolean).join(' ')}
          {...register(name('steuerschluessel'), {
            onChange: () => {
              bearbeite('steuerschluessel')
              // A new rate: the tax typed for the old one no longer fits, so it is calculated again.
              setValue(name('ustManuell'), false)
              setValue(name('ust'), null)
            },
          })}
        >
          <option value="">Bitte wählen</option>
          {schluessel.map((entry) => (
            <option key={entry.key} value={entry.key}>
              {entry.label}
            </option>
          ))}
        </SelectField>

        <Controller
          control={control}
          name={name('betrag')}
          render={({ field, fieldState }) => (
            <MoneyField
              label={betragsart === 'brutto' ? 'Betrag brutto' : 'Betrag netto'}
              value={field.value}
              onValueChange={(value) => {
                field.onChange(value)
                bearbeite('betrag')
              }}
              onBlur={field.onBlur}
              ref={field.ref}
              name={field.name}
              error={fieldState.error?.message}
              hint={mitMarke(marke('betrag'), betragsart === 'brutto' ? 'Mit Steuer, wie auf dem Beleg.' : 'Ohne Steuer, wie auf dem Beleg.')}
            />
          )}
        />

        <Controller
          control={control}
          name={name('ust')}
          render={({ field, fieldState }) => (
            <MoneyField
              label="Umsatzsteuer"
              value={ohneSteuer ? (berechnet?.ust ?? null) : angezeigteUst}
              disabled={ohneSteuer}
              onValueChange={(value) => {
                field.onChange(value)
                setValue(name('ustManuell'), true)
                bearbeite('ust')
              }}
              onBlur={() => {
                // Emptied: back to the calculated tax.
                if (position.ust === null) setValue(name('ustManuell'), false)
                field.onBlur()
              }}
              ref={field.ref}
              name={field.name}
              error={fieldState.error?.message}
              hint={
                ohneSteuer ? (
                  'Bei diesem Schlüssel fällt keine an.'
                ) : abweichung && berechnet ? (
                  <>
                    Berechnet wären {formatEuro(berechnet.ust)}. Zählt der Betrag laut Beleg, passt das so.{' '}
                    <TextButton
                      onClick={() => {
                        setValue(name('ustManuell'), false, { shouldDirty: true })
                        setValue(name('ust'), null, { shouldDirty: true })
                      }}
                    >
                      Berechnete übernehmen
                    </TextButton>
                  </>
                ) : (
                  mitMarke(marke('ust'), position.ustManuell ? 'Laut Beleg.' : 'Berechnet – den Betrag laut Beleg hier eintragen, falls er abweicht.')
                )
              }
            />
          )}
        />
      </div>

      <div className="-mt-1 flex flex-wrap items-baseline justify-between gap-x-6 gap-y-1 text-sm text-ink-muted">
        <p id={erklaerungId} className="max-w-prose">
          {gewaehlterSchluessel ? `${gewaehlterSchluessel.label}: ${gewaehlterSchluessel.erklaerung}` : 'Der Steuerschlüssel sagt, wie viel Umsatzsteuer auf dem Beleg steht.'}
        </p>
        {betraege ? (
          <p className="whitespace-nowrap">
            {betragsart === 'brutto' ? 'Netto' : 'Brutto'} <Amount value={betragsart === 'brutto' ? betraege.netto : betraege.brutto} className="text-ink" />
          </p>
        ) : null}
      </div>

      {kategorie?.nichtAnsetzbar ? (
        <Notice kind="warning">
          <span className="font-semibold">Nicht als Ausgabe ansetzbar.</span> {kategorie.hinweis} Was tun: Privat bezahlt? Dann hier nicht erfassen. Vom Betrieb
          bezahlt? So erfassen und unter „Begründung“ den Anlass notieren.
        </Notice>
      ) : kategorie?.hinweis ? (
        <Notice>
          <span className="font-semibold">{kategorie.name}:</span> {kategorie.hinweis}
        </Notice>
      ) : null}

      {art === 'Ausgabe' ? (
        privatOffen ? (
          <div className="grid gap-2 sm:grid-cols-[minmax(0,12rem)_1fr] sm:items-start sm:gap-4">
            <Controller
              control={control}
              name={name('privatanteilProzent')}
              render={({ field, fieldState }) => (
                <PercentField
                  label="Privatanteil"
                  value={field.value}
                  onValueChange={field.onChange}
                  onBlur={field.onBlur}
                  ref={field.ref}
                  name={field.name}
                  autoFocus={privatFokus}
                  error={fieldState.error?.message}
                />
              )}
            />
            <div className="grid gap-1 text-sm text-ink-muted sm:pt-8">
              <p>{privatText(position.privatanteilProzent, betraege, position.steuerschluessel)}</p>
              <p>
                <TextButton
                  onClick={() => {
                    setValue(name('privatanteilProzent'), null, { shouldDirty: true })
                    setPrivatOffen(false)
                    setPrivatFokus(false)
                    fokusDanach(() => privatKnopf.current?.focus())
                  }}
                >
                  Privatanteil entfernen
                </TextButton>
              </p>
            </div>
          </div>
        ) : (
          <p className="text-sm">
            <TextButton
              ref={privatKnopf}
              onClick={() => {
                setPrivatOffen(true)
                setPrivatFokus(true)
              }}
            >
              Privatanteil angeben
            </TextButton>
            <span className="text-ink-muted"> – wenn etwas auch privat genutzt wird, etwa das Handy.</span>
          </p>
        )
      ) : null}
    </fieldset>
  )
}

/** What a private share means in euro: only the business part counts. */
function privatText(prozent: number | null, betraege: ReturnType<typeof betraegeVon>, key: SteuerschluesselKey | ''): string {
  if (prozent === null || prozent <= 0 || prozent > 100) return 'Nur der betriebliche Teil zählt als Ausgabe und für die Vorsteuer.'
  const betrieblich = `${formatPercent(100 - prozent)}`
  if (!betraege || key === '') return `Betrieblich zählen ${betrieblich}.`
  const netto = betrieblicherAnteil(betraege.netto, prozent)
  const vorsteuer = abziehbareVorsteuer({ bezeichnung: '', kategorieId: '', steuerschluessel: key, ...betraege, privatanteilProzent: prozent })
  return steuerschluesselVon(key).kennzahl === '060'
    ? `Betrieblich zählen ${betrieblich}: ${formatEuro(netto)} als Ausgabe und ${formatEuro(vorsteuer)} Vorsteuer.`
    : `Betrieblich zählen ${betrieblich}: ${formatEuro(netto)} als Ausgabe.`
}
