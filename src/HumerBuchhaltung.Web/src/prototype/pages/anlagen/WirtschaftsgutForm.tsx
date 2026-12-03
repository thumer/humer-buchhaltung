import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'
import { useCreateWirtschaftsgut, useUpdateWirtschaftsgut, type WirtschaftsgutInput, type WirtschaftsgutStand } from '../../../api/anlagenverzeichnis.ts'
import { ApiError } from '../../../api/client.ts'
import { errorText } from '../../../api/queries.ts'
import { stammdatenQuery } from '../../../api/stammdaten.ts'
import type { VeranlagungZeile } from '../../../api/veranlagung.ts'
import { useBereiche } from '../../../app/bereiche.ts'
import { useJahr } from '../../../app/mandantContext.ts'
import { anschaffungskostenText, useVorsteuerabzug } from '../../../auswertung/vorsteuerabzug.ts'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { DateField, MoneyField, PercentField, SelectField, TextAreaField, TextField } from '../../../ui/Field.tsx'
import { Segmented } from '../../../ui/Segmented.tsx'
import { arbeitsmittelZeilen, zeileName } from '../../../veranlagung/texte.ts'

/** The day before these books begin: what was there before comes in with its book value of that day. */
export const uebernahmeStichtag = '2025-12-31'

export type Herkunft = 'angeschafft' | 'uebernommen'

const required = 'Bitte ausfüllen.'

/** The checks; `nurArbeitsmittel` (a private person without a business) only changes the words about the takeover. */
const schemaFuer = (nurArbeitsmittel: boolean) =>
  z
    .object({
      bezeichnung: z.string().trim().min(1, required),
      herkunft: z.enum(['angeschafft', 'uebernommen']),
      inbetriebnahme: z.string().min(1, 'Bitte den Tag angeben, an dem es in Betrieb ging.'),
      anschaffungsdatum: z.string(),
      anschaffungskosten: z.number().nullable(),
      nutzungsdauerJahre: z.string().regex(/^\s*\d{1,3}\s*$/, 'Bitte die Nutzungsdauer in ganzen Jahren angeben, zum Beispiel 20.'),
      stichtag: z.string(),
      buchwert: z.number().nullable(),
      technischeAnlageId: z.string(),
      lieferantId: z.string(),
      note: z.string(),
      veranlagungZeile: z.string(),
      privatanteilProzent: z.number().nullable(),
    })
    .superRefine((values, context) => {
      if (values.anschaffungskosten === null || values.anschaffungskosten <= 0) {
        context.addIssue({ code: 'custom', path: ['anschaffungskosten'], message: 'Bitte die Anschaffungskosten angeben, mehr als 0 €.' })
      }
      if (values.herkunft === 'uebernommen' && values.stichtag === '') {
        context.addIssue({
          code: 'custom',
          path: ['stichtag'],
          message: nurArbeitsmittel ? 'Bitte den Stichtag angeben, den 31.12. des letzten Jahres, das schon veranlagt ist.' : 'Bitte den Stichtag angeben, für diese Bücher den 31.12.2025.',
        })
      }
      if (values.herkunft === 'uebernommen' && values.buchwert === null) {
        context.addIssue({
          code: 'custom',
          path: ['buchwert'],
          message: nurArbeitsmittel ? 'Bitte den Buchwert am Stichtag angeben.' : 'Bitte den Buchwert am Stichtag laut bisherigem Anlagenverzeichnis angeben.',
        })
      }
      if (values.herkunft === 'uebernommen' && values.veranlagungZeile === 'ErgonomischesMobiliar') {
        context.addIssue({
          code: 'custom',
          path: ['veranlagungZeile'],
          message: 'Mobiliar wird nicht abgeschrieben und lässt sich daher nicht übernehmen. Was aus früheren Jahren offen ist, bitte in den Einstellungen der Veranlagung als Vortrag eintragen.',
        })
      }
      if (values.privatanteilProzent !== null && values.privatanteilProzent > 100) {
        context.addIssue({ code: 'custom', path: ['privatanteilProzent'], message: 'Bitte höchstens 100 % angeben.' })
      }
    })

