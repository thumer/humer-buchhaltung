import { Controller, useWatch, type UseFormReturn } from 'react-hook-form'
import { z } from 'zod'
import type { FahrtEingabe, FahrtView, Strecke } from '../api/fahrten.ts'
import type { StoredRecord } from '../api/stammdaten.ts'
import { cx } from '../ui/cx.ts'
import { CheckField, DateField, SelectField, SuggestField, TextAreaField, TextField, type Suggestion } from '../ui/Field.tsx'
import { kmEingabe, parseKm } from './texte.ts'

/** A choice of the route picker that is no saved route: from, to and kilometres are typed in. */
export const andereStrecke = ''

const required = 'Bitte ausfüllen.'

export const fahrtSchema = z
  .object({
    datum: z.string().min(1, 'Bitte den Tag der Fahrt angeben.'),
    zweck: z.string().trim().min(1, 'Bitte angeben, wofür die Fahrt war, zum Beispiel „Zählerstand abgelesen“.'),
    streckeId: z.string(),
    von: z.string(),
    nach: z.string(),
    km: z.string(),
    hinUndZurueck: z.boolean(),
    fahrerId: z.string().min(1, 'Bitte wählen, wer gefahren ist.'),
    mitfahrer: z.string(),
    mitfahrerNamen: z.string(),
    note: z.string(),
  })
  .superRefine((werte, context) => {
    const km = parseKm(werte.km)
    if (km === null || km <= 0) {
      context.addIssue({ code: 'custom', path: ['km'], message: 'Bitte die Kilometer für eine Richtung angeben, mit höchstens einer Nachkommastelle, zum Beispiel 8,4.' })
    }
    if (werte.streckeId === andereStrecke && werte.von.trim() === '') {
      context.addIssue({ code: 'custom', path: ['von'], message: required })
    }
    if (werte.streckeId === andereStrecke && werte.nach.trim() === '') {
      context.addIssue({ code: 'custom', path: ['nach'], message: required })
    }
  })

export type FahrtWerte = z.infer<typeof fahrtSchema>

/** Where the server's field names land in the form. */
export const feldVomServer: Record<string, keyof FahrtWerte> = {
  datum: 'datum',
  zweck: 'zweck',
  streckeId: 'streckeId',
  von: 'von',
  nach: 'nach',
  kmEinfach: 'km',
  hinUndZurueck: 'hinUndZurueck',
  fahrerId: 'fahrerId',
  mitfahrer: 'mitfahrer',
  mitfahrerNamen: 'mitfahrerNamen',
  note: 'note',
}

/** The form's values for a trip; for a new one, `vorlage` gives day, route, driver and kilometres. */
export function werteAus(fahrt: Partial<FahrtView> & Pick<FahrtView, 'datum'>, strecken: readonly Strecke[]): FahrtWerte {
  const strecke = strecken.find((entry) => entry.id === fahrt.streckeId)
  return {
    datum: fahrt.datum,
    zweck: fahrt.zweck ?? '',
    streckeId: strecke?.id ?? andereStrecke,
    // A trip keeps its own from and to, also when its route was changed later.
    von: fahrt.von ?? '',
    nach: fahrt.nach ?? '',
    km: kmEingabe(fahrt.kmEinfach ?? strecke?.data.kmEinfach),
    hinUndZurueck: fahrt.hinUndZurueck ?? strecke?.data.hinUndZurueck ?? true,
    fahrerId: fahrt.fahrerId ?? '',
    mitfahrer: String(fahrt.mitfahrer ?? 0),
    mitfahrerNamen: fahrt.mitfahrerNamen ?? '',
    note: fahrt.note ?? '',
  }
}

/** What goes to the server. With a saved route, empty from and to come from there; kilometres and „hin und zurück“ always as shown. */
export function eingabeAusWerten(werte: FahrtWerte, version?: number): FahrtEingabe {
  const leer = (text: string) => (text.trim() === '' ? null : text.trim())
  const mitfahrer = Number(werte.mitfahrer)
  const mitStrecke = werte.streckeId !== andereStrecke
  return {
    datum: werte.datum,
    streckeId: mitStrecke ? werte.streckeId : null,
    von: leer(werte.von),
    nach: leer(werte.nach),
    kmEinfach: parseKm(werte.km),
    hinUndZurueck: werte.hinUndZurueck,
    zweck: werte.zweck.trim(),
    fahrerId: werte.fahrerId,
    mitfahrer,
    mitfahrerNamen: mitfahrer > 0 ? leer(werte.mitfahrerNamen) : null,
    note: leer(werte.note),
    version,
  }
}

export const personName = (person: StoredRecord) => [person.data['firstName'], person.data['lastName']].filter(Boolean).join(' ')

