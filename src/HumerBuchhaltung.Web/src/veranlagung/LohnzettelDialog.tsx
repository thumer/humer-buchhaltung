import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useMemo, useState, type ReactNode } from 'react'
import { Controller, useForm, useWatch, type UseFormReturn } from 'react-hook-form'
import { belegDateiUrl, belegeQuery } from '../api/belege.ts'
import { ApiError } from '../api/client.ts'
import { lohnzettelArten, useCreateLohnzettel, useUpdateLohnzettel, type LohnzettelView } from '../api/lohnzettel.ts'
import { errorText } from '../api/queries.ts'
import { belegName } from '../belege/belegTexte.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { DateField, MoneyField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { artTexte, kennzahlLabel, telearbeit, zeitraum, type KennzahlFeld } from './texte.ts'
import { eingabeAusWerten, feldVomServer, lohnzettelSchema, werteAus, type LohnzettelWerte } from './werte.ts'

export type LohnzettelErgebnis = { art: 'angelegt'; lohnzettel: LohnzettelView } | { art: 'geaendert'; lohnzettel: LohnzettelView; vorher: LohnzettelView }

/** The amounts of the form that are not Kennzahlen of the L 16. */
type WeitererBetrag = 'homeofficePauschaleArbeitgeber' | 'pendlerpauschale' | 'pendlereuro'

/**
 * Entering a Lohnzettel, or correcting one, in the order of the paper: who paid and for which period, the Kennzahlen
 * (the three the Veranlagung needs first, the others after), Telearbeit and Pendeln, then the PDF and a note. Every
 * label names its Kennzahl, so that the figures can be copied line by line. Deleting is offered here and undone from the
 * message that follows.
 */
