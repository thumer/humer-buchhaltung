import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Controller, useForm, type FieldValues, type Path, type UseFormSetError } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  useCreateVeranlagungEinreichung,
  useSetVeranlagungEinstellungen,
  useZuruecknehmenVeranlagungEinreichung,
  veranlagungKeys,
  type VeranlagungEinreichung,
  type VeranlagungView,
} from '../api/veranlagung.ts'
import { heute } from '../rechnungen/texte.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, DateField, MoneyField, TextAreaField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { vortragHerkunft } from './texte.ts'

// The three dialogs of the Veranlagung page: marking a year as filed (or a Berichtigung), taking an Einreichung back,
// and the settings of the year. Each sends what was typed; the server checks and answers per field.

/** A refusal that a reload settles: changed meanwhile (409) or gone (404). */
const veraltet = (error: unknown) => error instanceof ApiError && (error.status === 409 || error.status === 404)

/**
 * Puts the server's sentences at their fields, the first one focused, and returns what no field shows: the server's
 * sentence of the whole refusal, or the sentences of fields this form does not have.
 */
function feldfehler<Werte extends FieldValues>(error: unknown, felder: readonly Path<Werte>[], setError: UseFormSetError<Werte>, fallback: string): string | null {
  const fehler = error instanceof ApiError ? error.fieldErrors : {}
  const bekannt = Object.entries(fehler).filter(([name]) => felder.includes(name as Path<Werte>))
  bekannt.forEach(([name, saetze], index) => setError(name as Path<Werte>, { message: saetze.join(' ') }, { shouldFocus: index === 0 }))
  const uebrig = Object.entries(fehler).filter(([name]) => !felder.includes(name as Path<Werte>))
  if (uebrig.length > 0) return uebrig.flatMap(([, saetze]) => saetze).join(' ')
  return bekannt.length > 0 ? null : errorText(error, fallback)
}

/** The message of a refusal at the end of a dialog; after 409 or 404 with the way to the current state. */
function Ablehnung({ text, mitNeuLaden, onNeuLaden }: { text: string; mitNeuLaden: boolean; onNeuLaden: () => void }) {
  return (
    <Notice kind="error">
      {text}
      {mitNeuLaden ? (
        <>
          {' '}
          <TextButton onClick={onNeuLaden}>Schließen und neu laden</TextButton>
        </>
      ) : null}
    </Notice>
  )
}

function useNeuLaden(mandantId: string, onClose: () => void) {
  const queryClient = useQueryClient()
  return () => {
    void queryClient.invalidateQueries({ queryKey: veranlagungKeys.all(mandantId) })
    onClose()
  }
}

const einreichenSchema = z.object({ datum: z.string().min(1, 'Bitte den Tag angeben, an dem in FinanzOnline eingereicht wurde.') })

/**
 * Marks the year as filed in FinanzOnline, or – with `berichtigt` – enters a Berichtigung of the valid Einreichung. The
 * figures as calculated now are recorded; nothing is sent anywhere.
 */
