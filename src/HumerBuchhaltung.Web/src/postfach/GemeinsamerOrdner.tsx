import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import {
  postfachOrdnerWahlQuery,
  useSammelordnerEinrichten,
  useSammelordnerLoesen,
  type PostfachSammelordnerView,
  type PostfachVerbindungView,
  type PostfachVerwaltungView,
} from '../api/postfach.ts'
import { errorText } from '../api/queries.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Notice } from '../ui/Feedback.tsx'
import { CheckField, DateField, FieldGroup, SelectField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { Card, Section } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { heute, istPosteingang, wartenAufZuordnung, zuletztAngesehen } from './texte.ts'

/**
 * „Gemeinsamer Ordner“: one folder of a mailbox nobody sorts – private mail included – for several Mandanten at once. The
 * language model says for each attachment whether it is a Beleg and for which Mandant; this is where the administrator
 * decides about that, so the page says plainly what leaves the application.
 */
export function GemeinsamerOrdner({ stand, verbindungen }: { stand: PostfachVerwaltungView; verbindungen: PostfachVerbindungView[] }) {
  const [bearbeiten, setBearbeiten] = useState<{ sammelordner: PostfachSammelordnerView | null } | null>(null)
  const [loesen, setLoesen] = useState<PostfachSammelordnerView | null>(null)
  const toast = useToast()
  const einrichtbar = verbindungen.length > 0 && stand.mandanten.length > 0

  return (
    <Section
      title="Gemeinsamer Ordner"
      lead={
        <>
          Für ein Postfach, in dem niemand sortiert, auch mit privater Post: Die Anwendung sieht sich dort nur E-Mails mit einem PDF oder Bild im Anhang an.
          Von diesen gehen Absender, Betreff, Dateiname und der Anfang des Textes im Anhang an das Sprachmodell in Azure (EU), das sagt, ob es ein Beleg
          ist und für welchen Mandanten; von aussortierten E-Mails wird nichts gespeichert.
        </>
      }
      actions={
        stand.sammelordnerMoeglich ? (
          <Button disabled={!einrichtbar} onClick={() => setBearbeiten({ sammelordner: null })}>
            Gemeinsamen Ordner einrichten
          </Button>
        ) : undefined
      }
    >
      {!stand.sammelordnerMoeglich ? (
        <Notice>{stand.sammelordnerHinweis ?? 'Ein gemeinsamer Ordner ist derzeit nicht möglich.'}</Notice>
      ) : stand.sammelordner.length === 0 ? (
        <EmptyState title="Noch kein gemeinsamer Ordner eingerichtet.">
          {verbindungen.length > 0 ? 'Er ist nur nötig, wenn Belege mehrerer Mandanten im selben Ordner ankommen.' : 'Dafür zuerst ein Postfach verbinden.'}
        </EmptyState>
      ) : (
        <ul className="grid gap-3">
          {stand.sammelordner.map((sammelordner) => (
            <SammelordnerKarte
              key={sammelordner.id}
              sammelordner={sammelordner}
              aenderbar={verbindungen.some((verbindung) => verbindung.id === sammelordner.verbindungId)}
              onAendern={() => setBearbeiten({ sammelordner })}
              onLoesen={() => setLoesen(sammelordner)}
            />
          ))}
        </ul>
      )}

      {bearbeiten ? (
        <SammelordnerDialog
          sammelordner={bearbeiten.sammelordner}
          verbindungen={verbindungen}
          mandanten={stand.mandanten.map((mandant) => ({ mandantId: mandant.mandantId, name: mandant.name }))}
          onClose={() => setBearbeiten(null)}
          onDone={(gespeichert) => {
            toast({ text: bearbeiten.sammelordner ? `Gemeinsamer Ordner „${gespeichert.pfad}“ geändert.` : `Gemeinsamer Ordner „${gespeichert.pfad}“ eingerichtet.` })
            setBearbeiten(null)
          }}
        />
      ) : null}
      {loesen ? (
        <LoesenDialog
          sammelordner={loesen}
          onClose={() => setLoesen(null)}
          onDone={() => {
            toast({ text: `Gemeinsamer Ordner „${loesen.pfad}“ gelöst.` })
            setLoesen(null)
          }}
        />
      ) : null}
    </Section>
  )
}

/** One shared folder: where it is, since when and how lately it is looked at, for which Mandanten, and what waits. */
function SammelordnerKarte({
  sammelordner,
  aenderbar,
  onAendern,
  onLoesen,
}: {
  sammelordner: PostfachSammelordnerView
  /** Its mailbox is connected, so its folders can be read for the dialog. */
  aenderbar: boolean
  onAendern: () => void
  onLoesen: () => void
}) {
  return (
    <li>
      <Card className="grid gap-3 px-4 py-4 sm:px-5">
        <div className="grid min-w-0 gap-0.5">
          <h3 className="text-lg [overflow-wrap:anywhere]">{sammelordner.pfad}</h3>
          <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
            {sammelordner.konto} · Abholen ab {formatDate(sammelordner.abholenAb)} · {zuletztAngesehen(sammelordner.letzterAbrufAm)}
          </p>
        </div>
        <div className="grid gap-1">
          <p className="text-[0.9375rem] font-semibold">Für diese Mandanten</p>
          <ol className="grid list-inside list-decimal gap-0.5">
            {sammelordner.mandanten.map((mandant, index) => (
              <li key={mandant.mandantId} className="[overflow-wrap:anywhere]">
                {mandant.name}
                {index === 0 ? <span className="text-sm text-ink-muted"> – trägt die Kosten des Sprachmodells</span> : null}
              </li>
            ))}
          </ol>
        </div>
        {sammelordner.hinweis ? <Notice kind="warning">{sammelordner.hinweis}</Notice> : null}
        {sammelordner.wartend > 0 ? <p>{wartenAufZuordnung(sammelordner.wartend)}</p> : null}
        <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
          <Button size="sm" disabled={!aenderbar} aria-label={`Ändern: gemeinsamer Ordner ${sammelordner.pfad}`} onClick={onAendern}>
            Ändern …
          </Button>
          <Button size="sm" variant="ghost" aria-label={`Lösen: gemeinsamer Ordner ${sammelordner.pfad}`} onClick={onLoesen}>
            Lösen …
          </Button>
        </div>
        {aenderbar ? null : <p className="text-sm text-ink-muted">Ändern geht wieder, sobald das Postfach verbunden ist.</p>}
      </Card>
    </li>
  )
}

function LoesenDialog({ sammelordner, onClose, onDone }: { sammelordner: PostfachSammelordnerView; onClose: () => void; onDone: () => void }) {
  const loesen = useSammelordnerLoesen()

  return (
    <Dialog title={`Gemeinsamen Ordner „${sammelordner.pfad}“ lösen?`} onClose={onClose}>
      <div className="grid gap-3">
        <p>Danach sieht sich die Anwendung in diesem Ordner nichts mehr an. Was schon abgeholt ist und was auf eine Zuordnung wartet, bleibt.</p>
        {loesen.error ? <Notice kind="error">{errorText(loesen.error)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={loesen.isPending} aria-busy={loesen.isPending} onClick={() => loesen.mutate(sammelordner.id, { onSuccess: onDone })}>
          {loesen.isPending ? 'Wird gelöst …' : 'Lösen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}

const schema = z.object({
  verbindungId: z.string().min(1, 'Bitte das Postfach wählen.'),
  ordnerKennung: z.string().min(1, 'Bitte den Ordner wählen, in dem die Anwendung nachsieht.'),
  mandantIds: z.array(z.string()).min(1, 'Bitte mindestens einen Mandanten wählen.'),
  abholenAb: z
    .string()
    .min(1, 'Bitte den Tag angeben, ab dem E-Mails abgeholt werden.')
    .refine((tag) => tag <= heute(), 'Der Tag darf nicht in der Zukunft liegen. Bitte heute oder einen früheren Tag wählen.'),
})

type Werte = z.infer<typeof schema>

/**
 * Sets a shared folder up, or changes it (`sammelordner`): then mailbox and folder stay, and the Mandanten and the day
 * can change. The Mandanten go to the server in the order shown; „an erste Stelle“ moves one to the top, because the
 * first bears the cost of the language model.
 */
function SammelordnerDialog({
  sammelordner,
  verbindungen,
  mandanten,
  onClose,
  onDone,
}: {
  sammelordner: PostfachSammelordnerView | null
  verbindungen: PostfachVerbindungView[]
  mandanten: { mandantId: string; name: string }[]
  onClose: () => void
  onDone: (gespeichert: PostfachSammelordnerView) => void
}) {
  const einrichten = useSammelordnerEinrichten()
  const [fehler, setFehler] = useState<string | null>(null)
  // The order of all Mandanten as shown; the ones of the folder being changed first, in their order.
  const [reihenfolge, setReihenfolge] = useState<string[]>(() => {
    const bisher = sammelordner?.mandanten.map((mandant) => mandant.mandantId) ?? []
    return [...bisher, ...mandanten.map((mandant) => mandant.mandantId).filter((id) => !bisher.includes(id))]
  })
  const {
    register,
    handleSubmit,
    control,
    setValue,
    getValues,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      verbindungId: sammelordner?.verbindungId ?? verbindungen[0]?.id ?? '',
      ordnerKennung: sammelordner?.ordnerKennung ?? '',
      mandantIds: sammelordner?.mandanten.map((mandant) => mandant.mandantId) ?? [],
      abholenAb: sammelordner?.abholenAb ?? heute(),
    },
  })
  const verbindungId = useWatch({ control, name: 'verbindungId' })
  const ordnerKennung = useWatch({ control, name: 'ordnerKennung' })
  const ordner = useQuery({ ...postfachOrdnerWahlQuery(verbindungId), enabled: verbindungId !== '' })

  // Once the folders are read: when changing, the folder being changed (its identity at the provider); when setting up,
  // the inbox, if no Mandant has it.
  useEffect(() => {
    if (!ordner.data || getValues('ordnerKennung') !== '') return
    const treffer = sammelordner
      ? ordner.data.find((wahl) => wahl.gemeinsam && wahl.pfad === sammelordner.pfad)
      : ordner.data.find((wahl) => istPosteingang(wahl.pfad) && !wahl.gemeinsam && wahl.mandantId === null)
    if (treffer) setValue('ordnerKennung', treffer.kennung)
  }, [ordner.data, sammelordner, getValues, setValue])

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      onDone(await einrichten.mutateAsync({ ...werte, mandantIds: reihenfolge.filter((id) => werte.mandantIds.includes(id)) }))
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      let amFeld = false
      for (const feld of ['verbindungId', 'ordnerKennung', 'abholenAb', 'mandantIds'] as const) {
        const text = felder[feld]?.[0]
        if (text) {
          setError(feld, { message: text })
          amFeld = true
        }
      }
      if (!amFeld) setFehler(errorText(error, 'Der gemeinsame Ordner konnte nicht gespeichert werden.'))
    }
  })

  const nameVon = (id: string) => mandanten.find((mandant) => mandant.mandantId === id)?.name ?? ''
  const konto = verbindungen.find((verbindung) => verbindung.id === verbindungId)
  // When changing, the folder must be found in the mailbox to be named to the server.
  const ordnerFehlt =
    sammelordner !== null && !sammelordner.ordnerKennung && ordner.isSuccess && !ordner.data.some((wahl) => wahl.gemeinsam && wahl.pfad === sammelordner.pfad)

  return (
    <Dialog
      title={sammelordner ? `Gemeinsamen Ordner „${sammelordner.pfad}“ ändern` : 'Gemeinsamen Ordner einrichten'}
      description="Was in diesem Ordner mit PDF oder Bild ankommt, ordnet das Sprachmodell einem der gewählten Mandanten zu. Ist es sich nicht sicher, wartet der Anhang in der Liste „Zuordnen“ bei den Belegen."
      size="lg"
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-5">
        {sammelordner ? (
          <dl className="grid gap-1 text-[0.9375rem]">
            <div className="flex flex-wrap gap-x-2">
              <dt className="font-semibold">Postfach</dt>
              <dd className="[overflow-wrap:anywhere]">{konto ? `${konto.konto} (${konto.anbieterName})` : sammelordner.konto}</dd>
            </div>
            <div className="flex flex-wrap gap-x-2">
              <dt className="font-semibold">Ordner</dt>
              <dd className="[overflow-wrap:anywhere]">{sammelordner.pfad}</dd>
            </div>
          </dl>
        ) : (
          <>
            <SelectField label="Postfach" error={errors.verbindungId?.message} {...register('verbindungId', { onChange: () => setValue('ordnerKennung', '') })}>
              {verbindungen.map((verbindung) => (
                <option key={verbindung.id} value={verbindung.id}>
                  {verbindung.konto} ({verbindung.anbieterName})
                </option>
              ))}
            </SelectField>

            {ordner.error ? null : (
              <SelectField
                label="Ordner"
                disabled={ordner.isPending}
                error={errors.ordnerKennung?.message}
                hint={ordner.isPending ? 'Die Ordner werden beim Anbieter gelesen …' : 'Meist der Posteingang des Postfachs.'}
                {...register('ordnerKennung')}
              >
                <option value="">{ordner.isPending ? 'Wird geladen …' : 'Bitte wählen'}</option>
                {(ordner.data ?? []).map((wahl) => (
                  <option key={wahl.kennung} value={wahl.kennung} disabled={wahl.gemeinsam || wahl.mandantId !== null}>
                    {wahl.pfad}
                    {wahl.gemeinsam ? ' – schon gemeinsam' : wahl.mandantId !== null ? ` – bei ${wahl.mandantName ?? 'einem anderen Mandanten'}` : ''}
                  </option>
                ))}
              </SelectField>
            )}
          </>
        )}

        {ordner.error ? (
          <div className="grid justify-items-start gap-2">
            <Notice kind="error">{errorText(ordner.error, 'Die Ordner des Postfachs ließen sich nicht lesen.')}</Notice>
            <Button size="sm" onClick={() => void ordner.refetch()}>
              Erneut versuchen
            </Button>
          </div>
        ) : ordnerFehlt ? (
          <Notice kind="error">Der Ordner ist im Postfach nicht mehr zu finden. Bitte den gemeinsamen Ordner lösen und neu einrichten.</Notice>
        ) : null}

        <Controller
          control={control}
          name="mandantIds"
          render={({ field, fieldState }) => {
            const gewaehlt = reihenfolge.filter((id) => field.value.includes(id))
            return (
              <FieldGroup
                legend="Für welche Mandanten?"
                hint="Der erste gewählte trägt die Kosten des Sprachmodells."
                error={fieldState.error?.message}
              >
                <ul className="grid gap-2">
                  {reihenfolge.map((id) => {
                    const an = field.value.includes(id)
                    const erster = gewaehlt[0] === id
                    return (
                      <li key={id} className="flex flex-wrap items-start justify-between gap-x-4 gap-y-1">
                        <CheckField
                          label={nameVon(id)}
                          hint={erster ? 'trägt die Kosten des Sprachmodells' : undefined}
                          checked={an}
                          onChange={(event) =>
                            field.onChange(event.target.checked ? [...field.value, id] : field.value.filter((entry) => entry !== id))
                          }
                          onBlur={field.onBlur}
                          className="min-w-0 flex-[1_1_12rem] [overflow-wrap:anywhere]"
                        />
                        {an && !erster ? (
                          <TextButton
                            className="text-sm"
                            aria-label={`${nameVon(id)} an erste Stelle`}
                            onClick={() => setReihenfolge((alt) => [id, ...alt.filter((entry) => entry !== id)])}
                          >
                            an erste Stelle
                          </TextButton>
                        ) : null}
                      </li>
                    )
                  })}
                </ul>
              </FieldGroup>
            )
          }}
        />

        <DateField
          label="Abholen ab"
          max={heute()}
          error={errors.abholenAb?.message}
          hint="E-Mails, die ab diesem Tag eingegangen sind, werden abgeholt."
          {...register('abholenAb')}
        />

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className="mt-1">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting || ordner.isPending || (sammelordner !== null && ordnerKennung === '')} aria-busy={isSubmitting}>
            {isSubmitting ? 'Wird gespeichert …' : sammelordner ? 'Speichern' : 'Einrichten'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
