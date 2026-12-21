import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import {
  postfachOrdnerWahlQuery,
  postfachVerwaltungQuery,
  useOrdnerLoesen,
  useOrdnerZuordnen,
  useTrennePostfach,
  zumAnbieter,
  type PostfachAnbieter,
  type PostfachAnbieterView,
  type PostfachMandantView,
  type PostfachOrdnerView,
  type PostfachVerbindungView,
} from '../api/postfach.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { ChoiceCards } from '../ui/ChoiceCards.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { DateField, SelectField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { GemeinsamerOrdner } from './GemeinsamerOrdner.tsx'
import { abholTakt, heute, zuletztAbgeholt } from './texte.ts'

/**
 * The administrator's part of the Postfachimport: which mailboxes are connected and whether they can be read, and which
 * folder belongs to which Mandant. Shows no mail and no Beleg – the administrator right gives no access to data of a
 * Mandant. Every sentence about a state comes from the server.
 */
export function PostfachVerwaltungPage() {
  const { data: stand, error, refetch } = useQuery(postfachVerwaltungQuery)
  const [verbinden, setVerbinden] = useState(false)
  const [trennen, setTrennen] = useState<PostfachVerbindungView | null>(null)
  const [waehlen, setWaehlen] = useState<PostfachMandantView | null>(null)
  const [loesen, setLoesen] = useState<{ mandant: PostfachMandantView; ordner: PostfachOrdnerView } | null>(null)
  const toast = useToast()

  if (error) {
    return (
      <>
        <PageHeader title="Postfach" />
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">{errorText(error)}</Notice>
          <Button onClick={() => void refetch()}>Erneut versuchen</Button>
        </div>
      </>
    )
  }

  const lead = 'Die Anwendung holt Belege selbst ab: aus einem Ordner je Mandant oder aus einem gemeinsamen Ordner. Sie liest nur: Im Postfach wird nichts gelöscht, verschoben oder verschickt.'

  if (!stand) {
    return (
      <>
        <PageHeader title="Postfach" lead={lead} />
        <Loading className="mt-8">Stand der Postfächer wird geladen …</Loading>
      </>
    )
  }

  if (!stand.verfuegbar) {
    return (
      <>
        <PageHeader title="Postfach" lead={lead} />
        <Notice className="mt-8">{stand.hinweis ?? 'Der Postfachimport ist nicht eingerichtet.'}</Notice>
      </>
    )
  }

  const verbunden = stand.verbindungen.filter((verbindung) => verbindung.stand === 'Verbunden')
  const einrichtbar = stand.anbieter.some((anbieter) => anbieter.eingerichtet)

  return (
    <>
      <PageHeader
        title="Postfach"
        lead={lead}
        actions={
          <Button variant="primary" disabled={!einrichtbar} onClick={() => setVerbinden(true)}>
            Postfach verbinden
          </Button>
        }
      />

      {stand.hinweis ? <Notice className="mt-8">{stand.hinweis}</Notice> : null}

      <Section title="Verbundene Postfächer" lead="Was hier verbunden ist, liest die Anwendung mit der Zustimmung des Postfachinhabers.">
        {stand.verbindungen.length === 0 ? (
          <EmptyState title="Noch kein Postfach verbunden.">
            {einrichtbar
              ? 'Mit „Postfach verbinden“ meldet sich der Inhaber beim Anbieter an und erlaubt das Lesen.'
              : 'Es ist noch kein Anbieter eingerichtet. Wie das geht, steht in der Anleitung zum Postfach.'}
          </EmptyState>
        ) : (
          <ul className="grid gap-3">
            {stand.verbindungen.map((verbindung) => (
              <VerbindungKarte
                key={verbindung.id}
                verbindung={verbindung}
                anbieter={stand.anbieter.find((anbieter) => anbieter.anbieter === verbindung.anbieter)}
                onTrennen={() => setTrennen(verbindung)}
              />
            ))}
          </ul>
        )}
      </Section>

      <Section title="Ordner je Mandant" lead={`Jeder Mandant bekommt einen eigenen Ordner; was dort ankommt, liegt danach bei seinen Belegen. ${abholTakt(stand.abholenAlleMinuten)}`}>
        {stand.mandanten.length === 0 ? (
          <EmptyState title="Noch kein Mandant angelegt." />
        ) : (
          <ul className="grid gap-3">
            {stand.mandanten.map((mandant) => (
              <MandantOrdner
                key={mandant.mandantId}
                mandant={mandant}
                waehlbar={verbunden.length > 0}
                onWaehlen={() => setWaehlen(mandant)}
                onLoesen={(ordner) => setLoesen({ mandant, ordner })}
              />
            ))}
          </ul>
        )}
      </Section>

      <GemeinsamerOrdner stand={stand} verbindungen={verbunden} />

      {verbinden ? <VerbindenDialog anbieter={stand.anbieter} onClose={() => setVerbinden(false)} /> : null}
      {trennen ? (
        <TrennenDialog
          verbindung={trennen}
          onClose={() => setTrennen(null)}
          onDone={() => {
            toast({ text: `Postfach ${trennen.konto} getrennt.` })
            setTrennen(null)
          }}
        />
      ) : null}
      {waehlen ? (
        <OrdnerWaehlenDialog
          mandant={waehlen}
          verbindungen={verbunden}
          onClose={() => setWaehlen(null)}
          onDone={(ordner) => {
            toast({ text: `Ordner „${ordner.pfad}“ gehört jetzt zu ${waehlen.name}.` })
            setWaehlen(null)
          }}
        />
      ) : null}
      {loesen ? (
        <LoesenDialog
          mandant={loesen.mandant}
          ordner={loesen.ordner}
          onClose={() => setLoesen(null)}
          onDone={() => {
            toast({ text: `Ordner „${loesen.ordner.pfad}“ gelöst.` })
            setLoesen(null)
          }}
        />
      ) : null}
    </>
  )
}

/** One mailbox: whose it is, whether it can be read, when it was read last, and the way to connect it again or to disconnect it. */
function VerbindungKarte({
  verbindung,
  anbieter,
  onTrennen,
}: {
  verbindung: PostfachVerbindungView
  anbieter: PostfachAnbieterView | undefined
  onTrennen: () => void
}) {
  const [busy, setBusy] = useState(false)
  const [fehler, setFehler] = useState<string | null>(null)
  const neuVerbindbar = verbindung.stand !== 'Verbunden'

  async function neuVerbinden() {
    setBusy(true)
    setFehler(null)
    try {
      // The browser leaves for the provider; the page stays busy until then.
      await zumAnbieter(verbindung.anbieter)
    } catch (error) {
      setFehler(errorText(error, 'Die Anmeldung beim Anbieter ließ sich nicht starten.'))
      setBusy(false)
    }
  }

  const zeit =
    verbindung.stand === 'Getrennt' && verbindung.getrenntAm ? `getrennt am ${formatDate(verbindung.getrenntAm)}` : zuletztAbgeholt(verbindung.letzterErfolgAm)
  const ordner = verbindung.ordner === 1 ? '1 Ordner zugeordnet' : `${verbindung.ordner} Ordner zugeordnet`

  return (
    <li>
      <Card className="grid gap-3 px-4 py-4 sm:px-5">
        <div className="grid min-w-0 gap-0.5">
          <p className="font-semibold [overflow-wrap:anywhere]">{verbindung.konto}</p>
          <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
            {verbindung.anbieterName} · {zeit} · {ordner}
          </p>
        </div>
        {verbindung.stand === 'Verbunden' ? (
          <p className="text-ink-muted">{verbindung.standText}</p>
        ) : (
          <Notice kind={verbindung.stand === 'Gestoert' ? 'warning' : 'info'}>{verbindung.standText}</Notice>
        )}
        {verbindung.hinweis ? <p className="max-w-prose text-sm text-ink-muted">{verbindung.hinweis}</p> : null}
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
        <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
          {neuVerbindbar ? (
            <Button size="sm" disabled={busy || anbieter?.eingerichtet !== true} onClick={() => void neuVerbinden()}>
              {busy ? 'Wird weitergeleitet …' : 'Neu verbinden'}
            </Button>
          ) : null}
          {verbindung.stand === 'Getrennt' ? null : (
            <Button size="sm" variant="ghost" aria-label={`Trennen: ${verbindung.konto}`} onClick={onTrennen}>
              Trennen …
            </Button>
          )}
        </div>
        {neuVerbindbar && anbieter?.eingerichtet !== true ? (
          <p className="text-sm text-ink-muted">{verbindung.anbieterName} ist derzeit nicht eingerichtet; neu verbinden geht erst danach.</p>
        ) : null}
      </Card>
    </li>
  )
}

/** One Mandant with the folders its mails are fetched from. */
function MandantOrdner({
  mandant,
  waehlbar,
  onWaehlen,
  onLoesen,
}: {
  mandant: PostfachMandantView
  waehlbar: boolean
  onWaehlen: () => void
  onLoesen: (ordner: PostfachOrdnerView) => void
}) {
  return (
    <li>
      <Card className="grid gap-3 px-4 py-4 sm:px-5">
        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
          <h3 className="min-w-0 text-lg [overflow-wrap:anywhere]">{mandant.name}</h3>
          <Button size="sm" disabled={!waehlbar} aria-label={`Ordner wählen für ${mandant.name}`} onClick={onWaehlen} className="max-sm:w-full">
            Ordner wählen
          </Button>
        </div>
        {mandant.ordner.length === 0 ? (
          <p className="text-ink-muted">Noch kein Ordner zugeordnet.</p>
        ) : (
          <ul className="divide-y divide-line rounded-control border border-line">
            {mandant.ordner.map((ordner) => (
              <li key={ordner.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 px-3.5 py-3">
                <span className="grid min-w-0 flex-[1_1_14rem] gap-0.5">
                  <span className="font-medium [overflow-wrap:anywhere]">{ordner.pfad}</span>
                  <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
                    {ordner.konto} · Abholen ab {formatDate(ordner.abholenAb)} · {zuletztAbgeholt(ordner.letzterAbrufAm)}
                  </span>
                  {ordner.hinweis ? <span className="text-sm text-warning">{ordner.hinweis}</span> : null}
                </span>
                <Button size="sm" variant="ghost" aria-label={`Lösen: ${ordner.pfad} von ${mandant.name}`} onClick={() => onLoesen(ordner)}>
                  Lösen …
                </Button>
              </li>
            ))}
          </ul>
        )}
      </Card>
    </li>
  )
}

/** Choose the provider; the owner of the mailbox then signs in there and allows reading. */
function VerbindenDialog({ anbieter, onClose }: { anbieter: PostfachAnbieterView[]; onClose: () => void }) {
  const [gewaehlt, setGewaehlt] = useState<PostfachAnbieter | undefined>(anbieter.find((entry) => entry.eingerichtet)?.anbieter)
  const [busy, setBusy] = useState(false)
  const [fehler, setFehler] = useState<string | null>(null)
  const name = anbieter.find((entry) => entry.anbieter === gewaehlt)?.name

  async function weiter() {
    if (!gewaehlt) return
    setBusy(true)
    setFehler(null)
    try {
      await zumAnbieter(gewaehlt)
    } catch (error) {
      setFehler(errorText(error, 'Die Anmeldung beim Anbieter ließ sich nicht starten.'))
      setBusy(false)
    }
  }

  return (
    <Dialog
      title="Postfach verbinden"
      description="Wer das Postfach besitzt, meldet sich gleich beim Anbieter an und erlaubt der Anwendung, die E-Mails zu lesen. Die Anwendung liest nur – sie löscht, verschiebt und verschickt nichts."
      onClose={onClose}
    >
      <div className="grid gap-4">
        {gewaehlt ? (
          <ChoiceCards
            legend="Anbieter"
            value={gewaehlt}
            disabled={busy}
            onChange={setGewaehlt}
            options={anbieter.map((entry) => ({
              value: entry.anbieter,
              title: entry.name,
              description: entry.eingerichtet ? undefined : 'Nicht eingerichtet.',
              disabled: !entry.eingerichtet,
            }))}
          />
        ) : (
          <Notice>Es ist noch kein Anbieter eingerichtet.</Notice>
        )}
        {fehler ? <Notice kind="error">{fehler}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" disabled={!gewaehlt || busy} aria-busy={busy} onClick={() => void weiter()}>
          {busy ? 'Wird weitergeleitet …' : name ? `Weiter zu ${name}` : 'Weiter'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}

function TrennenDialog({ verbindung, onClose, onDone }: { verbindung: PostfachVerbindungView; onClose: () => void; onDone: () => void }) {
  const trennen = useTrennePostfach()

  return (
    <Dialog title={`Postfach ${verbindung.konto} trennen?`} onClose={onClose}>
      <div className="grid gap-3">
        <p>
          Danach holt die Anwendung aus diesem Postfach nichts mehr ab, und ihr Zugang wird hier entfernt. Was schon abgeholt ist, bleibt bei den Belegen; die
          Ordner bleiben ihren Mandanten zugeordnet und werden nach einem neuen Verbinden wieder gelesen.
        </p>
        <p className="text-ink-muted">
          Die Zustimmung lässt sich zusätzlich beim Anbieter entziehen: in den Kontoeinstellungen von {verbindung.anbieterName} unter den verbundenen Apps.
        </p>
        {trennen.error ? <Notice kind="error">{errorText(trennen.error)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={trennen.isPending} aria-busy={trennen.isPending} onClick={() => trennen.mutate(verbindung.id, { onSuccess: onDone })}>
          {trennen.isPending ? 'Wird getrennt …' : 'Trennen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}

function LoesenDialog({
  mandant,
  ordner,
  onClose,
  onDone,
}: {
  mandant: PostfachMandantView
  ordner: PostfachOrdnerView
  onClose: () => void
  onDone: () => void
}) {
  const loesen = useOrdnerLoesen(mandant.mandantId)

  return (
    <Dialog title={`Ordner „${ordner.pfad}“ lösen?`} onClose={onClose}>
      <div className="grid gap-3">
        <p>
          Aus diesem Ordner wird für {mandant.name} nichts mehr abgeholt. Was schon abgeholt ist, bleibt bei den Belegen.
        </p>
        {loesen.error ? <Notice kind="error">{errorText(loesen.error)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={loesen.isPending} aria-busy={loesen.isPending} onClick={() => loesen.mutate(ordner.id, { onSuccess: onDone })}>
          {loesen.isPending ? 'Wird gelöst …' : 'Lösen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}

const ordnerSchema = z.object({
  verbindungId: z.string().min(1, 'Bitte das Postfach wählen.'),
  ordnerKennung: z.string().min(1, 'Bitte den Ordner wählen, aus dem abgeholt wird.'),
  abholenAb: z
    .string()
    .min(1, 'Bitte den Tag angeben, ab dem E-Mails abgeholt werden.')
    .refine((tag) => tag <= heute(), 'Der Tag darf nicht in der Zukunft liegen. Bitte heute oder einen früheren Tag wählen.'),
})

type OrdnerWerte = z.infer<typeof ordnerSchema>

/** Which folder of which mailbox a Mandant gets, and from which day on its mails are fetched. */
function OrdnerWaehlenDialog({
  mandant,
  verbindungen,
  onClose,
  onDone,
}: {
  mandant: PostfachMandantView
  verbindungen: PostfachVerbindungView[]
  onClose: () => void
  onDone: (ordner: PostfachOrdnerView) => void
}) {
  const zuordnen = useOrdnerZuordnen(mandant.mandantId)
  const [fehler, setFehler] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    control,
    setValue,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<OrdnerWerte>({
    resolver: zodResolver(ordnerSchema),
    defaultValues: { verbindungId: verbindungen[0]?.id ?? '', ordnerKennung: '', abholenAb: heute() },
  })
  const verbindungId = useWatch({ control, name: 'verbindungId' })
  const ordner = useQuery({ ...postfachOrdnerWahlQuery(verbindungId), enabled: verbindungId !== '' })

  const speichern = handleSubmit(async (werte) => {
    setFehler(null)
    try {
      onDone(await zuordnen.mutateAsync(werte))
    } catch (error) {
      const felder = error instanceof ApiError ? error.fieldErrors : {}
      let amFeld = false
      for (const feld of ['verbindungId', 'ordnerKennung', 'abholenAb'] as const) {
        const text = felder[feld]?.[0]
        if (text) {
          setError(feld, { message: text })
          amFeld = true
        }
      }
      if (!amFeld) setFehler(errorText(error, 'Der Ordner konnte nicht zugeordnet werden.'))
    }
  })

  return (
    <Dialog
      title={`Ordner wählen für ${mandant.name}`}
      description="Was in diesem Ordner ankommt, holt die Anwendung als Beleg dieses Mandanten ab. Ein Ordner gehört zu genau einem Mandanten."
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(event)} noValidate className="grid gap-4">
        <SelectField
          label="Postfach"
          error={errors.verbindungId?.message}
          {...register('verbindungId', { onChange: () => setValue('ordnerKennung', '') })}
        >
          {verbindungen.map((verbindung) => (
            <option key={verbindung.id} value={verbindung.id}>
              {verbindung.konto} ({verbindung.anbieterName})
            </option>
          ))}
        </SelectField>

        {ordner.error ? (
          <div className="grid justify-items-start gap-2">
            <Notice kind="error">{errorText(ordner.error, 'Die Ordner des Postfachs ließen sich nicht lesen.')}</Notice>
            <Button size="sm" onClick={() => void ordner.refetch()}>
              Erneut versuchen
            </Button>
          </div>
        ) : (
          <SelectField
            label="Ordner"
            disabled={ordner.isPending}
            error={errors.ordnerKennung?.message}
            hint={ordner.isPending ? 'Die Ordner werden beim Anbieter gelesen …' : ordner.data.length === 0 ? 'In diesem Postfach gibt es keinen Ordner.' : undefined}
            {...register('ordnerKennung')}
          >
            <option value="">{ordner.isPending ? 'Wird geladen …' : 'Bitte wählen'}</option>
            {(ordner.data ?? []).map((wahl) => {
              const fremd = wahl.mandantId !== null && wahl.mandantId !== mandant.mandantId
              const eigen = wahl.mandantId === mandant.mandantId
              return (
                <option key={wahl.kennung} value={wahl.kennung} disabled={fremd || wahl.gemeinsam}>
                  {wahl.pfad}
                  {wahl.gemeinsam
                    ? ' – gemeinsamer Ordner'
                    : fremd
                      ? ` – bei ${wahl.mandantName ?? 'einem anderen Mandanten'}`
                      : eigen
                        ? ' – schon zugeordnet'
                        : ''}
                </option>
              )
            })}
          </SelectField>
        )}

        <DateField
          label="Abholen ab"
          max={heute()}
          error={errors.abholenAb?.message}
          hint="E-Mails, die ab diesem Tag eingegangen sind, werden abgeholt."
          {...register('abholenAb')}
        />

        {fehler ? <Notice kind="error">{fehler}</Notice> : null}

        <DialogActions className="mt-2">
          <Button onClick={onClose} disabled={isSubmitting}>
            Abbrechen
          </Button>
          <Button type="submit" variant="primary" disabled={isSubmitting || ordner.isPending} aria-busy={isSubmitting}>
            {isSubmitting ? 'Wird zugeordnet …' : 'Zuordnen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
