import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useMemo, useState } from 'react'
import { Controller, useForm, type Control, type FieldErrors, type UseFormRegister } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { stammdatenQuery, type RecordData, type StammdatenPath } from '../api/stammdaten.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import type { FieldDef, ResourceDef } from './resources.ts'
import * as resources from './resources.ts'

/** What the form holds while it is being filled in: text, ticks, and rows of Kennzahlen. */
type FormValue = string | boolean | KennzahlRow[]
type FormValues = Record<string, FormValue>

interface KennzahlRow {
  jahr: string
  formular: string
  kennzahl: string
}

const required = 'Bitte ausfüllen.'

/** Accepts "19,89" as well as "19.89". */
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
      case 'number':
        values[field.name] = typeof value === 'number' ? String(value).replace('.', ',') : ''
        break
      default:
        values[field.name] = value === null || value === undefined ? (data ? '' : typeof field.initial === 'string' ? field.initial : '') : String(value)
    }
  }
  return values
}

/** From what the form holds to what the server expects. Empty text means "no value". */
function toRecordData(fields: FieldDef[], values: FormValues): RecordData {
  const data: RecordData = {}
  for (const field of fields) {
    const value = values[field.name]
    switch (field.kind) {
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
  submitLabel,
  onSubmit,
  onCancel,
  onDelete,
}: {
  mandantId: string
  fields: FieldDef[]
  /** The record to change, or null for a new one. */
  data: RecordData | null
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
  } = useForm<FormValues>({ defaultValues: toFormValues(fields, data), resolver: zodResolver(schema) as never })
  const [failure, setFailure] = useState<string | null>(null)
  const [confirmingDelete, setConfirmingDelete] = useState(false)
  const [deleting, setDeleting] = useState(false)

  const submit = handleSubmit(async (values) => {
    setFailure(null)
    try {
      await onSubmit(toRecordData(fields, values))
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
        {fields.map((field) => (
          <div key={field.name} className={cx(field.wide && 'sm:col-span-2')}>
            <FieldInput mandantId={mandantId} field={field} register={register} control={control} errors={errors} />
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
}: {
  mandantId: string
  field: FieldDef
  register: UseFormRegister<FormValues>
  control: Control<FormValues>
  errors: FieldErrors<FormValues>
}) {
  const error = errors[field.name]?.message as string | undefined
  const hint = field.unit ? [field.hint, `Angabe in ${field.unit}.`].filter(Boolean).join(' ') : field.hint

  switch (field.kind) {
    case 'checkbox':
      return <CheckField label={field.label} hint={field.hint} {...register(field.name)} />
    case 'select':
      return (
        <SelectField label={field.label} hint={hint} error={error} {...register(field.name)}>
          <option value="">{field.required ? 'Bitte wählen' : 'Keine Angabe'}</option>
          {(field.options ?? []).map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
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