/**
 * The fields of a trip, in the order they change from one trip to the next: day and purpose first,
 * then route with its kilometres, driver and passengers. Choosing a saved route fills kilometres and
 * „hin und zurück“; „Andere Strecke“ asks for from and to. `kompakt` lays them out for quick entry
 * above the list; otherwise as in a dialog.
 */
export function FahrtFelder({
  form,
  strecken,
  personen,
  zwecke,
  kompakt,
  autoFocus,
}: {
  form: UseFormReturn<FahrtWerte>
  strecken: readonly Strecke[]
  personen: readonly StoredRecord[]
  /** Purposes used before, offered while typing. */
  zwecke: readonly string[]
  kompakt?: boolean
  autoFocus?: boolean
}) {
  const {
    register,
    control,
    setValue,
    formState: { errors },
  } = form
  const streckeId = useWatch({ control, name: 'streckeId' })
  const mitfahrer = Number(useWatch({ control, name: 'mitfahrer' }))
  const vorschlaege: Suggestion[] = zwecke.map((zweck) => ({ id: zweck, text: zweck }))

  return (
    <>
      <div className="grid gap-4 sm:grid-cols-[11rem_minmax(0,1fr)]">
        <DateField label="Datum" error={errors.datum?.message} autoFocus={autoFocus} {...register('datum')} />
        <Controller
          control={control}
          name="zweck"
          render={({ field }) => (
            <SuggestField
              label="Zweck der Fahrt"
              value={field.value}
              onValueChange={field.onChange}
              onBlur={field.onBlur}
              name={field.name}
              ref={field.ref}
              suggestions={vorschlaege}
              error={errors.zweck?.message}
              placeholder="zum Beispiel Zählerstand abgelesen"
              hint={kompakt ? 'Mit Pfeil nach unten frühere Zwecke wählen.' : undefined}
            />
          )}
        />
      </div>

      <div className={cx('grid gap-4', kompakt ? 'sm:grid-cols-2 lg:grid-cols-[minmax(0,2fr)_7rem_minmax(0,1.5fr)_8rem]' : 'sm:grid-cols-2')}>
        <SelectField
          label="Strecke"
          error={errors.streckeId?.message}
          {...register('streckeId', {
            onChange: (event: { target: { value: string } }) => {
              // Another route: from and to follow it, or are typed in for „Andere Strecke“.
              setValue('von', '')
              setValue('nach', '')
              const strecke = strecken.find((entry) => entry.id === event.target.value)
              if (!strecke) return
              setValue('km', kmEingabe(strecke.data.kmEinfach), { shouldDirty: true })
              setValue('hinUndZurueck', strecke.data.hinUndZurueck, { shouldDirty: true })
            },
          })}
        >
          {strecken.map((strecke) => (
            <option key={strecke.id} value={strecke.id}>
              {strecke.data.name}
            </option>
          ))}
          <option value={andereStrecke}>Andere Strecke …</option>
        </SelectField>
        <TextField
          label="km einfach"
          inputMode="decimal"
          autoComplete="off"
          className="text-right tabular-nums"
          error={errors.km?.message}
          {...register('km')}
        />
        <SelectField label="Gefahren von" error={errors.fahrerId?.message} {...register('fahrerId')}>
          {personen.length === 0 ? <option value="">Noch keine Person in den Stammdaten</option> : null}
          {personen.map((person) => (
            <option key={person.id} value={person.id}>
              {personName(person)}
            </option>
          ))}
        </SelectField>
        <SelectField label="Mitfahrer" error={errors.mitfahrer?.message} {...register('mitfahrer')}>
          {[0, 1, 2, 3, 4, 5, 6, 7, 8].map((anzahl) => (
            <option key={anzahl} value={String(anzahl)}>
              {anzahl === 0 ? 'Niemand' : String(anzahl)}
            </option>
          ))}
        </SelectField>
      </div>

      <CheckField label="Hin und zurück" hint="Die Kilometer zählen dann doppelt." {...register('hinUndZurueck')} />

      {streckeId === andereStrecke ? (
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="Von" autoComplete="off" error={errors.von?.message} placeholder="zum Beispiel Musterweg 1, Musterdorf" {...register('von')} />
          <TextField label="Nach" autoComplete="off" error={errors.nach?.message} placeholder="zum Beispiel Gewerbepark 7, Musterhausen" {...register('nach')} />
        </div>
      ) : null}

      {mitfahrer > 0 ? (
        <TextField
          label="Wer ist mitgefahren?"
          autoComplete="off"
          error={errors.mitfahrerNamen?.message}
          hint="Freiwillig. Je Mitfahrer kommt ein Zuschlag je Kilometer dazu, wenn die Mitfahrt für den Betrieb war."
          {...register('mitfahrerNamen')}
        />
      ) : null}

      {kompakt ? null : <TextAreaField label="Notiz" rows={2} error={errors.note?.message} {...register('note')} />}
    </>
  )
}
