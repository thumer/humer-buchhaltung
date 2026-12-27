import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { Fragment, useMemo, useState } from 'react'
import { Controller, useForm, useWatch, type Control, type FieldErrors, type UseFormRegister } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { kostenartFor, regelwerkeQuery, regelwerkFor, type Regelwerk } from '../api/regelwerke.ts'
import { stammdatenQuery, type RecordData, type StammdatenPath } from '../api/stammdaten.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, MoneyField, PercentField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { useBereiche } from '../app/bereiche.ts'
import { useJahr } from '../app/mandantContext.ts'
import type { FieldDef, FormContext, FormSnapshot, ResourceDef } from './resources.ts'
import * as resources from './resources.ts'

/** What the form holds while it is being filled in: text, ticks, amounts, and rows of Kennzahlen or lines. */
type FormValue = string | boolean | number | null | KennzahlRow[] | ZeileRow[]
type FormValues = Record<string, FormValue>

interface KennzahlRow {
  jahr: string
  formular: string
  kennzahl: string
}

/** One year's line of the Einnahmen-Ausgaben-Rechnung. */
interface ZeileRow {
  jahr: string
  zeile: string
}

const required = 'Bitte ausfüllen.'

/** Whether the field is shown for what the form holds now. */
const isShown = (field: FieldDef, values: FormSnapshot, context: FormContext) => field.showWhen?.(values, context) ?? true

type SelectOption = NonNullable<FieldDef['options']>[number]

/** Neighbouring options of the same group together, in their order; options without a group stand alone. */
function optionGroups(options: readonly SelectOption[]): { group: string | undefined; options: SelectOption[] }[] {
  const groups: { group: string | undefined; options: SelectOption[] }[] = []
  for (const option of options) {
    const last = groups.at(-1)
    if (last && last.group === option.group) {
      last.options.push(option)
    } else {
      groups.push({ group: option.group, options: [option] })
    }
  }
  return groups
}

/** Accepts "18,40" as well as "18.4". */
function parseNumber(input: string): number | null {
  const value = Number(input.trim().replace(',', '.'))
  return input.trim() === '' || Number.isNaN(value) ? null : value
}

function schemaFor(fields: FieldDef[]) {
  const shape: Record<string, z.ZodType> = {}
  for (const field of fields) {
    switch (field.kind) {
      case 'checkbox':
        shape[field.name] = z.boolean()
        break
      case 'kennzahlen':
        shape[field.name] = z.array(
          z.object({
            jahr: z.string().regex(/^\s*\d{4}\s*$/, 'Bitte ein Jahr mit vier Ziffern angeben.'),
            formular: z.string().trim().min(1, required),
            kennzahl: z.string().trim().min(1, required),
          }),
        )
        break
      case 'zeilen':
        shape[field.name] = z
          .array(z.object({ jahr: z.string().regex(/^\d{4}$/, 'Bitte ein Jahr wählen.'), zeile: z.string().min(1, 'Bitte eine Zeile wählen.') }))
          .refine((rows) => new Set(rows.map((row) => row.jahr)).size === rows.length, 'Je Jahr höchstens eine Zeile.')
        break
      case 'money': {
        const amount = z.number().nullable()
        shape[field.name] = field.required ? amount.refine((value) => value !== null, required) : amount
        break
      }
      case 'percent':
        shape[field.name] = z
          .number()
          .nullable()
          .refine((value) => value === null || (value >= 0 && value <= 100), 'Bitte einen Anteil zwischen 0 und 100 % angeben.')
        break
      case 'number':
      case 'integer': {
        const numeric = z
          .string()
          .refine((input) => input.trim() === '' || parseNumber(input) !== null, 'Bitte eine Zahl eingeben.')
          .refine(
            (input) => field.kind !== 'integer' || input.trim() === '' || Number.isInteger(parseNumber(input)),
            'Bitte eine ganze Zahl eingeben.',
          )
        shape[field.name] = field.required ? numeric.refine((input) => input.trim() !== '', required) : numeric
        break
      }
      default:
        shape[field.name] = field.required ? z.string().trim().min(1, required) : z.string()
    }
  }
  return z.object(shape)
}