export function LohnzettelDialog({
  mandantId,
  jahr,
  lohnzettel,
  onSaved,
  onDelete,
  onClose,
}: {
  mandantId: string
  jahr: number
  /** null: a new Lohnzettel of `jahr`. */
  lohnzettel: LohnzettelView | null
  onSaved: (ergebnis: LohnzettelErgebnis) => void
  onDelete: (lohnzettel: LohnzettelView) => void
  onClose: () => void
}) {
  const jahrDesZettels = lohnzettel?.jahr ?? jahr
  const create = useCreateLohnzettel(mandantId)
  const update = useUpdateLohnzettel(mandantId)
  const [fehler, setFehler] = useState<{ text: string; veraltet: boolean } | null>(null)
  const schema = useMemo(() => lohnzettelSchema(jahrDesZettels), [jahrDesZettels])
  const form = useForm<LohnzettelWerte>({ defaultValues: werteAus(lohnzettel, jahrDesZettels), resolver: zodResolver(schema) })
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting, isDirty },
  } = form
  const begriffe = telearbeit(jahrDesZettels)

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      if (lohnzettel) {
        const geaendert = await update.mutateAsync({ id: lohnzettel.id, eingabe: eingabeAusWerten(werte, jahrDesZettels, lohnzettel.version) })
        onSaved({ art: 'geaendert', lohnzettel: geaendert, vorher: lohnzettel })
      } else {
        onSaved({ art: 'angelegt', lohnzettel: await create.mutateAsync(eingabeAusWerten(werte, jahrDesZettels)) })
      }
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      const zugeordnet = Object.entries(felder).flatMap(([name, messages]) => {
        const feld = feldVomServer(name)
        return feld ? [[feld, messages] as const] : []
      })
      zugeordnet.forEach(([feld, messages], index) => setError(feld, { message: messages.join(' ') }, { shouldFocus: index === 0 }))
      if (zugeordnet.length < Object.keys(felder).length || zugeordnet.length === 0) {
        // A refusal no field can show: the year, a change meanwhile (409), a Lohnzettel deleted elsewhere (404).
        const anderes = Object.entries(felder).find(([name]) => !feldVomServer(name))?.[1]?.join(' ')
        setFehler({
          text: anderes ?? errorText(error, 'Der Lohnzettel konnte nicht gespeichert werden.'),
          veraltet: error instanceof ApiError && (error.status === 409 || error.status === 404),
        })
      }
    }
  })

  return (
    <Dialog
      title={lohnzettel ? lohnzettel.bezugsauszahlendeStelle : `Lohnzettel ${jahrDesZettels} erfassen`}
      description={
        lohnzettel
          ? `${artTexte[lohnzettel.art]} · ${zeitraum(lohnzettel)}`
          : 'Die Beträge so abschreiben, wie sie am Lohnzettel (L 16) stehen. Gemeldet wird damit nichts.'
      }
      size="lg"
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-8">
        <Abschnitt titel="Wer hat ausgezahlt">
          <TextField
            label="Bezugsauszahlende Stelle"
            autoComplete="off"
            autoFocus
            placeholder="zum Beispiel Muster Software GmbH"
            hint="Wie oben am Lohnzettel: Arbeitgeber, Krankenkasse, AMS oder Pensionsversicherung."
            error={errors.bezugsauszahlendeStelle?.message}
            {...register('bezugsauszahlendeStelle')}
          />
          <SelectField label="Art" error={errors.art?.message} {...register('art')}>
            {lohnzettelArten.map((art) => (
              <option key={art} value={art}>
                {artTexte[art]}
              </option>
            ))}
          </SelectField>
          <div className="grid items-start gap-4 sm:grid-cols-2">
            <DateField
              label="Von"
              min={`${jahrDesZettels}-01-01`}
              max={`${jahrDesZettels}-12-31`}
              error={errors.von?.message}
              {...register('von')}
            />
            <DateField
              label="Bis"
              min={`${jahrDesZettels}-01-01`}
              max={`${jahrDesZettels}-12-31`}
              error={errors.bis?.message}
              {...register('bis')}
            />
          </div>
        </Abschnitt>

        <Abschnitt titel="Beträge laut Lohnzettel" hinweis="Die drei ersten braucht die Veranlagung immer; steht dort nichts, 0 eintragen.">
          <div className="grid items-start gap-4 sm:grid-cols-2">
            <Kennzahl form={form} name="bruttobezuege" />
            <Kennzahl form={form} name="steuerpflichtigeBezuege" hint="Höchstens so viel wie Kennzahl 210." />
            <Kennzahl form={form} name="anrechenbareLohnsteuer" />
          </div>
          <p className="mt-2 text-[0.9375rem] text-ink-muted">Nur ausfüllen, was am Lohnzettel steht; ein leeres Feld zählt als 0 €.</p>
          <div className="grid items-start gap-4 sm:grid-cols-2">
            <Kennzahl form={form} name="steuerfreieBezuege" />
            <Kennzahl form={form} name="sonstigeBezuege" hint="Etwa Urlaubs- und Weihnachtsgeld." />
            <Kennzahl form={form} name="svBeitraegeSonstigeBezuege" />
            <Kennzahl form={form} name="svBeitraegeLaufendeBezuege" />
            <Kennzahl form={form} name="uebrigeAbzuege" />
          </div>
        </Abschnitt>

        <Abschnitt titel={begriffe.abschnitt} hinweis="Nur ausfüllen, was am Lohnzettel steht.">
          <div className="grid items-start gap-4 sm:grid-cols-2">
            <TextField
              label={begriffe.tage}
              inputMode="numeric"
              autoComplete="off"
              className="text-right tabular-nums"
              error={errors.homeofficeTage?.message}
              {...register('homeofficeTage')}
            />
            <Betrag form={form} name="homeofficePauschaleArbeitgeber" label={begriffe.pauschale} />
            <Betrag form={form} name="pendlerpauschale" label="Pendlerpauschale" />
            <Betrag form={form} name="pendlereuro" label="Pendlereuro" />
          </div>
        </Abschnitt>

        <Abschnitt titel="Beleg und Notiz">
          <BelegWahl form={form} mandantId={mandantId} lohnzettel={lohnzettel} />
          <TextAreaField label="Notiz" rows={2} error={errors.notiz?.message} {...register('notiz')} />
        </Abschnitt>

        {fehler ? (
          <Notice kind="error">
            {fehler.text}
            {fehler.veraltet ? (
              <>
                {' '}
                <TextButton onClick={onClose}>Schließen und neu laden</TextButton>
              </>
            ) : null}
          </Notice>
        ) : null}

        <DialogActions className="mt-0 items-center sm:justify-between">
          {lohnzettel ? (
            <TextButton className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center" onClick={() => onDelete(lohnzettel)} disabled={isSubmitting}>
              Lohnzettel löschen
            </TextButton>
          ) : (
            <span className="max-sm:hidden" />
          )}
          <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
            <Button onClick={onClose} disabled={isSubmitting}>
              Abbrechen
            </Button>
            <Button type="submit" variant="primary" disabled={isSubmitting || (lohnzettel !== null && !isDirty)}>
              {isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
            </Button>
          </div>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/** A part of the form with its heading, so that the long form reads like the paper. */
function Abschnitt({ titel, hinweis, children }: { titel: string; hinweis?: string; children: ReactNode }) {
  return (
    <fieldset className="grid gap-4">
      <legend className="mb-3 text-lg font-semibold">{titel}</legend>
      {hinweis ? <p className="-mt-3 text-[0.9375rem] text-ink-muted">{hinweis}</p> : null}
      {children}
    </fieldset>
  )
}

function Kennzahl({ form, name, hint }: { form: UseFormReturn<LohnzettelWerte>; name: KennzahlFeld; hint?: string }) {
  return <Betrag form={form} name={name} label={kennzahlLabel(name)} hint={hint} />
}

/** An amount of the Lohnzettel: never negative, at most two decimals. */
function Betrag({ form, name, label, hint }: { form: UseFormReturn<LohnzettelWerte>; name: KennzahlFeld | WeitererBetrag; label: string; hint?: string }) {
  return (
    <Controller
      control={form.control}
      name={name}
      render={({ field, fieldState }) => (
        <MoneyField
          label={label}
          hint={hint}
          allowNegative={false}
          value={field.value}
          onValueChange={field.onChange}
          onBlur={field.onBlur}
          name={field.name}
          ref={field.ref}
          error={fieldState.error?.message}
        />
      )}
    />
  )
}

/**
 * The PDF of the Lohnzettel: one of the Belege that wait in the Belegprüfung, or the one the Lohnzettel has. Once saved
 * it counts as zugeordnet and leaves the Belegprüfung; taken out again, it waits there once more.
 */
function BelegWahl({ form, mandantId, lohnzettel }: { form: UseFormReturn<LohnzettelWerte>; mandantId: string; lohnzettel: LohnzettelView | null }) {
  const wartend = useQuery(belegeQuery(mandantId, 'Offen'))
  const belegId = useWatch({ control: form.control, name: 'belegId' })
  const eigener = lohnzettel?.belegId ? { id: lohnzettel.belegId, text: lohnzettel.belegDateiname ?? 'Der bisherige Beleg' } : null
  const angebot = (wartend.data ?? []).filter((beleg) => beleg.id !== eigener?.id)

  const hinweis: ReactNode = wartend.isError ? (
    `Die wartenden Belege lassen sich gerade nicht laden. ${errorText(wartend.error)}`
  ) : angebot.length === 0 && !eigener ? (
    <>
      In der Belegprüfung wartet gerade kein Beleg. Das PDF des Lohnzettels zuerst unter{' '}
      <Link to="/m/$mandantId/belege" params={{ mandantId }}>
        Belege
      </Link>{' '}
      hochladen; danach lässt es sich hier wählen. Ohne Beleg geht es auch.
    </>
  ) : belegId ? (
    <a href={belegDateiUrl(mandantId, belegId)} target="_blank" rel="noopener">
      Gewählten Beleg in neuem Tab ansehen
    </a>
  ) : (
    'Ein Beleg aus der Belegprüfung; er wird dann nicht gebucht, sondern bleibt beim Lohnzettel.'
  )

  return (
    <SelectField label="Beleg" hint={hinweis} error={form.formState.errors.belegId?.message} {...form.register('belegId')}>
      <option value="">Ohne Beleg</option>
      {eigener ? <option value={eigener.id}>{eigener.text}</option> : null}
      {angebot.map((beleg) => (
        <option key={beleg.id} value={beleg.id}>
          {belegName(beleg)} · eingegangen am {formatDate(beleg.eingegangenAm)}
        </option>
      ))}
    </SelectField>
  )
}
