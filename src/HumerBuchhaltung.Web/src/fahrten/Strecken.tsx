import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { useDeleteStrecke, useSaveStrecke, type Strecke, type StreckeData } from '../api/fahrten.ts'
import { errorText } from '../api/queries.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Notice } from '../ui/Feedback.tsx'
import { CheckField, TextAreaField, TextField } from '../ui/Field.tsx'
import { RowButton, RowList, RowTitle } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { kmEingabe, parseKm, streckeKurz } from './texte.ts'

const schema = z.object({
  name: z.string().trim().min(1, 'Bitte einen Namen angeben, unter dem die Strecke gewählt wird, zum Beispiel „Wohnhaus – Musterwiese“.'),
  von: z.string(),
  nach: z.string(),
  km: z.string().refine((text) => (parseKm(text) ?? 0) > 0, 'Bitte die Kilometer für eine Richtung angeben, mit höchstens einer Nachkommastelle, zum Beispiel 8,4.'),
  hinUndZurueck: z.boolean(),
  note: z.string(),
})

type Werte = z.infer<typeof schema>

const feldVomServer: Record<string, keyof Werte> = { name: 'name', von: 'von', nach: 'nach', kmEinfach: 'km', note: 'note' }

/** The saved routes as a list; each opens to be changed. Adding one is the second action of the section. */
export function StreckenListe({ strecken, onOpen, onNeu }: { strecken: readonly Strecke[]; onOpen: (strecke: Strecke) => void; onNeu: () => void }) {
  if (strecken.length === 0) {
    return (
      <EmptyState title="Noch keine Strecke gespeichert" action={<Button onClick={onNeu}>Strecke anlegen</Button>}>
        Eine Strecke, die oft gefahren wird, füllt beim Eintragen Kilometer und „hin und zurück“ von selbst aus.
      </EmptyState>
    )
  }

  return (
    <RowList>
      {strecken.map((strecke) => (
        <RowButton key={strecke.id} onClick={() => onOpen(strecke)}>
          <RowTitle title={strecke.data.name} sub={[strecke.data.von, strecke.data.nach].filter(Boolean).join(' → ') || undefined} />
          <span className="text-sm text-ink-muted tabular-nums">{streckeKurz(strecke.data)}</span>
        </RowButton>
      ))}
    </RowList>
  )
}

/**
 * Creating or changing a saved route. A changed route changes no trip already entered: each trip
 * keeps its own kilometres. A route that trips use cannot be deleted.
 */
export function StreckeDialog({ mandantId, strecke, onClose }: { mandantId: string; strecke: Strecke | null; onClose: () => void }) {
  const save = useSaveStrecke(mandantId)
  const remove = useDeleteStrecke(mandantId)
  const toast = useToast()
  const [fehler, setFehler] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: strecke?.data.name ?? '',
      von: strecke?.data.von ?? '',
      nach: strecke?.data.nach ?? '',
      km: kmEingabe(strecke?.data.kmEinfach),
      hinUndZurueck: strecke?.data.hinUndZurueck ?? true,
      note: strecke?.data.note ?? '',
    },
  })

  function zeigeFehler(error: unknown) {
    const felder = error instanceof ApiError ? error.fieldErrors : {}
    const zugeordnet = Object.entries(felder).filter(([name]) => feldVomServer[name])
    zugeordnet.forEach(([name, messages]) => setError(feldVomServer[name]!, { message: messages.join(' ') }))
    if (zugeordnet.length === 0) setFehler(errorText(error, 'Die Strecke konnte nicht gespeichert werden.'))
  }

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    const leer = (text: string) => (text.trim() === '' ? null : text.trim())
    const data: StreckeData = {
      name: werte.name.trim(),
      von: leer(werte.von),
      nach: leer(werte.nach),
      kmEinfach: parseKm(werte.km),
      hinUndZurueck: werte.hinUndZurueck,
      note: leer(werte.note),
    }
    try {
      await save.mutateAsync({ id: strecke?.id, data })
      toast({ text: strecke ? `Strecke „${data.name}“ geändert.` : `Strecke „${data.name}“ gespeichert.` })
      onClose()
    } catch (error) {
      zeigeFehler(error)
    }
  })

  function loeschen() {
    if (!strecke) return
    setFehler(null)
    remove.mutate(strecke.id, {
      onSuccess: () => {
        toast({ text: `Strecke „${strecke.data.name}“ gelöscht.` })
        onClose()
      },
      onError: (error) =>
        setFehler(
          error instanceof ApiError && error.status === 409
            ? 'Mit dieser Strecke sind schon Fahrten eingetragen. Sie bleibt deshalb gespeichert; ändern lässt sie sich jederzeit.'
            : errorText(error, 'Die Strecke konnte nicht gelöscht werden.'),
        ),
    })
  }

  return (
    <Dialog
      title={strecke ? `Strecke „${strecke.data.name}“` : 'Strecke anlegen'}
      description="Beim Eintragen einer Fahrt füllt die Strecke Kilometer und „hin und zurück“ aus. Fahrten, die schon eingetragen sind, ändern sich nicht."
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-4">
        <TextField label="Name" autoComplete="off" autoFocus error={errors.name?.message} placeholder="zum Beispiel Wohnhaus – Musterwiese" {...register('name')} />
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="Von" autoComplete="off" error={errors.von?.message} {...register('von')} />
          <TextField label="Nach" autoComplete="off" error={errors.nach?.message} {...register('nach')} />
        </div>
        <TextField
          label="Kilometer einfach"
          inputMode="decimal"
          autoComplete="off"
          className="text-right tabular-nums sm:max-w-40"
          error={errors.km?.message}
          hint="Eine Richtung, zum Beispiel laut Routenplaner."
          {...register('km')}
        />
        <CheckField label="Meist hin und zurück" hint="Vorschlag beim Eintragen; jede Fahrt kann es anders sagen." {...register('hinUndZurueck')} />
        <TextAreaField label="Notiz" rows={2} error={errors.note?.message} {...register('note')} />
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <DialogActions className={strecke ? 'mt-1 items-center sm:justify-between' : 'mt-1'}>
          {strecke ? (
            <TextButton className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center" onClick={loeschen} disabled={isSubmitting || remove.isPending}>
              Strecke löschen
            </TextButton>
          ) : null}
          <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
            <Button onClick={onClose} disabled={isSubmitting}>
              Abbrechen
            </Button>
            <Button type="submit" variant="primary" disabled={isSubmitting}>
              {isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
            </Button>
          </div>
        </DialogActions>
      </form>
    </Dialog>
  )
}