/** From what the server sent to what the form shows. */
function toFormValues(fields: FieldDef[], data: RecordData | null): FormValues {
  const values: FormValues = {}
  for (const field of fields) {
    const value = data?.[field.name]
    switch (field.kind) {
      case 'checkbox':
        values[field.name] = data ? value === true : field.initial === true
        break
      case 'lines':
        values[field.name] = Array.isArray(value) ? value.join('\n') : ''
        break
      case 'kennzahlen':
        values[field.name] = Array.isArray(value)
          ? (value as { jahr: number; formular: string; kennzahl: string }[]).map((row) => ({
              jahr: String(row.jahr),
              formular: row.formular,
              kennzahl: row.kennzahl,
            }))
          : []
        break
      case 'zeilen':
        values[field.name] = Array.isArray(value) ? (value as { jahr: number; zeile: string }[]).map((row) => ({ jahr: String(row.jahr), zeile: row.zeile })) : []
        break
      case 'number':
        values[field.name] = typeof value === 'number' ? String(value).replace('.', ',') : ''
        break
      case 'money':
      case 'percent':
        values[field.name] = typeof value === 'number' ? value : null
        break
      default:
        values[field.name] = value === null || value === undefined ? (data ? '' : typeof field.initial === 'string' ? field.initial : '') : String(value)
    }
  }
  return values
}

/**
 * From what the form holds to what the server expects. Empty text means "no value", and a hidden
 * field is sent empty. Every field of the form is sent, so that clearing one clears it on the server.
 */
function toRecordData(fields: FieldDef[], values: FormValues, context: FormContext): RecordData {
  const data: RecordData = {}
  for (const field of fields) {
    const value = values[field.name]
    if (!isShown(field, values, context)) {
      data[field.name] = field.kind === 'checkbox' ? false : field.kind === 'zeilen' || field.kind === 'kennzahlen' || field.kind === 'lines' ? [] : null
      continue
    }
    switch (field.kind) {
      case 'zeilen':
        data[field.name] = ((value as ZeileRow[] | undefined) ?? []).map((row) => ({ jahr: Number(row.jahr), zeile: row.zeile }))
        break
      case 'money':
      case 'percent':
        data[field.name] = typeof value === 'number' ? value : null
        break
      case 'checkbox':
        data[field.name] = value === true
        break
      case 'lines':
        data[field.name] = String(value ?? '')
          .split('\n')
          .map((line) => line.trim())
          .filter((line) => line !== '')
        break
      case 'kennzahlen':
        data[field.name] = ((value as KennzahlRow[] | undefined) ?? []).map((row) => ({
          jahr: Number(row.jahr),
          formular: row.formular.trim(),
          kennzahl: row.kennzahl.trim(),
        }))
        break
      case 'number':
      case 'integer':
        data[field.name] = parseNumber(String(value ?? '')) ?? (field.kind === 'integer' ? 0 : null)
        break
      default: {
        const trimmed = String(value ?? '').trim()
        data[field.name] = trimmed === '' ? null : trimmed
      }
    }
  }
  return data
}

/**
 * The form for one record of the master data, built from the description of its fields.
 * Checks what can be checked at once; what only the server knows comes back to the same field.
 */
