import { Trash2 } from 'lucide-react'
import { useId, useRef, useState } from 'react'
import { Controller, useFormContext, useWatch } from 'react-hook-form'
import type { PositionsBetraege } from '../../api/regelwerke.ts'
import { TextButton } from '../../ui/Button.tsx'
import { cx } from '../../ui/cx.ts'
import { Notice } from '../../ui/Feedback.tsx'
import { MoneyField, PercentField, SelectField, TextField } from '../../ui/Field.tsx'
import { formatEuro, formatPercent } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import type { PrototypStammdaten, Sicherheit } from '../model.ts'
import { mitMarke } from './Teile.tsx'
import { useFokusDanach } from './useFokusDanach.ts'
import { kategorieVon, schluesselVon, ustWeichtAb, type BuchungWerte, type FeldSicherheit } from './werte.ts'

type MarkierbaresFeld = 'bezeichnung' | 'kategorieId' | 'steuerschluessel' | 'betrag' | 'ust'

/**
 * One position: what it is (Bezeichnung, Kategorie), its tax key and its amounts. The amount is
 * typed as on the Beleg; the tax comes from the server by the key until the tax printed on the
 * Beleg is typed.
 */
export function PositionFelder({
  index,
  anzahl,
  stammdaten,
  betraege,
  ohneVorsteuerabzug,
  ohneBetrieb = false,
  sicherheit,
  bearbeitet,
  onBearbeitet,
  onEntfernen,
}: {
  index: number
  anzahl: number
  stammdaten: PrototypStammdaten
  /** The server's amounts for what the position holds; null while key or amount are missing, undefined while they are asked. */
  betraege: PositionsBetraege | null | undefined
  /** The Mandant deducts no Vorsteuer for this Ausgabe (Kleinunternehmer): the tax on the Beleg is part of the expense. */
  ohneVorsteuerabzug?: boolean
  /** A private person without a business (Arbeitnehmerveranlagung only): the gross amount counts, and the words say beruflich. */
  ohneBetrieb?: boolean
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
  // Keys of the Eigenverbrauch only come with its transfer: shown on a Buchung that has one, never offered.
  const schluessel = stammdaten.steuerschluessel.filter((entry) => entry.art === art && (!entry.nurFuerZeile || entry.key === position.steuerschluessel))
  const kategorie = kategorieVon(stammdaten.kategorien, position.kategorieId)
  const gewaehlterSchluessel = schluesselVon(stammdaten.steuerschluessel, position.steuerschluessel)
  const ohneSteuer = gewaehlterSchluessel?.satzProzent === 0
  const angezeigteUst = position.ustManuell ? position.ust : (betraege?.umsatzsteuer ?? null)
  const abweichung = ustWeichtAb(position, betraege)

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
              value={ohneSteuer ? (betraege?.umsatzsteuer ?? null) : angezeigteUst}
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
                ) : abweichung && betraege ? (
                  <>
                    Berechnet wären {formatEuro(betraege.berechneteUmsatzsteuer)}. Zählt der Betrag laut Beleg, passt das so.{' '}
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
          {gewaehlterSchluessel
            ? ohneVorsteuerabzug && !ohneSteuer
              ? // The rule set explains the key for a business that deducts Vorsteuer; below stands what applies instead.
                `${gewaehlterSchluessel.label}: so viel Umsatzsteuer steht auf dem Beleg.`
              : `${gewaehlterSchluessel.label}: ${gewaehlterSchluessel.erklaerung}`
            : 'Der Steuerschlüssel sagt, wie viel Umsatzsteuer auf dem Beleg steht.'}
        </p>
        {betraege ? (
          <p className="whitespace-nowrap">
            {betragsart === 'brutto' ? 'Netto' : 'Brutto'} <Amount value={betragsart === 'brutto' ? betraege.netto : betraege.brutto} className="text-ink" />
          </p>
        ) : null}
        {betraege?.erwerbsteuer != null ? (
          <p className="basis-full">
            Erwerbsteuer <Amount value={betraege.erwerbsteuer} className="text-ink" />: rechnet die Anwendung, wird in der UVA gemeldet (Kennzahl 072) und zugleich als
            Vorsteuer abgezogen (Kennzahl 065).
          </p>
        ) : null}
      </div>

      {ohneVorsteuerabzug && gewaehlterSchluessel && !ohneSteuer ? (
        ohneBetrieb ? (
          <Notice>
            <span className="font-semibold">Der Bruttobetrag zählt.</span> Ohne Unternehmen gibt es keine Vorsteuer: Die Umsatzsteuer auf dem Beleg ist Teil der Ausgabe
            und zählt mit{betraege ? <> (brutto <Amount value={betraege.brutto} className="text-ink" />)</> : null}. Den Steuerschlüssel trotzdem wie auf dem Beleg wählen;
            er hält fest, wie viel Steuer darauf steht.
          </Notice>
        ) : (
          <Notice>
            <span className="font-semibold">Keine Vorsteuer.</span> Als Kleinunternehmer wird keine Vorsteuer abgezogen: Die Umsatzsteuer auf dem Beleg ist Teil der
            Ausgabe und zählt mit{betraege ? <> (brutto <Amount value={betraege.brutto} className="text-ink" />)</> : null}. Den Steuerschlüssel trotzdem wie auf dem
            Beleg wählen; er hält fest, wie viel Steuer darauf steht.
          </Notice>
        )
      ) : null}

      {kategorie?.nichtAnsetzbar ? (
        // Kept for information only: it counts in no result and gives no Vorsteuer, so only a key without one fits.
        <Notice kind={gewaehlterSchluessel?.kennzahl !== undefined ? 'warning' : 'info'}>
          <span className="font-semibold">Nicht angesetzt.</span> {kategorie.hinweis} Die Position zählt in keinem Ergebnis und gibt keine Vorsteuer: Steuerschlüssel „Ohne
          Vorsteuer“.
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
              <p>
                {ohneBetrieb
                  ? beruflichText(position.privatanteilProzent, betraege, gewaehlterSchluessel?.kennzahl !== undefined, ohneSteuer)
                  : privatText(position.privatanteilProzent, betraege)}
              </p>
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

/** What a private share means in euro, as the server calculated it per position: only the business part counts. */
function privatText(prozent: number | null, betraege: PositionsBetraege | null | undefined): string {
  if (prozent === null || prozent <= 0 || prozent > 100) return 'Nur der betriebliche Teil zählt als Ausgabe und für die Vorsteuer.'
  const betrieblich = `${formatPercent(100 - prozent)}`
  if (betraege?.betrieblichNetto == null) return `Betrieblich zählen ${betrieblich}.`
  const netto = formatEuro(betraege.betrieblichNetto)
  return betraege.abziehbareVorsteuer
    ? `Betrieblich zählen ${betrieblich}: ${netto} als Ausgabe und ${formatEuro(betraege.abziehbareVorsteuer)} Vorsteuer.`
    : `Betrieblich zählen ${betrieblich}: ${netto} als Ausgabe.`
}

/**
 * The same for a private person without a business: without Vorsteuer the gross share counts. It is
 * the server's business net share plus its share of the tax, the two amounts the sentence above shows
 * for a business; nothing new is calculated. For a key with tax but without Vorsteuer the server sends
 * no tax share, so the sentence stays without an amount.
 */
function beruflichText(prozent: number | null, betraege: PositionsBetraege | null | undefined, mitVorsteuer: boolean, ohneSteuer: boolean): string {
  if (prozent === null || prozent <= 0 || prozent > 100) return 'Nur der berufliche Teil zählt.'
  const beruflich = `${formatPercent(100 - prozent)}`
  if (betraege?.betrieblichNetto == null || betraege.erwerbsteuer != null) return `Beruflich zählen ${beruflich}.`
  if (ohneSteuer) return `Beruflich zählen ${beruflich}: ${formatEuro(betraege.betrieblichNetto)}.`
  if (!mitVorsteuer || betraege.abziehbareVorsteuer == null) return `Beruflich zählen ${beruflich}.`
  return `Beruflich zählen ${beruflich}: ${formatEuro(betraege.betrieblichNetto + betraege.abziehbareVorsteuer)}.`
}
