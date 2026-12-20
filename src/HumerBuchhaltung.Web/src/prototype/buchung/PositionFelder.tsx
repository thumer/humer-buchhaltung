import { Trash2 } from 'lucide-react'
import { useEffect, useId } from 'react'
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
import { kategorieVon, privatanteilDerKategorie, schluesselVon, ustWeichtAb, type BuchungWerte, type FeldSicherheit } from './werte.ts'

type MarkierbaresFeld = 'bezeichnung' | 'kategorieId' | 'steuerschluessel' | 'betrag' | 'ust'

/**
 * One position: what it is (Bezeichnung, Kategorie), its tax key and its amounts. The amount is
 * typed as on the Beleg; the tax comes from the server by the key until the tax printed on the
 * Beleg is typed. An Ausgabe always shows its private share, with what it means in euro by the server's
 * amounts; while nobody typed one, it takes the usual share of the chosen Kategorie.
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
  const { control, register, setValue, getValues, getFieldState, formState } = useFormContext<BuchungWerte>()
  const art = useWatch({ control, name: 'art' })
  const betragsart = useWatch({ control, name: 'betragsart' })
  const position = useWatch({ control, name: `positionen.${index}` })
  const id = useId()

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
  const privatFeldId = `${id}-privat`
  const privatTextId = `${id}-privat-text`

  // While the share follows the Kategorie (nobody typed it, nothing was given), it is the Kategorie's usual one.
  const anteilDerKategorie = privatanteilDerKategorie(position, art, stammdaten.kategorien)
  useEffect(() => {
    if (anteilDerKategorie === undefined || getValues(`positionen.${index}.privatanteilProzent`) === anteilDerKategorie) return
    setValue(`positionen.${index}.privatanteilProzent`, anteilDerKategorie)
  }, [anteilDerKategorie, getValues, setValue, index])
  const vonKategorie = anteilDerKategorie != null && position.privatanteilProzent === anteilDerKategorie
  const anteil = anteilText({ prozent: position.privatanteilProzent, betraege, ohneVorsteuerabzug: ohneVorsteuerabzug === true, ohneBetrieb, ohneSteuer, mitSchluessel: gewaehlterSchluessel !== undefined })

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

      {art === 'Ausgabe' ? (
        // Always there, so that nobody has to find it: empty means all of it is business. On the grid of the amounts above.
        <div className="grid items-start gap-x-4 gap-y-1.5 sm:grid-cols-3">
          <Controller
            control={control}
            name={name('privatanteilProzent')}
            render={({ field, fieldState }) => (
              <PercentField
                id={privatFeldId}
                label="Privatanteil"
                value={field.value}
                onValueChange={(value) => {
                  field.onChange(value)
                  // Typed or cleared by hand: from now on the Kategorie no longer changes it.
                  setValue(name('privatanteilFolgtKategorie'), false)
                }}
                onBlur={field.onBlur}
                ref={field.ref}
                name={field.name}
                error={fieldState.error?.message}
                aria-describedby={[`${privatFeldId}-unit`, fieldState.error ? `${privatFeldId}-error` : null, privatTextId].filter(Boolean).join(' ')}
              />
            )}
          />
          <div id={privatTextId} className="grid gap-1 text-sm sm:col-span-2 sm:pt-8">
            <p className="text-ink-muted">
              {vonKategorie ? 'Üblich für diese Kategorie – änderbar.' : 'Wenn etwas auch privat genutzt wird, etwa Toner oder das Handy.'}
            </p>
            {anteil ? <p>{anteil}</p> : null}
          </div>
        </div>
      ) : null}

      {ohneVorsteuerabzug && gewaehlterSchluessel && !ohneSteuer ? (
        // With a private share only its business part counts; the sentence at the Privatanteil says how much.
        ohneBetrieb ? (
          <Notice>
            <span className="font-semibold">Der Bruttobetrag zählt.</span> Ohne Unternehmen gibt es keine Vorsteuer: Die Umsatzsteuer auf dem Beleg ist Teil der Ausgabe
            und zählt mit{betraege && !anteil ? <> (brutto <Amount value={betraege.brutto} className="text-ink" />)</> : null}. Den Steuerschlüssel trotzdem wie auf dem
            Beleg wählen; er hält fest, wie viel Steuer darauf steht.
          </Notice>
        ) : (
          <Notice>
            <span className="font-semibold">Keine Vorsteuer.</span> Als Kleinunternehmer wird keine Vorsteuer abgezogen: Die Umsatzsteuer auf dem Beleg ist Teil der
            Ausgabe und zählt mit{betraege && !anteil ? <> (brutto <Amount value={betraege.brutto} className="text-ink" />)</> : null}. Den Steuerschlüssel trotzdem wie
            auf dem Beleg wählen; er hält fest, wie viel Steuer darauf steht.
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

    </fieldset>
  )
}

/**
 * What a private share means in euro, in the server's amounts for the position: only the business part
 * counts. Where Vorsteuer is deducted, the business part of the net amount and of the Vorsteuer; for a
 * Kleinunternehmer (no Vorsteuerabzug) the business part of the gross amount; for a private person without
 * a business the same, called beruflich. null without a share. Before the server has amounts (no key or
 * amount yet), it says the split in percent and when the amounts appear.
 */
function anteilText({
  prozent,
  betraege,
  ohneVorsteuerabzug,
  ohneBetrieb,
  ohneSteuer,
  mitSchluessel,
}: {
  prozent: number | null
  betraege: PositionsBetraege | null | undefined
  ohneVorsteuerabzug: boolean
  ohneBetrieb: boolean
  ohneSteuer: boolean
  /** A Steuerschlüssel is chosen: only the amount is missing for the server's answer. */
  mitSchluessel: boolean
}): string | null {
  if (prozent === null || prozent <= 0 || prozent > 100) return null
  if (prozent === 100) {
    return ohneBetrieb
      ? 'Ganz privat: Die Position zählt in der Arbeitnehmerveranlagung nicht.'
      : ohneVorsteuerabzug
        ? 'Ganz privat: Die Position zählt nicht als Ausgabe.'
        : 'Ganz privat: Die Position zählt weder als Ausgabe noch für die Vorsteuer.'
  }
  const teil = `${formatPercent(100 - prozent)} ${ohneBetrieb ? 'beruflich' : 'betrieblich'}`
  const privat = `Die privaten ${formatPercent(prozent)} zählen nicht.`
  const spaeter = `${teil}, ${formatPercent(prozent)} privat. Was das in Euro heißt, steht hier, sobald ${mitSchluessel ? 'der Betrag eingetragen ist' : 'Steuerschlüssel und Betrag eingetragen sind'}.`

  if (ohneBetrieb || ohneVorsteuerabzug) {
    if (betraege?.betrieblichBrutto == null) return spaeter
    const brutto = formatEuro(betraege.betrieblichBrutto)
    if (ohneBetrieb) return `${teil}: Es zählen ${brutto}${ohneSteuer ? '' : ' samt Umsatzsteuer'}. ${privat}`
    return `${teil}: ${brutto} Ausgabe${ohneSteuer ? '' : ', samt Umsatzsteuer (keine Vorsteuer)'}. ${privat}`
  }

  if (betraege?.betrieblichNetto == null) return spaeter
  const netto = formatEuro(betraege.betrieblichNetto)
  return betraege.abziehbareVorsteuer
    ? `${teil}: ${netto} Ausgabe (netto) und ${formatEuro(betraege.abziehbareVorsteuer)} Vorsteuer. ${privat}`
    : `${teil}: ${netto} Ausgabe (netto), keine Vorsteuer. ${privat}`
}
