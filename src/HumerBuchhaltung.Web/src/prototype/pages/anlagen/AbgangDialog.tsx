import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'
import { useRecordAbgang, type AbgangArt, type WirtschaftsgutStand } from '../../../api/anlagenverzeichnis.ts'
import { ApiError } from '../../../api/client.ts'
import { errorText } from '../../../api/queries.ts'
import { useBereiche } from '../../../app/bereiche.ts'
import { useJahr } from '../../../app/mandantContext.ts'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Notice } from '../../../ui/Feedback.tsx'
import { DateField, MoneyField } from '../../../ui/Field.tsx'
import { Segmented } from '../../../ui/Segmented.tsx'

/** The three ways a Wirtschaftsgut leaves, in the words people use, and what the amount means for each. */
export const abgangArten: Record<AbgangArt, { label: string; erloes: string; hinweis: string }> = {
  Verkauf: { label: 'Verkauft', erloes: 'Verkaufserlös netto', hinweis: 'Was der Käufer netto bezahlt hat.' },
  Ausscheiden: { label: 'Verschrottet', erloes: 'Erlös, falls es einen gab', hinweis: 'Verschrottet, zerstört oder gestohlen; meist ohne Erlös.' },
  Entnahme: { label: 'Entnommen', erloes: 'Wert bei der Entnahme', hinweis: 'Privat entnommen, ins Privatvermögen übernommen: der Wert, den es an dem Tag hatte.' },
}

/** The same for a private person without a business: work equipment has no net amount and is not „entnommen“. */
export const abgangArtenArbeitsmittel: Record<AbgangArt, { label: string; erloes: string; hinweis: string }> = {
  Verkauf: { label: 'Verkauft', erloes: 'Verkaufserlös', hinweis: 'Was der Käufer bezahlt hat.' },
  Ausscheiden: { label: 'Verschrottet', erloes: 'Erlös, falls es einen gab', hinweis: 'Kaputt, entsorgt oder gestohlen; meist ohne Erlös.' },
  Entnahme: { label: 'Nur noch privat', erloes: 'Wert an dem Tag', hinweis: 'Ab diesem Tag nur noch privat genutzt: der Wert, den es an dem Tag hatte.' },
}

/** The words for how a Wirtschaftsgut left, as fit for the Mandant. */
export function abgangArtenFuer(nurArbeitsmittel: boolean) {
  return nurArbeitsmittel ? abgangArtenArbeitsmittel : abgangArten
}

const schema = z.object({
  art: z.enum(['Verkauf', 'Ausscheiden', 'Entnahme']),
  datum: z.string().min(1, 'Bitte den Tag des Abgangs angeben.'),
  erloes: z.number().nullable(),
})

type Werte = z.infer<typeof schema>

/**
 * Records that a Wirtschaftsgut left the business. A small dialog of its own, opened from the plan:
 * how it left, when, and for how much. Taken back with „Rückgängig“ or later in the plan.
 */
export function AbgangDialog({
  mandantId,
  stand,
  onSaved,
  onClose,
}: {
  mandantId: string
  stand: WirtschaftsgutStand
  onSaved: (saved: WirtschaftsgutStand) => void
  onClose: () => void
}) {
  const record = useRecordAbgang(mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const {
    register,
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({ defaultValues: { art: 'Verkauf', datum: '', erloes: null }, resolver: zodResolver(schema) })
  const art = useWatch({ control, name: 'art' })
  const bereiche = useBereiche(mandantId, useJahr())
  // A private person without a business: work equipment leaves the job, not a business.
  const nurArbeitsmittel = bereiche.veranlagung && !bereiche.betrieb
  const arten = abgangArtenFuer(nurArbeitsmittel)

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      onSaved(await record.mutateAsync({ id: stand.id, version: stand.version, data: { art: werte.art, datum: werte.datum, erloes: werte.erloes, buchungId: null } }))
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      const bekannt = (['art', 'datum', 'erloes'] as const).filter((name) => felder[name])
      bekannt.forEach((name) => setError(name, { message: felder[name]!.join(' ') }))
      if (bekannt.length === 0) setFehler(errorText(error, 'Der Abgang konnte nicht gespeichert werden.'))
    }
  })

  return (
    <Dialog
      title="Abgang erfassen"
      description={
        nurArbeitsmittel
          ? `${stand.data.bezeichnung ?? 'Das Arbeitsmittel'} wird nicht mehr beruflich genutzt; danach wird nichts mehr abgeschrieben.`
          : `${stand.data.bezeichnung ?? 'Das Wirtschaftsgut'} verlässt den Betrieb. Sein Restbuchwert geht mit; danach wird nichts mehr abgeschrieben.`
      }
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        <Controller
          control={control}
          name="art"
          render={({ field }) => (
            <Segmented<AbgangArt>
              label="Wie"
              value={field.value}
              onValueChange={field.onChange}
              options={(Object.keys(arten) as AbgangArt[]).map((value) => ({ value, label: arten[value].label }))}
              hint={arten[field.value].hinweis}
            />
          )}
        />
        <DateField
          label="Am"
          error={errors.datum?.message}
          hint="Bis 30.06. zählt im Jahr des Abgangs die halbe Jahresabschreibung, ab 01.07. die ganze."
          {...register('datum')}
        />
        <Controller
          control={control}
          name="erloes"
          render={({ field }) => (
            <MoneyField
              label={arten[art].erloes}
              allowNegative={false}
              value={field.value}
              onValueChange={field.onChange}
              onBlur={field.onBlur}
              name={field.name}
              ref={field.ref}
              error={errors.erloes?.message}
              hint="Leer lassen, wenn es keinen gab."
            />
          )}
        />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions className="mt-1">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting}>
            {isSubmitting ? 'Wird gespeichert …' : 'Abgang erfassen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