export function EinreichenDialog({
  mandantId,
  jahr,
  berichtigt,
  onDone,
  onClose,
}: {
  mandantId: string
  jahr: number
  /** The valid Einreichung a Berichtigung replaces; null to mark the year as filed. */
  berichtigt: VeranlagungEinreichung | null
  onDone: (einreichung: VeranlagungEinreichung) => void
  onClose: () => void
}) {
  const create = useCreateVeranlagungEinreichung(mandantId)
  const neuLaden = useNeuLaden(mandantId, onClose)
  const [fehler, setFehler] = useState<{ text: string; veraltet: boolean } | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof einreichenSchema>>({ defaultValues: { datum: heute() }, resolver: zodResolver(einreichenSchema) })

  const speichern = handleSubmit(async ({ datum }) => {
    setFehler(null)
    try {
      onDone(await create.mutateAsync({ jahr, datum, berichtigtEinreichungId: berichtigt?.id ?? null }))
    } catch (error) {
      const text = feldfehler(error, ['datum'], setError, 'Das konnte nicht gespeichert werden.')
      if (text) setFehler({ text, veraltet: veraltet(error) })
    }
  })

  return (
    <Dialog
      title={berichtigt ? `Berichtigung ${jahr} eintragen` : `Veranlagung ${jahr} als eingereicht markieren`}
      description={
        berichtigt
          ? `Für eine Berichtigung, die in FinanzOnline eingereicht wurde. Sie ersetzt die Einreichung vom ${formatDate(berichtigt.eingereichtAm)}; die bleibt in der Liste der Einreichungen.`
          : 'Nachdem die Erklärung in FinanzOnline abgeschickt ist. Die Anwendung reicht selbst nichts ein.'
      }
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <DateField label="Tag der Einreichung" autoFocus error={errors.datum?.message} hint={`Nach dem Jahr ${jahr}, nicht in der Zukunft.`} {...register('datum')} />
        <p className="max-w-prose text-ink-muted">
          Festgehalten werden die Beträge, wie sie jetzt gerechnet sind: je Zeile, was einzutragen ist, dazu die Lohnzettel und der Mobiliar-Vortrag. Ändert sich danach eine Buchung, ein
          Arbeitsmittel oder ein Lohnzettel, zeigt die Seite die Abweichung.
        </p>
        {fehler ? <Ablehnung text={fehler.text} mitNeuLaden={fehler.veraltet} onNeuLaden={neuLaden} /> : null}
        <DialogActions className="mt-1">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting ? 'Wird gespeichert …' : berichtigt ? 'Berichtigung eintragen' : 'Als eingereicht markieren'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

const zuruecknehmenSchema = z.object({ grund: z.string().trim().min(1, 'Bitte kurz sagen, warum die Einreichung nicht gilt.') })

/** Takes back the valid Einreichung, with a reason. It stays in the list; a Berichtigung taken back lets the one before it count again. */
export function ZuruecknehmenDialog({
  mandantId,
  einreichung,
  onDone,
  onClose,
}: {
  mandantId: string
  einreichung: VeranlagungEinreichung
  onDone: (einreichung: VeranlagungEinreichung) => void
  onClose: () => void
}) {
  const zuruecknehmen = useZuruecknehmenVeranlagungEinreichung(mandantId)
  const neuLaden = useNeuLaden(mandantId, onClose)
  const [fehler, setFehler] = useState<{ text: string; veraltet: boolean } | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<z.infer<typeof zuruecknehmenSchema>>({ defaultValues: { grund: '' }, resolver: zodResolver(zuruecknehmenSchema) })

  const speichern = handleSubmit(async ({ grund }) => {
    setFehler(null)
    try {
      onDone(await zuruecknehmen.mutateAsync({ id: einreichung.id, grund: grund.trim() }))
    } catch (error) {
      const text = feldfehler(error, ['grund'], setError, 'Das konnte nicht gespeichert werden.')
      if (text) setFehler({ text, veraltet: veraltet(error) })
    }
  })

  return (
    <Dialog
      title={`${einreichung.berichtigtEinreichungId ? 'Berichtigung' : 'Einreichung'} vom ${formatDate(einreichung.eingereichtAm)} zurücknehmen`}
      description={
        einreichung.berichtigtEinreichungId
          ? 'Etwa wenn die Berichtigung versehentlich markiert wurde. Danach gilt wieder die Einreichung davor.'
          : 'Etwa wenn das Jahr versehentlich markiert wurde. Danach ist das Jahr wieder offen.'
      }
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <TextAreaField label="Grund" rows={2} autoFocus error={errors.grund?.message} hint="Bleibt bei der Einreichung stehen und steht im Änderungsprotokoll." {...register('grund')} />
        {fehler ? <Ablehnung text={fehler.text} mitNeuLaden={fehler.veraltet} onNeuLaden={neuLaden} /> : null}
        <DialogActions className="mt-1">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting ? 'Wird gespeichert …' : 'Zurücknehmen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

const einstellungenSchema = z.object({
  mobiliarVortragStart: z.number().nullable(),
  telearbeitVereinbart: z.boolean(),
  notiz: z.string().max(2000, 'Bitte höchstens 2.000 Zeichen.'),
})

type EinstellungenWerte = z.infer<typeof einstellungenSchema>

/**
 * The settings of one year: the carry-forward of the Mobiliar from years before the application, whether the Telearbeit is
 * agreed with the employer (asked only where the Lohnzettel do not say it), and a note.
 */
export function EinstellungenDialog({ mandantId, view, onDone, onClose }: { mandantId: string; view: VeranlagungView; onDone: () => void; onClose: () => void }) {
  const setzen = useSetVeranlagungEinstellungen(mandantId)
  const neuLaden = useNeuLaden(mandantId, onClose)
  const [fehler, setFehler] = useState<{ text: string; veraltet: boolean } | null>(null)
  const { einstellungen, mobiliar } = view
  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<EinstellungenWerte>({
    defaultValues: { mobiliarVortragStart: einstellungen.mobiliarVortragStart, telearbeitVereinbart: einstellungen.telearbeitVereinbart, notiz: einstellungen.notiz ?? '' },
    resolver: zodResolver(einstellungenSchema),
  })

  // Where the carry-forward comes from while the field is empty: the year before, as the server reports it now.
  const ohneEingabe =
    mobiliar && mobiliar.vortragQuelle !== 'Eingegeben'
      ? `Leer lassen, dann gilt der Vortrag aus dem Vorjahr (jetzt: ${vortragHerkunft(mobiliar)}).`
      : 'Leer lassen, dann gilt der Vortrag aus dem Vorjahr.'

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      await setzen.mutateAsync({
        jahr: view.jahr,
        eingabe: {
          mobiliarVortragStart: werte.mobiliarVortragStart,
          telearbeitVereinbart: werte.telearbeitVereinbart,
          notiz: werte.notiz.trim() === '' ? null : werte.notiz.trim(),
          version: einstellungen.version,
        },
      })
      onDone()
    } catch (error) {
      const text = feldfehler(error, ['mobiliarVortragStart', 'telearbeitVereinbart', 'notiz'], setError, 'Die Einstellungen konnten nicht gespeichert werden.')
      if (text) setFehler({ text, veraltet: veraltet(error) })
    }
  })

  return (
    <Dialog title={`Einstellungen ${view.jahr}`} description="Was sich aus Buchungen und Lohnzetteln nicht ablesen lässt." wide onClose={onClose}>
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <Controller
          control={control}
          name="mobiliarVortragStart"
          render={({ field }) => (
            <MoneyField
              label="Mobiliar-Vortrag aus Jahren vor der Anwendung"
              allowNegative={false}
              value={field.value}
              onValueChange={field.onChange}
              onBlur={field.onBlur}
              name={field.name}
              ref={field.ref}
              error={errors.mobiliarVortragStart?.message}
              hint={`Was vom ergonomischen Mobiliar früherer Jahre über den Höchstbetrag hinausging und noch nicht abgezogen ist. ${ohneEingabe}`}
            />
          )}
        />
        {/* Up to 2026 the Telearbeitstage of the Lohnzettel decide; from 2027 (no Telearbeitspauschale any more) the agreement does. */}
        {view.telearbeit === null ? (
          <CheckField
            label="Telearbeit ist mit dem Arbeitgeber vereinbart"
            hint="Ab 2027 die Voraussetzung dafür, dass ergonomisches Mobiliar zählt. Ohne Vereinbarung wird nichts abgezogen und alles vorgetragen."
            {...register('telearbeitVereinbart')}
          />
        ) : null}
        <TextAreaField label="Notiz" rows={3} error={errors.notiz?.message} hint="Etwa was beim Ausfüllen zu beachten war." {...register('notiz')} />
        {fehler ? <Ablehnung text={fehler.text} mitNeuLaden={fehler.veraltet} onNeuLaden={neuLaden} /> : null}
        <DialogActions className="mt-1">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting || !isDirty}>
            {isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