export function RecordForm({
  mandantId,
  fields,
  data,
  start,
  submitLabel,
  onSubmit,
  onCancel,
  onDelete,
}: {
  mandantId: string
  fields: FieldDef[]
  /** The record to change, or null for a new one. */
  data: RecordData | null
  /** What a new record starts with, as far as it is known; fields left out are empty. */
  start?: RecordData
  submitLabel: string
  onSubmit: (data: RecordData) => Promise<unknown>
  onCancel?: () => void
  onDelete?: () => Promise<unknown>
}) {
  const schema = useMemo(() => schemaFor(fields), [fields])
  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<FormValues>({ defaultValues: toFormValues(fields, data ?? start ?? null), resolver: zodResolver(schema) as never })
  // What the other fields hold decides what some fields offer and whether they show.
  const values = useWatch({ control }) as FormSnapshot
  const { veranlagung, betrieb } = useBereiche(mandantId, useJahr())
  const context: FormContext = { veranlagung, betrieb }
  const [failure, setFailure] = useState<string | null>(null)
  const [confirmingDelete, setConfirmingDelete] = useState(false)
  const [deleting, setDeleting] = useState(false)

  const submit = handleSubmit(async (values) => {
    setFailure(null)
    try {
      await onSubmit(toRecordData(fields, values, context))
    } catch (error) {
      const fieldErrors = error instanceof ApiError ? error.fieldErrors : {}
      const known = Object.entries(fieldErrors).filter(([name]) => fields.some((field) => field.name === name))
      known.forEach(([name, messages]) => setError(name, { message: messages.join(' ') }))
      if (known.length === 0) {
        setFailure(errorText(error, 'Das konnte nicht gespeichert werden.'))
      }
    }
  })

  async function remove() {
    if (!onDelete) return
    setDeleting(true)
    setFailure(null)
    try {
      await onDelete()
    } catch (error) {
      setFailure(errorText(error, 'Das konnte nicht gelöscht werden.'))
      setConfirmingDelete(false)
      setDeleting(false)
    }
  }

  return (
    <form onSubmit={(event) => void submit(event)} noValidate>
      <div className="grid gap-4 sm:grid-cols-2">
        {fields
          .filter((field) => isShown(field, values, context))
          .map((field) => (
            <div key={field.name} className={cx(field.wide && 'sm:col-span-2')}>
              <FieldInput mandantId={mandantId} field={field} register={register} control={control} errors={errors} values={values} />
            </div>
          ))}
      </div>

      {failure ? (
        <Notice kind="error" className="mt-4">
          {failure}
        </Notice>
      ) : null}

      {confirmingDelete ? (
        <div className="mt-6 grid gap-3 rounded-control bg-danger-soft p-4">
          <p>Wirklich löschen? Das lässt sich nicht rückgängig machen; im Änderungsprotokoll bleibt der Eintrag sichtbar.</p>
          <div className="flex flex-wrap justify-end gap-2">
            <Button disabled={deleting} onClick={() => setConfirmingDelete(false)}>
              Abbrechen
            </Button>
            <Button variant="danger" disabled={deleting} onClick={() => void remove()}>
              {deleting ? 'Wird gelöscht …' : 'Löschen'}
            </Button>
          </div>
        </div>
      ) : (
        <div className="mt-6 flex flex-wrap items-center justify-between gap-2">
          <div>{onDelete ? <TextButton onClick={() => setConfirmingDelete(true)}>Löschen</TextButton> : null}</div>
          <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
            {onCancel ? <Button onClick={onCancel}>Abbrechen</Button> : null}
            <Button type="submit" variant="primary" disabled={isSubmitting || (data !== null && !isDirty)}>
              {isSubmitting ? 'Wird gespeichert …' : submitLabel}
            </Button>
          </div>
        </div>
      )}
    </form>
  )
}