const schema = schemaFuer(false)
const schemaArbeitsmittel = schemaFuer(true)

type Werte = z.infer<typeof schema>

/** Where the server's field names land in this form. */
const feldVomServer: Record<string, keyof Werte> = {
  bezeichnung: 'bezeichnung',
  inbetriebnahme: 'inbetriebnahme',
  anschaffungsdatum: 'anschaffungsdatum',
  anschaffungskosten: 'anschaffungskosten',
  nutzungsdauerJahre: 'nutzungsdauerJahre',
  'uebernahme.stichtag': 'stichtag',
  'uebernahme.buchwert': 'buchwert',
  technischeAnlageId: 'technischeAnlageId',
  lieferantId: 'lieferantId',
  note: 'note',
  veranlagungZeile: 'veranlagungZeile',
  privatanteilProzent: 'privatanteilProzent',
}

function werteAus(stand: WirtschaftsgutStand | null, herkunft: Herkunft): Werte {
  const data = stand?.data
  return {
    bezeichnung: data?.bezeichnung ?? '',
    herkunft: data ? (data.uebernahme ? 'uebernommen' : 'angeschafft') : herkunft,
    inbetriebnahme: data?.inbetriebnahme ?? '',
    anschaffungsdatum: data?.anschaffungsdatum ?? '',
    anschaffungskosten: data?.anschaffungskosten ?? null,
    nutzungsdauerJahre: data?.nutzungsdauerJahre ? String(data.nutzungsdauerJahre) : '',
    stichtag: data?.uebernahme?.stichtag ?? uebernahmeStichtag,
    buchwert: data?.uebernahme?.buchwert ?? null,
    technischeAnlageId: data?.technischeAnlageId ?? '',
    lieferantId: data?.lieferantId ?? '',
    note: data?.note ?? '',
    veranlagungZeile: data?.veranlagungZeile ?? '',
    // The server stores no private share as 0; the field shows it empty, as it was entered.
    privatanteilProzent: data?.privatanteilProzent || null,
  }
}

/** Work equipment of an Arbeitnehmerveranlagung counts with what it cost on the invoice: there is no Vorsteuer to deduct. */
const arbeitsmittelKosten = {
  label: 'Anschaffungskosten brutto',
  hint: 'Mit Umsatzsteuer, wie auf der Rechnung: Bei der Arbeitnehmerveranlagung gibt es keinen Vorsteuerabzug.',
}

/** What the chosen line means for the amount; the server calculates it. */
function zeileHinweis(zeile: string): string {
  switch (zeile) {
    case '':
      return 'Ohne Zeile zählt es in der Arbeitnehmerveranlagung nicht.'
    case 'ErgonomischesMobiliar':
      return 'Wird nicht abgeschrieben: Bei Telearbeit zählt es im Jahr der Inbetriebnahme bis zum Höchstbetrag, der Rest in den Folgejahren.'
    default:
      return 'Zählt mit der Abschreibung des Jahres; geringwertige Arbeitsmittel ganz im Jahr der Inbetriebnahme.'
  }
}

function eingabeAus(werte: Werte, bisher: WirtschaftsgutStand | null): WirtschaftsgutInput {
  const leer = (text: string) => (text.trim() === '' ? null : text.trim())
  return {
    bezeichnung: werte.bezeichnung.trim(),
    technischeAnlageId: leer(werte.technischeAnlageId),
    lieferantId: leer(werte.lieferantId),
    anschaffungsdatum: leer(werte.anschaffungsdatum),
    inbetriebnahme: werte.inbetriebnahme,
    anschaffungskosten: werte.anschaffungskosten,
    nutzungsdauerJahre: Number(werte.nutzungsdauerJahre.trim()),
    // The Buchung of the purchase is not chosen here; a change keeps the one it has.
    buchungId: bisher?.data.buchungId ?? null,
    uebernahme: werte.herkunft === 'uebernommen' ? { stichtag: leer(werte.stichtag), buchwert: werte.buchwert } : null,
    note: leer(werte.note),
    // Kept as they are where the fields do not show, so that a change in a business keeps them.
    veranlagungZeile: werte.veranlagungZeile === '' ? null : (werte.veranlagungZeile as VeranlagungZeile),
    // The private share belongs to a line; without one the server refuses it.
    privatanteilProzent: werte.veranlagungZeile === '' ? null : werte.privatanteilProzent,
  }
}

