import { Trash2 } from 'lucide-react'
import type { KeyboardEvent } from 'react'
import { Controller, useFormContext, useWatch } from 'react-hook-form'
import type { RechnungPositionView } from '../api/rechnungen.ts'
import type { VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { cx } from '../ui/cx.ts'
import { MoneyField, SelectField, TextField } from '../ui/Field.tsx'
import { formatDate, formatEuro, formatPercent } from '../ui/format.ts'
import { provisionRechnung, steuersaetze } from './texte.ts'
import type { EntwurfWerte } from './werte.ts'

export interface KategorieOption {
  id: string
  name: string
}

/** Enter in the last field of a line: on to the next line, or a new one after the last. */
const istNurEnter = (event: KeyboardEvent) =>
  event.key === 'Enter' && !event.ctrlKey && !event.metaKey && !event.altKey && !event.shiftKey && !event.nativeEvent.isComposing

/**
 * One line of an invoice. A free line has text, quantity, unit and net price; a commission line takes
 * its amount from its case and shows how it comes about. The tax rate is offered only under
 * Regelbesteuerung (a Kleinunternehmer charges none); the Kategorie defaults to the one of the settings.
 * The amounts beside it are the server's.
 */
export function PositionZeile({
  index,
  anzahl,
  vorschau,
  fall,
  regelbesteuerung,
  kategorien,
  standardKategorie,
  onEntfernen,
  onWeiter,
}: {
  index: number
  anzahl: number
  /** The line as the server completed it; undefined while it is asked or the line is empty. */
  vorschau: RechnungPositionView | undefined
  /** The case of a commission line, as far as it is known. */
  fall: VermittlungsfallView | undefined
  regelbesteuerung: boolean
  kategorien: readonly KategorieOption[]
  standardKategorie: KategorieOption | undefined
  onEntfernen: (index: number) => void
  onWeiter: (index: number) => void
}) {
  const { control, register, getFieldState, formState } = useFormContext<EntwurfWerte>()
  const position = useWatch({ control, name: `positionen.${index}` })
  const fehler = (feld: keyof EntwurfWerte['positionen'][number]) => getFieldState(`positionen.${index}.${feld}`, formState).error?.message
  const istFall = Boolean(position.fallId)
  const weiter = (event: KeyboardEvent) => {
    if (!istNurEnter(event)) return
    event.preventDefault()
    onWeiter(index)
  }

  // A stored key that does not belong to the offered ones (KU under Regelbesteuerung, a rate as Kleinunternehmer)
  // stays as stored and is flagged; it is never quietly replaced.
  const gespeicherterSchluessel = position.steuerschluessel
  const angeboten = regelbesteuerung ? steuersaetze.map((satz) => satz.value as string) : ['KU']
  const fremderSchluessel = gespeicherterSchluessel !== '' && !angeboten.includes(gespeicherterSchluessel)
  const steuer =
    regelbesteuerung || fremderSchluessel ? (
      <SelectField
        label="Steuersatz"
        error={fehler('steuerschluessel')}
        hint={
          fremderSchluessel
            ? regelbesteuerung
              ? `Gespeichert ist „${gespeicherterSchluessel}“; das passt nicht zur Regelbesteuerung. Bitte einen Steuersatz wählen.`
              : `Gespeichert ist „${gespeicherterSchluessel}“; als Kleinunternehmer wird keine Umsatzsteuer verrechnet. Bitte „keine Umsatzsteuer“ wählen.`
            : undefined
        }
        {...register(`positionen.${index}.steuerschluessel`)}
      >
        {regelbesteuerung ? (
          <>
            {/* Empty, for a new line: the server's default, 20 %. */}
            {gespeicherterSchluessel === '' ? <option value="">20 % Umsatzsteuer (Vorgabe)</option> : null}
            {steuersaetze
              // While empty, the default stands for 20 %; it is not offered twice.
              .filter((satz) => !(gespeicherterSchluessel === '' && satz.value === 'USt20'))
              .map((satz) => (
                <option key={satz.value} value={satz.value}>
                  {satz.label}
                </option>
              ))}
          </>
        ) : (
          <option value="KU">Keine Umsatzsteuer (Kleinunternehmer)</option>
        )}
        {fremderSchluessel ? <option value={gespeicherterSchluessel}>{gespeicherterSchluessel} (gespeichert, passt nicht)</option> : null}
      </SelectField>
    ) : null

  const kategorieGespeichert = position.kategorieId
  const kategorieFremd = kategorieGespeichert !== '' && !kategorien.some((option) => option.id === kategorieGespeichert)

  const kategorie = (
    <SelectField
      label="Kategorie"
      error={fehler('kategorieId')}
      hint={
        kategorieFremd
          ? `Gespeichert ist „${vorschau?.kategorieName ?? 'eine andere Kategorie'}“; sie ist keine Einnahmen-Kategorie in Verwendung. Bitte eine andere wählen.`
          : 'Unter dieser Kategorie wird die Einnahme gebucht.'
      }
      {...register(`positionen.${index}.kategorieId`)}
    >
      <option value="">{standardKategorie ? `Vorgabe: ${standardKategorie.name}` : 'Bitte wählen'}</option>
      {kategorien.map((option) => (
        <option key={option.id} value={option.id}>
          {option.name}
        </option>
      ))}
      {kategorieFremd ? <option value={kategorieGespeichert}>{vorschau?.kategorieName ?? 'Gespeicherte Kategorie'} (passt nicht)</option> : null}
    </SelectField>
  )

  return (
    <fieldset className={cx('relative grid gap-4', index > 0 && 'border-t border-line pt-6')}>
      <legend className="float-left flex min-h-11 items-center pr-14 text-[0.9375rem] font-semibold text-ink-muted">
        Position {index + 1}
        {istFall ? ' · Vermittlungsprovision' : ''}
        {anzahl > 1 ? <span className="sr-only">&nbsp;von {anzahl}</span> : null}
      </legend>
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

      {istFall ? (
        <>
          <div className="grid gap-1 rounded-control bg-sunken px-3.5 py-3">
            <p className="font-semibold">{vorschau?.vermittlungsfallBezeichnung ?? fall?.bezeichnung ?? 'Vermittlungsfall'}</p>
            <p className="text-sm text-ink-muted">
              {[
                (vorschau?.auftragsnummer ?? fall?.auftragsnummer) ? `Auftrag ${vorschau?.auftragsnummer ?? fall?.auftragsnummer}` : null,
                fall?.auftragsdatum ? `vom ${formatDate(fall.auftragsdatum)}` : null,
                fall?.auftraggeberName ? `bei ${fall.auftraggeberName}` : null,
              ]
                .filter(Boolean)
                .join(' ')}
            </p>
            {vorschau && provisionRechnung(vorschau) ? <p className="tabular-nums">{provisionRechnung(vorschau)}</p> : null}
            {/* The case says so while the line itself does not tell yet (older answers). */}
            {fall?.provisionUeberschrieben && vorschau?.provisionUeberschrieben === undefined ? (
              <p className="text-sm text-ink-muted">Die Provision ist beim Fall von Hand festgesetzt.</p>
            ) : null}
          </div>
          <TextField
            label="Text auf der Rechnung"
            autoComplete="off"
            placeholder={vorschau?.bezeichnung ?? undefined}
            error={fehler('bezeichnung')}
            hint="Leer lassen für den Vorschlag; er nennt Projekt und Endkunden."
            onKeyDown={weiter}
            {...register(`positionen.${index}.bezeichnung`)}
          />
          <div className="grid items-start gap-4 sm:grid-cols-2">
            {steuer}
            {kategorie}
          </div>
        </>
      ) : (
        <>
          <TextField
            label="Leistung"
            autoComplete="off"
            placeholder="z. B. Beratung vor Ort"
            error={fehler('bezeichnung')}
            {...register(`positionen.${index}.bezeichnung`)}
          />
          <div className="grid items-start gap-4 grid-cols-2 sm:grid-cols-[7rem_8rem_minmax(0,1fr)]">
            <TextField
              label="Menge"
              inputMode="decimal"
              autoComplete="off"
              className="text-right tabular-nums"
              error={fehler('menge')}
              {...register(`positionen.${index}.menge`)}
            />
            <TextField label="Einheit" autoComplete="off" placeholder="z. B. Std." error={fehler('einheit')} {...register(`positionen.${index}.einheit`)} />
            <div className="col-span-2 sm:col-span-1">
              <Controller
                control={control}
                name={`positionen.${index}.einzelpreis`}
                render={({ field, fieldState }) => (
                  <MoneyField
                    label={regelbesteuerung ? 'Einzelpreis netto' : 'Einzelpreis'}
                    value={field.value}
                    onValueChange={field.onChange}
                    onBlur={field.onBlur}
                    ref={field.ref}
                    name={field.name}
                    error={fieldState.error?.message}
                    hint="Enter: weiter zur nächsten Position."
                    onKeyDown={weiter}
                  />
                )}
              />
            </div>
          </div>
          <div className="grid items-start gap-4 sm:grid-cols-2">
            {steuer}
            {kategorie}
          </div>
        </>
      )}

      <PositionBetrag vorschau={vorschau} regelbesteuerung={regelbesteuerung} />
    </fieldset>
  )
}

/** The amount of the line as the server has it: net, with tax and gross under Regelbesteuerung. */
function PositionBetrag({ vorschau, regelbesteuerung }: { vorschau: RechnungPositionView | undefined; regelbesteuerung: boolean }) {
  if (!vorschau) return null
  const mitSteuer = regelbesteuerung && vorschau.umsatzsteuer !== null && vorschau.brutto !== null && vorschau.steuersatzProzent !== null
  return (
    <p className="justify-self-end text-right text-ink-muted tabular-nums" aria-live="polite">
      {mitSteuer ? (
        <>
          Netto {formatEuro(vorschau.netto)} + {formatPercent(vorschau.steuersatzProzent ?? 0)} Umsatzsteuer {formatEuro(vorschau.umsatzsteuer ?? 0)} ={' '}
          <span className="font-semibold text-ink">{formatEuro(vorschau.brutto ?? 0)}</span>
        </>
      ) : (
        <>
          Betrag <span className="font-semibold text-ink">{formatEuro(vorschau.netto)}</span>
        </>
      )}
    </p>
  )
}