function FieldInput({
  mandantId,
  field,
  register,
  control,
  errors,
  values,
}: {
  mandantId: string
  field: FieldDef
  register: UseFormRegister<FormValues>
  control: Control<FormValues>
  errors: FieldErrors<FormValues>
  values: FormSnapshot
}) {
  const error = errors[field.name]?.message as string | undefined
  const hint = field.unit ? [field.hint, `Angabe in ${field.unit}.`].filter(Boolean).join(' ') : field.hint

  switch (field.kind) {
    case 'money':
    case 'percent': {
      const Input = field.kind === 'money' ? MoneyField : PercentField
      return (
        <Controller
          control={control}
          name={field.name}
          render={({ field: input }) => (
            <Input
              label={field.label}
              hint={hint}
              error={error}
              value={typeof input.value === 'number' ? input.value : null}
              onValueChange={input.onChange}
              onBlur={input.onBlur}
              name={input.name}
              ref={input.ref}
            />
          )}
        />
      )
    }
    case 'zeilen':
      return <ZeilenInput field={field} control={control} errors={errors} values={values} />
    case 'steuerschluessel':
      return <SteuerschluesselInput field={field} control={control} error={error} values={values} />
    case 'kostenart':
      return <KostenartInput field={field} control={control} error={error} />
    case 'checkbox':
      return <CheckField label={field.label} hint={field.hint} {...register(field.name)} />
    case 'select':
      return (
        <SelectField label={field.label} hint={hint} error={error} {...register(field.name)}>
          <option value="">{field.required ? 'Bitte wählen' : (field.emptyLabel ?? 'Keine Angabe')}</option>
          {optionGroups(field.options ?? []).map(({ group, options }) => {
            const items = options.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))
            return group ? (
              <optgroup key={group} label={group}>
                {items}
              </optgroup>
            ) : (
              <Fragment key={options[0]?.value}>{items}</Fragment>
            )
          })}
        </SelectField>
      )
    case 'reference':
      return <ReferenceInput mandantId={mandantId} field={field} register={register} error={error} />
    case 'textarea':
      return <TextAreaField label={field.label} hint={hint} error={error} maxLength={field.maxLength} {...register(field.name)} />
    case 'lines':
      return <TextAreaField label={field.label} hint={hint} error={error} spellCheck={false} {...register(field.name)} />
    case 'kennzahlen':
      return <KennzahlenInput field={field} control={control} errors={errors} />
    case 'date':
      return <TextField label={field.label} type="date" hint={hint} error={error} {...register(field.name)} />
    case 'number':
    case 'integer':
      return (
        <TextField
          label={field.label}
          inputMode={field.kind === 'integer' ? 'numeric' : 'decimal'}
          className="text-right tabular-nums"
          hint={hint}
          error={error}
          autoComplete="off"
          {...register(field.name)}
        />
      )
    default:
      return (
        <TextField
          label={field.label}
          type={field.kind === 'email' ? 'email' : 'text'}
          hint={hint}
          error={error}
          placeholder={field.placeholder}
          maxLength={field.maxLength}
          autoComplete="off"
          spellCheck={field.kind === 'email' ? false : undefined}
          {...register(field.name)}
        />
      )
  }
}

const resourceByPath: Partial<Record<StammdatenPath, ResourceDef>> = {
  kategorien: resources.kategorien,
  standorte: resources.standorte,
  anlagen: resources.anlagen,
  personen: resources.personen,
  geschaeftspartner: resources.geschaeftspartner,
}

/** The rule sets from the server; empty while they load. */
function useRegelwerke(): { regelwerke: Regelwerk[]; isPending: boolean } {
  const { data, isPending } = useQuery(regelwerkeQuery)
  return { regelwerke: data ?? [], isPending }
}

/**
 * A Steuerschlüssel of the current year's rule set that fits Einnahmen or Ausgaben. A key the year
 * no longer has (one stored earlier) stays selectable, so that the record can be saved unchanged.
 */
