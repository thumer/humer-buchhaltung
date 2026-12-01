import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useDeferredValue } from 'react'
import { Controller, useWatch, type UseFormReturn } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import type { StoredRecord } from '../api/stammdaten.ts'
import { berechneProvision, vermittlungsfaelleKeys, type VermittlungsfallEingabe, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { TextButton } from '../ui/Button.tsx'
import { DateField, MoneyField, PercentField, SelectField, TextField } from '../ui/Field.tsx'
import { formatAmount, formatEuro, formatNumber } from '../ui/format.ts'
import { cx } from '../ui/cx.ts'
import { Card } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'

export const fallSchema = z
  .object({
    bezeichnung: z.string().trim().min(1, 'Bitte das Projekt nennen, zum Beispiel „PV-Dach Musterhof“.'),
    endkunde: z.string(),
    endkundeOrt: z.string(),
    stand: z.enum(['Beraten', 'AuftragErteilt']),
    auftraggeberId: z.string(),
    auftragsnummer: z.string(),
    auftragsdatum: z.string(),
    auftragssumme: z.number().nullable(),
    provisionssatzProzent: z.number().nullable(),
    vonHand: z.boolean(),
    provisionBetrag: z.number().nullable(),
    notiz: z.string(),
  })
  .superRefine((werte, context) => {
    if (werte.stand !== 'AuftragErteilt') return
    if (werte.auftraggeberId === '') {
      context.addIssue({
        code: 'custom',
        path: ['auftraggeberId'],
        message: 'Mit dem Auftrag steht fest, wer die Provision bezahlt: Bitte den Auftraggeber wählen.',
      })
    }
    if (werte.vonHand) {
      if (werte.provisionBetrag === null) {
        context.addIssue({
          code: 'custom',
          path: ['provisionBetrag'],
          message: 'Bitte den Betrag der Provision angeben, oder zum berechneten Betrag zurückkehren.',
        })
      }
      return
    }
    if (werte.auftragssumme === null) {
      context.addIssue({
        code: 'custom',
        path: ['auftragssumme'],
        message: 'Bitte die Auftragssumme ohne Umsatzsteuer angeben, zum Beispiel 20.000.',
      })
    }
    if (werte.provisionssatzProzent === null) {
      context.addIssue({
        code: 'custom',
        path: ['provisionssatzProzent'],
        message: 'Bitte den vereinbarten Satz angeben, zum Beispiel 3 oder 2,5.',
      })
    }
  })

export type FallWerte = z.infer<typeof fallSchema>

/** Where the server's field names land in the form. */
export const feldVomServer: Record<string, keyof FallWerte> = {
  bezeichnung: 'bezeichnung',
  endkunde: 'endkunde',
  endkundeOrt: 'endkundeOrt',
  stand: 'stand',
  auftraggeberId: 'auftraggeberId',
  auftragsnummer: 'auftragsnummer',
  auftragsdatum: 'auftragsdatum',
  auftragssumme: 'auftragssumme',
  provisionssatzProzent: 'provisionssatzProzent',
  provisionBetrag: 'provisionBetrag',
  notiz: 'notiz',
}

export function werteAus(fall: VermittlungsfallView | null, vorlage?: Partial<FallWerte>): FallWerte {
  return {
    bezeichnung: fall?.bezeichnung ?? '',
    endkunde: fall?.endkunde ?? '',
    endkundeOrt: fall?.endkundeOrt ?? '',
    stand: fall?.stand ?? 'Beraten',
    auftraggeberId: fall?.auftraggeberId ?? vorlage?.auftraggeberId ?? '',
    auftragsnummer: fall?.auftragsnummer ?? '',
    auftragsdatum: fall?.auftragsdatum ?? vorlage?.auftragsdatum ?? '',
    auftragssumme: fall?.auftragssumme ?? null,
    provisionssatzProzent: fall?.provisionssatzProzent ?? vorlage?.provisionssatzProzent ?? null,
    vonHand: fall?.provisionUeberschrieben ?? false,
    provisionBetrag: fall?.provisionUeberschrieben ? fall.provision : null,
    notiz: fall?.notiz ?? '',
    ...vorlage,
  }
}

/** What goes to the server. Order details stay as typed also for an advised case; the server keeps them. */
export function eingabeAusWerten(werte: FallWerte, version?: number): VermittlungsfallEingabe {
  const leer = (text: string) => (text.trim() === '' ? null : text.trim())
  return {
    bezeichnung: werte.bezeichnung.trim(),
    endkunde: leer(werte.endkunde),
    endkundeOrt: leer(werte.endkundeOrt),
    stand: werte.stand,
    auftraggeberId: leer(werte.auftraggeberId),
    auftragsnummer: leer(werte.auftragsnummer),
    auftragsdatum: leer(werte.auftragsdatum),
    auftragssumme: werte.auftragssumme,
    provisionssatzProzent: werte.provisionssatzProzent,
    provisionBetrag: werte.vonHand ? werte.provisionBetrag : null,
    notiz: leer(werte.notiz),
    version,
  }
}

/**
 * The fields of a case in the order a visit goes: project and end customer, then – once the order came through – the
 * installer, order and commission. `gesperrt`: the case is settled, only the note can change.
 */
export function FallFelder({
  form,
  mandantId,
  partner,
  gesperrt,
  autoFocus,
}: {
  form: UseFormReturn<FallWerte>
  mandantId: string
  partner: readonly StoredRecord[]
  gesperrt?: boolean
  autoFocus?: boolean
}) {
  const {
    register,
    control,
    formState: { errors },
  } = form
  const stand = useWatch({ control, name: 'stand' })

  return (
    <fieldset disabled={gesperrt} className="contents">
      <div className="grid gap-4">
        <TextField
          label="Projekt"
          autoComplete="off"
          autoFocus={autoFocus}
          placeholder="zum Beispiel PV-Dach Musterhof"
          error={errors.bezeichnung?.message}
          {...register('bezeichnung')}
        />
        <div className="grid items-start gap-4 sm:grid-cols-2">
          <TextField
            label="Endkunde"
            autoComplete="off"
            hint="Name der beratenen Person. Steht mit dem Ort in der Zeile der Rechnung an den Auftraggeber und in ihrem PDF; die Buchung nennt nur Projekt und Auftragsnummer."
            error={errors.endkunde?.message}
            {...register('endkunde')}
          />
          <TextField label="Ort des Endkunden" autoComplete="off" error={errors.endkundeOrt?.message} {...register('endkundeOrt')} />
        </div>

        <Controller
          control={control}
          name="stand"
          render={({ field }) => (
            <Segmented
              label="Stand"
              value={field.value}
              onValueChange={field.onChange}
              disabled={gesperrt}
              options={[
                { value: 'Beraten', label: 'Beraten' },
                { value: 'AuftragErteilt', label: 'Auftrag erteilt' },
              ]}
              hint={
                field.value === 'Beraten'
                  ? 'Noch kein Auftrag. Bestellt der Endkunde beim Anlagenbauer, hier „Auftrag erteilt“ wählen.'
                  : 'Der Endkunde hat beim Anlagenbauer bestellt: Dafür steht dem Vermittler die Provision zu.'
              }
            />
          )}
        />

        {stand === 'AuftragErteilt' ? (
          <>
            <div className="grid items-start gap-4 sm:grid-cols-2">
              <SelectField
                label="Auftraggeber"
                hint="Der Anlagenbauer, der die Provision bezahlt."
                error={errors.auftraggeberId?.message}
                {...register('auftraggeberId')}
              >
                <option value="">Bitte wählen …</option>
                {partner.map((eintrag) => (
                  <option key={eintrag.id} value={eintrag.id}>
                    {String(eintrag.data['name'] ?? '')}
                  </option>
                ))}
              </SelectField>
              <TextField
                label="Auftragsnummer"
                autoComplete="off"
                hint="Wie sie auf der Rechnung stehen soll."
                error={errors.auftragsnummer?.message}
                {...register('auftragsnummer')}
              />
            </div>
            <div className="grid items-start gap-4 sm:grid-cols-[11rem_minmax(0,1fr)_9rem]">
              <DateField label="Auftragsdatum" error={errors.auftragsdatum?.message} {...register('auftragsdatum')} />
              <Controller
                control={control}
                name="auftragssumme"
                render={({ field }) => (
                  <MoneyField
                    label="Auftragssumme netto"
                    hint="Ohne Umsatzsteuer, wie im Auftrag."
                    allowNegative={false}
                    value={field.value}
                    onValueChange={field.onChange}
                    onBlur={field.onBlur}
                    name={field.name}
                    ref={field.ref}
                    error={errors.auftragssumme?.message}
                  />
                )}
              />
              <Controller
                control={control}
                name="provisionssatzProzent"
                render={({ field }) => (
                  <PercentField
                    label="Provisionssatz"
                    value={field.value}
                    onValueChange={field.onChange}
                    onBlur={field.onBlur}
                    name={field.name}
                    ref={field.ref}
                    error={errors.provisionssatzProzent?.message}
                  />
                )}
              />
            </div>
            <Provisionsrechner form={form} mandantId={mandantId} gesperrt={gesperrt} />
          </>
        ) : null}
      </div>
    </fieldset>
  )
}

/**
 * The commission as the server calculates it while typing, large: „20.000,00 € × 3 % = 600,00 €“. Another amount can be
 * set; it is then marked „von Hand gesetzt“, with the way back to the calculated one.
 */
function Provisionsrechner({ form, mandantId, gesperrt }: { form: UseFormReturn<FallWerte>; mandantId: string; gesperrt?: boolean }) {
  const {
    control,
    setValue,
    setFocus,
    formState: { errors },
  } = form
  const [summe, satz, vonHand, betrag] = useWatch({
    control,
    name: ['auftragssumme', 'provisionssatzProzent', 'vonHand', 'provisionBetrag'],
  })
  const frage = useDeferredValue({
    auftragssumme: summe,
    provisionssatzProzent: satz,
    provisionBetrag: vonHand ? betrag : null,
  })
  // Each answer keeps the question it answers, so that the equation never pairs a new rate with an old amount.
  const ergebnis = useQuery({
    queryKey: [...vermittlungsfaelleKeys.all(mandantId), 'provision', frage],
    queryFn: async ({ signal }) => ({ frage, antwort: await berechneProvision(mandantId, frage, signal) }),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
    retry: false,
  })
  const daten = ergebnis.data?.antwort
  const gefragt = ergebnis.data?.frage
  // Typing ahead of the answer: the last answer stays, greyed, until the new one is there.
  const veraltet =
    ergebnis.isPlaceholderData || summe !== frage.auftragssumme || satz !== frage.provisionssatzProzent || (vonHand ? betrag : null) !== frage.provisionBetrag
  const fehler = ergebnis.error instanceof ApiError ? ergebnis.error : null

  return (
    <Card className="px-5 py-4">
      <p className="text-[0.9375rem] text-ink-muted">Provision{veraltet ? <span className="sr-only">, wird gerechnet</span> : null}</p>
      <p
        aria-live="polite"
        aria-busy={veraltet}
        className={cx('mt-1 text-2xl leading-tight font-semibold tracking-tight tabular-nums transition-opacity sm:text-3xl', veraltet && 'opacity-40')}
      >
        {daten?.betrag !== null && daten?.betrag !== undefined ? (
          vonHand ? (
            <>{formatEuro(daten.betrag)}</>
          ) : gefragt?.auftragssumme != null && gefragt.provisionssatzProzent != null ? (
            <>
              <span className="font-medium text-ink-muted">
                {formatAmount(gefragt.auftragssumme)} € × {formatNumber(gefragt.provisionssatzProzent)} % ={' '}
              </span>
              <span className="whitespace-nowrap">{formatEuro(daten.betrag)}</span>
            </>
          ) : (
            formatEuro(daten.betrag)
          )
        ) : (
          <span className="text-xl font-medium text-ink-muted">Auftragssumme und Satz eintragen</span>
        )}
      </p>
      {fehler ? (
        <p className="mt-2 text-sm text-danger" role="alert">
          {Object.values(fehler.fieldErrors).flat().join(' ') || fehler.message}
        </p>
      ) : null}

      {vonHand ? (
        <div className="mt-4 grid gap-3">
          <p className="text-sm font-semibold text-warning">
            Von Hand gesetzt
            {daten?.berechnet !== null && daten?.berechnet !== undefined ? ` – berechnet wären ${formatEuro(daten.berechnet)}` : ''}.
          </p>
          <div className="sm:max-w-56">
            <Controller
              control={control}
              name="provisionBetrag"
              render={({ field }) => (
                <MoneyField
                  label="Provision laut Vereinbarung"
                  allowNegative={false}
                  value={field.value}
                  onValueChange={field.onChange}
                  onBlur={field.onBlur}
                  name={field.name}
                  ref={field.ref}
                  error={errors.provisionBetrag?.message}
                />
              )}
            />
          </div>
          {gesperrt ? null : (
            <TextButton
              className="justify-self-start"
              onClick={() => {
                setValue('vonHand', false, { shouldDirty: true })
                setValue('provisionBetrag', null, { shouldDirty: true })
                // The button goes away; the focus stays near, on the rate the calculation uses.
                requestAnimationFrame(() => setFocus('provisionssatzProzent'))
              }}
            >
              Zurück zum berechneten Betrag
            </TextButton>
          )}
        </div>
      ) : gesperrt ? null : (
        <TextButton
          className="mt-3"
          onClick={() => {
            setValue('vonHand', true, { shouldDirty: true })
            setValue('provisionBetrag', daten?.betrag ?? null, { shouldDirty: true })
            requestAnimationFrame(() => setFocus('provisionBetrag', { shouldSelect: true }))
          }}
        >
          Anderen Betrag festsetzen …
        </TextButton>
      )}
    </Card>
  )
}