/**
 * Entering a Wirtschaftsgut, taking one over from earlier books, or correcting one, in a dialog
 * with two columns like the forms of the master data. „Herkunft“ decides whether a book value of
 * the 31.12.2025 is asked for. Nothing is calculated here: after saving, the plan shows what the
 * server calculated, and a book value that differs from the plan says so there.
 */
export function WirtschaftsgutForm({
  mandantId,
  stand,
  herkunft = 'angeschafft',
  onSaved,
  onDelete,
  onClose,
}: {
  mandantId: string
  /** The Wirtschaftsgut to change, or null for a new one. */
  stand: WirtschaftsgutStand | null
  /** For a new one: bought in these books, or taken over. */
  herkunft?: Herkunft
  onSaved: (saved: WirtschaftsgutStand, before: WirtschaftsgutStand | null) => void
  /** Offered for an existing one; undone with „Rückgängig“ instead of a question beforehand. */
  onDelete?: () => void
  onClose: () => void
}) {
  const create = useCreateWirtschaftsgut(mandantId)
  const update = useUpdateWirtschaftsgut(mandantId)
  const anlagen = useQuery(stammdatenQuery(mandantId, 'anlagen'))
  const partner = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const [fehler, setFehler] = useState<string | null>(null)
  const gewaehltesJahr = useJahr()
  const bereiche = useBereiche(mandantId, gewaehltesJahr)
  // A Privatperson without a business keeps work equipment here: gross, no Vorsteuer, no technical plant.
  const nurArbeitsmittel = bereiche.veranlagung && !bereiche.betrieb
  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<Werte>({ defaultValues: werteAus(stand, herkunft), resolver: zodResolver(nurArbeitsmittel ? schemaArbeitsmittel : schema) })
  const gewaehlt = useWatch({ control, name: 'herkunft' })
  // Net only where the Vorsteuer is deducted: the year of the purchase, else the chosen one, as the server counts it.
  const angeschafft = useWatch({ control, name: 'anschaffungsdatum' })
  const vorsteuerabzug = useVorsteuerabzug(mandantId, /^\d{4}-/.test(angeschafft) ? Number(angeschafft.slice(0, 4)) : gewaehltesJahr)
  const kosten = nurArbeitsmittel ? arbeitsmittelKosten : anschaffungskostenText(vorsteuerabzug)
  const zeile = useWatch({ control, name: 'veranlagungZeile' })
  const mitVeranlagung = bereiche.veranlagung || Boolean(stand?.data.veranlagungZeile)
  const mitAnlage = !nurArbeitsmittel || Boolean(stand?.data.technischeAnlageId) || (anlagen.data?.length ?? 0) > 0

  const lieferanten = (partner.data ?? []).filter((entry) => entry.data['isSupplier'] === true || entry.id === stand?.data.lieferantId)
  const titel = stand
    ? `${stand.data.bezeichnung ?? (nurArbeitsmittel ? 'Arbeitsmittel' : 'Wirtschaftsgut')} ändern`
    : herkunft === 'uebernommen'
      ? 'Bestand übernehmen'
      : nurArbeitsmittel
        ? 'Arbeitsmittel erfassen'
        : 'Wirtschaftsgut erfassen'

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    const eingabe = eingabeAus(werte, stand)
    try {
      const saved = stand
        ? await update.mutateAsync({ id: stand.id, version: stand.version, data: eingabe })
        : await create.mutateAsync(eingabe)
      onSaved(saved, stand)
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      const zugeordnet = Object.entries(felder).filter(([name]) => feldVomServer[name])
      zugeordnet.forEach(([name, messages]) => setError(feldVomServer[name]!, { message: messages.join(' ') }))
      const uebrig = Object.entries(felder).filter(([name]) => !feldVomServer[name])
      if (zugeordnet.length === 0 || uebrig.length > 0) {
        setFehler(uebrig.length > 0 ? uebrig.flatMap(([, messages]) => messages).join(' ') : errorText(error, 'Das konnte nicht gespeichert werden.'))
      }
    }
  })

  return (
    <Dialog title={titel} size="lg" onClose={onClose}>
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        {/* Typing starts in the first field, not on the close button of the dialog. */}
        <TextField
          label="Bezeichnung"
          autoComplete="off"
          autoFocus
          error={errors.bezeichnung?.message}
          placeholder={nurArbeitsmittel ? 'zum Beispiel Notebook' : 'zum Beispiel Wechselrichter 15 kW'}
          {...register('bezeichnung')}
        />

        <Controller
          control={control}
          name="herkunft"
          render={({ field }) => (
            <Segmented<Herkunft>
              label="Herkunft"
              value={field.value}
              onValueChange={field.onChange}
              options={[
                { value: 'angeschafft', label: 'Hier angeschafft' },
                { value: 'uebernommen', label: 'Übernommen' },
              ]}
              hint={
                nurArbeitsmittel
                  ? field.value === 'uebernommen'
                    ? 'Schon früher gekauft und in einer Veranlagung abgeschrieben: Es kommt mit seinem Buchwert zu einem 31.12. herein, ohne die alten Belege.'
                    : 'Hier mit seinem Beleg erfasst; abgeschrieben wird ab dem Jahr der Inbetriebnahme.'
                  : field.value === 'uebernommen'
                    ? 'Vor dem Beginn dieser Bücher angeschafft: Es kommt mit seinem Buchwert vom 31.12.2025 herein, ohne die alten Belege.'
                    : 'In diesen Büchern gekauft; die Anschaffungskosten sind der Zugang im Jahr der Inbetriebnahme.'
              }
            />
          )}
        />

        <div className="grid gap-4 sm:grid-cols-2">
          <DateField
            label="In Betrieb seit"
            error={errors.inbetriebnahme?.message}
            hint="Ab diesem Jahr wird abgeschrieben; ab Juli zählt im ersten Jahr die Hälfte."
            {...register('inbetriebnahme')}
          />
          <DateField label="Angeschafft am" error={errors.anschaffungsdatum?.message} hint="Freiwillig; Tag der Lieferung oder Rechnung." {...register('anschaffungsdatum')} />
          <Controller
            control={control}
            name="anschaffungskosten"
            render={({ field }) => (
              <MoneyField
                label={kosten.label}
                allowNegative={false}
                value={field.value}
                onValueChange={field.onChange}
                onBlur={field.onBlur}
                name={field.name}
                ref={field.ref}
                error={errors.anschaffungskosten?.message}
                hint={kosten.hint}
              />
            )}
          />
          <TextField
            label="Nutzungsdauer in Jahren"
            inputMode="numeric"
            autoComplete="off"
            className="text-right tabular-nums"
            error={errors.nutzungsdauerJahre?.message}
            hint={nurArbeitsmittel ? 'So lange wird abgeschrieben, zum Beispiel 3 bei einem Notebook.' : 'So lange wird abgeschrieben, zum Beispiel 20 bei einer PV-Anlage.'}
            {...register('nutzungsdauerJahre')}
          />
        </div>

        {mitVeranlagung ? (
          <fieldset className="grid gap-4 rounded-card border border-line p-4 sm:grid-cols-2">
            <legend className="px-1 text-[0.9375rem] font-semibold">Arbeitnehmerveranlagung</legend>
            <SelectField label="Zeile der Veranlagung" error={errors.veranlagungZeile?.message} hint={zeileHinweis(zeile)} {...register('veranlagungZeile')}>
              <option value="">Keine – zählt nicht</option>
              {arbeitsmittelZeilen.map((code) => (
                <option key={code} value={code}>
                  {zeileName(code)}
                </option>
              ))}
            </SelectField>
            {zeile !== '' ? (
              <Controller
                control={control}
                name="privatanteilProzent"
                render={({ field }) => (
                  <PercentField
                    label="Privatanteil in %"
                    value={field.value}
                    onValueChange={field.onChange}
                    onBlur={field.onBlur}
                    name={field.name}
                    ref={field.ref}
                    error={errors.privatanteilProzent?.message}
                    hint="Der Teil, der privat genutzt wird; er zählt nicht als Werbungskosten. Leer, wenn es nur beruflich genutzt wird."
                  />
                )}
              />
            ) : null}
          </fieldset>
        ) : null}

        {gewaehlt === 'uebernommen' ? (
          <fieldset className="grid gap-4 rounded-card border border-line p-4 sm:grid-cols-2">
            <legend className="px-1 text-[0.9375rem] font-semibold">Übernahme</legend>
            <DateField
              label="Stichtag"
              error={errors.stichtag?.message}
              hint={nurArbeitsmittel ? 'Immer ein 31.12.: das Ende des letzten Jahres, das schon veranlagt ist.' : 'Immer ein 31.12.; für diese Bücher der 31.12.2025.'}
              {...register('stichtag')}
            />
            <Controller
              control={control}
              name="buchwert"
              render={({ field }) => (
                <MoneyField
                  label="Buchwert am Stichtag"
                  allowNegative={false}
                  value={field.value}
                  onValueChange={field.onChange}
                  onBlur={field.onBlur}
                  name={field.name}
                  ref={field.ref}
                  error={errors.buchwert?.message}
                  hint={
                    nurArbeitsmittel
                      ? 'Anschaffungskosten weniger der Abschreibung, die bisher in den Veranlagungen abgesetzt wurde. Weicht er vom Plan ab, zeigt der Plan den Unterschied.'
                      : 'Laut bisherigem Anlagenverzeichnis. Weicht er vom Plan ab, zeigt der Plan den Unterschied.'
                  }
                />
              )}
            />
          </fieldset>
        ) : null}

        <div className="grid gap-4 sm:grid-cols-2">
          {/* A Privatperson without a technical plant is not asked for one. */}
          {mitAnlage ? (
            <SelectField
              key={anlagen.data ? 'anlagen' : 'anlagen-laden'}
              label="Technische Anlage"
              error={errors.technischeAnlageId?.message}
              hint={anlagen.data?.length === 0 ? 'Noch keine technische Anlage in den Stammdaten.' : 'Wozu es gehört.'}
              {...register('technischeAnlageId')}
            >
              <option value="">Keiner Anlage zugeordnet</option>
              {(anlagen.data ?? []).map((anlage) => (
                <option key={anlage.id} value={anlage.id}>
                  {String(anlage.data['name'] ?? '')}
                </option>
              ))}
            </SelectField>
          ) : null}
          <SelectField
            key={partner.data ? 'partner' : 'partner-laden'}
            label="Lieferant"
            error={errors.lieferantId?.message}
            hint={partner.data && lieferanten.length === 0 ? 'Noch kein Lieferant in den Stammdaten.' : undefined}
            {...register('lieferantId')}
          >
            <option value="">Unbekannt</option>
            {lieferanten.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {String(entry.data['name'] ?? '')}
              </option>
            ))}
          </SelectField>
        </div>

        <TextAreaField label="Notiz" rows={2} error={errors.note?.message} {...register('note')} />

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className={cx('mt-1 items-center', onDelete && 'sm:justify-between')}>
          {onDelete ? (
            <TextButton className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center" onClick={onDelete} disabled={isSubmitting}>
              Löschen
            </TextButton>
          ) : null}
          <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
            <Button onClick={onClose} disabled={isSubmitting}>
              Abbrechen
            </Button>
            <Button type="submit" variant="primary" disabled={isSubmitting || (stand !== null && !isDirty)}>
              {isSubmitting ? 'Wird gespeichert …' : stand ? 'Speichern' : gewaehlt === 'uebernommen' ? 'Übernehmen' : 'Erfassen'}
            </Button>
          </div>
        </DialogActions>
      </form>
    </Dialog>
  )
}