function SteuerschluesselInput({ field, control, error, values }: { field: FieldDef; control: Control<FormValues>; error: string | undefined; values: FormSnapshot }) {
  const { regelwerke, isPending } = useRegelwerke()
  const jahr = new Date().getFullYear()
  const regelwerk = regelwerkFor(regelwerke, jahr)
  const seite = field.seite?.(values)
  const stored = typeof values[field.name] === 'string' ? (values[field.name] as string) : ''
  // Keys of the Eigenverbrauch only come with its transfer: never a default of a partner or a Vorlage.
  const options = (regelwerk?.steuerschluessel ?? []).filter((key) => (seite === undefined || key.art === seite) && (!key.nurFuerZeile || key.code === stored))
  const chosen = options.find((key) => key.code === stored)
  const unknown = stored !== '' && !chosen && regelwerk !== undefined
  const explanation = unknown
    ? `Diesen Schlüssel bietet das Regelwerk ${regelwerk.jahr}${seite ? ' für diese Art' : ''} nicht an. Er bleibt gespeichert, bis ein anderer gewählt wird.`
    : chosen?.erklaerung
  return (
    <Controller
      control={control}
      name={field.name}
      render={({ field: input }) => (
        <SelectField
          label={field.label}
          hint={explanation ?? field.hint}
          error={error}
          name={input.name}
          ref={input.ref}
          value={typeof input.value === 'string' ? input.value : ''}
          onChange={(event) => input.onChange(event.target.value)}
          onBlur={input.onBlur}
          disabled={isPending}
        >
          <option value="">{field.required ? 'Bitte wählen' : 'Keine Angabe'}</option>
          {options.map((key) => (
            <option key={key.code} value={key.code}>
              {key.label} ({key.code})
            </option>
          ))}
          {stored !== '' && !chosen ? (
            <option value={stored}>{regelwerk ? `${stored} (nicht in ${regelwerk.jahr})` : stored}</option>
          ) : null}
        </SelectField>
      )}
    />
  )
}

/** A general kind of cost that is not entered, from the rule sets; its hint shows below once chosen. */
function KostenartInput({ field, control, error }: { field: FieldDef; control: Control<FormValues>; error: string | undefined }) {
  const { regelwerke, isPending } = useRegelwerke()
  const codes = [...new Set(regelwerke.flatMap((regelwerk) => regelwerk.nichtAnsetzbareKostenarten.map((kostenart) => kostenart.code)))]
  const options = codes.flatMap((code) => kostenartFor(regelwerke, code) ?? [])
  return (
    <Controller
      control={control}
      name={field.name}
      render={({ field: input }) => {
        const value = typeof input.value === 'string' ? input.value : ''
        const chosen = options.find((kostenart) => kostenart.code === value)
        return (
          <SelectField
            label={field.label}
            hint={chosen ? chosen.hinweis : field.hint}
            error={error}
            name={input.name}
            ref={input.ref}
            value={value}
            onChange={(event) => input.onChange(event.target.value)}
            onBlur={input.onBlur}
            disabled={isPending}
          >
            <option value="">Eigene Kostenart (Grund als Hinweis)</option>
            {options.map((kostenart) => (
              <option key={kostenart.code} value={kostenart.code}>
                {kostenart.label}
              </option>
            ))}
            {value !== '' && !chosen && !isPending ? <option value={value}>{value}</option> : null}
          </SelectField>
        )
      }}
    />
  )
}

/** Rows of "year, line of the Einnahmen-Ausgaben-Rechnung", one per year, from the rule sets. */
function ZeilenInput({ field, control, errors, values }: { field: FieldDef; control: Control<FormValues>; errors: FieldErrors<FormValues>; values: FormSnapshot }) {
  const { regelwerke } = useRegelwerke()
  const seite = field.seite?.(values)
  const serverError = typeof errors[field.name]?.message === 'string' ? (errors[field.name]?.message as string) : undefined
  const rowErrors = errors[field.name] as unknown as Record<number, Partial<Record<keyof ZeileRow, { message?: string }>>> | undefined
  const jahre = regelwerke.map((regelwerk) => regelwerk.jahr).sort((a, b) => b - a)
  const selectClass = 'min-h-11 w-full rounded-control border border-line-strong bg-surface px-3'

  return (
    <Controller
      control={control}
      name={field.name}
      render={({ field: input }) => {
        const rows = (input.value as ZeileRow[] | undefined) ?? []
        const change = (index: number, patch: Partial<ZeileRow>) => input.onChange(rows.map((row, position) => (position === index ? { ...row, ...patch } : row)))
        const freeYear = jahre.find((jahr) => !rows.some((row) => row.jahr === String(jahr)))
        return (
          <fieldset className="grid gap-2">
            <legend className="mb-1.5 text-[0.9375rem] font-semibold">{field.label}</legend>
            {field.hint ? <p className="text-sm text-ink-muted">{field.hint}</p> : null}
            {rows.map((row, index) => {
              const regelwerk = regelwerke.find((candidate) => String(candidate.jahr) === row.jahr)
              const lines = (regelwerk?.auswertungszeilen ?? []).filter((line) => seite === undefined || line.art === seite)
              const chosen = lines.find((line) => line.code === row.zeile)
              const message = rowErrors?.[index]?.jahr?.message ?? rowErrors?.[index]?.zeile?.message
              return (
                <div key={index}>
                  <div className="grid grid-cols-[6rem_1fr_auto] items-center gap-2">
                    <select aria-label={`Jahr, Zeile ${index + 1}`} className={cx(selectClass, 'tabular-nums')} value={row.jahr} onChange={(event) => change(index, { jahr: event.target.value })}>
                      {row.jahr !== '' && !jahre.includes(Number(row.jahr)) ? <option value={row.jahr}>{row.jahr}</option> : null}
                      {jahre.map((jahr) => (
                        <option key={jahr} value={String(jahr)}>
                          {jahr}
                        </option>
                      ))}
                    </select>
                    <select aria-label={`Zeile der Auswertung für ${row.jahr}`} className={selectClass} value={row.zeile} onChange={(event) => change(index, { zeile: event.target.value })}>
                      <option value="">Bitte wählen</option>
                      {lines.map((line) => (
                        <option key={line.code} value={line.code}>
                          {line.label}
                        </option>
                      ))}
                      {row.zeile !== '' && !chosen ? <option value={row.zeile}>{row.zeile} (passt nicht)</option> : null}
                    </select>
                    <button
                      type="button"
                      aria-label={`Zeile für ${row.jahr} entfernen`}
                      className="grid size-11 place-items-center rounded-control text-ink-muted hover:bg-sunken hover:text-danger"
                      onClick={() => input.onChange(rows.filter((_, position) => position !== index))}
                    >
                      <Trash2 aria-hidden="true" className="size-5" />
                    </button>
                  </div>
                  {message ? (
                    <p className="mt-1 text-sm text-danger" role="alert">
                      {message}
                    </p>
                  ) : chosen ? (
                    <p className="mt-1 text-sm text-ink-muted">{chosen.erklaerung}</p>
                  ) : null}
                </div>
              )
            })}
            <div>
              <Button size="sm" disabled={freeYear === undefined} onClick={() => input.onChange([...rows, { jahr: String(freeYear), zeile: '' }])}>
                Jahr hinzufügen
              </Button>
            </div>
            {serverError ? (
              <p className="text-sm text-danger" role="alert">
                {serverError}
              </p>
            ) : null}
          </fieldset>
        )
      }}
    />
  )
}

/** Choice among the records of another kind in the same Mandant. */
function ReferenceInput({
  mandantId,
  field,
  register,
  error,
}: {
  mandantId: string
  field: FieldDef
  register: UseFormRegister<FormValues>
  error: string | undefined
}) {
  const path = field.reference!
  const { data: choices, isPending } = useQuery(stammdatenQuery(mandantId, path))
  const label = resourceByPath[path]?.label ?? ((data: RecordData) => String(data['name'] ?? ''))

  // The options must exist before the stored value can be selected, hence the key.
  return (
    <SelectField
      key={choices ? 'loaded' : 'loading'}
      label={field.label}
      hint={!isPending && choices?.length === 0 ? `Dafür muss zuerst ein Eintrag unter „${resourceByPath[path]?.title ?? path}“ angelegt werden.` : field.hint}
      error={error}
      {...register(field.name)}
    >
      <option value="">{field.required ? 'Bitte wählen' : 'Keine Angabe'}</option>
      {(choices ?? []).map((choice) => (
        <option key={choice.id} value={choice.id}>
          {label(choice.data)}
        </option>
      ))}
    </SelectField>
  )
}

/** Rows of "year, form, Kennzahl" that can be added and removed. */
function KennzahlenInput({ field, control, errors }: { field: FieldDef; control: Control<FormValues>; errors: FieldErrors<FormValues> }) {
  const serverError = typeof errors[field.name]?.message === 'string' ? (errors[field.name]?.message as string) : undefined
  const rowErrors = errors[field.name] as unknown as Record<number, Partial<Record<keyof KennzahlRow, { message?: string }>>> | undefined

  return (
    <Controller
      control={control}
      name={field.name}
      render={({ field: input }) => {
        const rows = (input.value as KennzahlRow[] | undefined) ?? []
        const change = (index: number, patch: Partial<KennzahlRow>) =>
          input.onChange(rows.map((row, position) => (position === index ? { ...row, ...patch } : row)))
        return (
          <fieldset className="grid gap-2">
            <legend className="mb-1.5 text-[0.9375rem] font-semibold">{field.label}</legend>
            <p className="text-sm text-ink-muted">In welche Kennzahl welches Formulars die Kategorie je Jahr fällt, zum Beispiel 2026, E 6a, 9040.</p>
            {rows.map((row, index) => {
              const message = rowErrors?.[index]?.jahr?.message ?? rowErrors?.[index]?.formular?.message ?? rowErrors?.[index]?.kennzahl?.message
              return (
                <div key={index}>
                  <div className="grid grid-cols-[5.5rem_1fr_1fr_auto] items-center gap-2">
                    <input
                      aria-label={`Jahr, Zeile ${index + 1}`}
                      inputMode="numeric"
                      maxLength={4}
                      placeholder="Jahr"
                      className="min-h-11 w-full rounded-control border border-line-strong bg-surface px-3 tabular-nums"
                      value={row.jahr}
                      onChange={(event) => change(index, { jahr: event.target.value })}
                    />
                    <input
                      aria-label={`Formular, Zeile ${index + 1}`}
                      maxLength={20}
                      placeholder="Formular"
                      className="min-h-11 w-full rounded-control border border-line-strong bg-surface px-3"
                      value={row.formular}
                      onChange={(event) => change(index, { formular: event.target.value })}
                    />
                    <input
                      aria-label={`Kennzahl, Zeile ${index + 1}`}
                      maxLength={10}
                      placeholder="Kennzahl"
                      className="min-h-11 w-full rounded-control border border-line-strong bg-surface px-3 tabular-nums"
                      value={row.kennzahl}
                      onChange={(event) => change(index, { kennzahl: event.target.value })}
                    />
                    <button
                      type="button"
                      aria-label={`Zeile ${index + 1} entfernen`}
                      className="grid size-11 place-items-center rounded-control text-ink-muted hover:bg-sunken hover:text-danger"
                      onClick={() => input.onChange(rows.filter((_, position) => position !== index))}
                    >
                      <Trash2 aria-hidden="true" className="size-5" />
                    </button>
                  </div>
                  {message ? (
                    <p className="mt-1 text-sm text-danger" role="alert">
                      {message}
                    </p>
                  ) : null}
                </div>
              )
            })}
            <div>
              <Button size="sm" onClick={() => input.onChange([...rows, { jahr: String(new Date().getFullYear()), formular: '', kennzahl: '' }])}>
                Zeile hinzufügen
              </Button>
            </div>
            {serverError ? (
              <p className="text-sm text-danger" role="alert">
                {serverError}
              </p>
            ) : null}
          </fieldset>
        )
      }}
    />
  )
}
