import { useQuery, useQueryClient } from '@tanstack/react-query'
import { getRouteApi, Link, useNavigate } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client.ts'
import { fehlendeBuchungenQuery } from '../api/vorlagen.ts'
import { errorText } from '../api/queries.ts'
import {
  deleteVerteilung,
  mandantStammdatenQuery,
  saveMandantStammdaten,
  saveVerteilung,
  stammdatenKey,
  stammdatenQuery,
  verteilungenQuery,
  type Verteilung,
} from '../api/stammdaten.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { RechnungseinstellungenSection } from '../rechnungen/Einstellungen.tsx'
import { RecordForm } from '../stammdaten/RecordForm.tsx'
import { RecordSection } from '../stammdaten/RecordSection.tsx'
import * as resources from '../stammdaten/resources.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { cx } from '../ui/cx.ts'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { TextField } from '../ui/Field.tsx'
import { formatAmount, formatDate } from '../ui/format.ts'
import { Amount, Card, PageHeader, RowButton, RowList, RowTitle, Section } from '../ui/Layout.tsx'

export const stammdatenSections = [
  { key: 'allgemein', label: 'Allgemein' },
  { key: 'steuer', label: 'Steuer' },
  { key: 'personen', label: 'Personen' },
  { key: 'bank', label: 'Bankkonten' },
  { key: 'partner', label: 'Geschäftspartner' },
  { key: 'standorte', label: 'Standorte und Anlagen' },
  { key: 'kategorien', label: 'Kategorien' },
  { key: 'vorlagen', label: 'Vorlagen' },
  { key: 'rechnungen', label: 'Rechnungen' },
] as const

export type StammdatenSectionKey = (typeof stammdatenSections)[number]['key']

const route = getRouteApi('/m/$mandantId/stammdaten/$section')

/** The master data of a Mandant: entered once, referred to by everything else. */
export function StammdatenPage() {
  const mandantId = useMandantId()
  const { section } = route.useParams()

  return (
    <>
      <PageHeader title="Stammdaten" lead="Was einmal erfasst und dann immer wieder verwendet wird." />

      <nav aria-label="Bereiche der Stammdaten" className="mt-6 -mx-4 overflow-x-auto px-4 sm:mx-0 sm:px-0">
        <ul className="flex min-w-max gap-1 border-b border-line">
          {stammdatenSections.map((entry) => (
            <li key={entry.key}>
              <Link
                to="/m/$mandantId/stammdaten/$section"
                params={{ mandantId, section: entry.key }}
                className={cx(
                  '-mb-px block border-b-2 px-3 py-2.5 whitespace-nowrap no-underline',
                  entry.key === section ? 'border-accent font-semibold text-accent' : 'border-transparent text-ink-muted hover:text-ink',
                )}
                aria-current={entry.key === section ? 'page' : undefined}
              >
                {entry.label}
              </Link>
            </li>
          ))}
        </ul>
      </nav>

      {section === 'allgemein' ? <GeneralSection mandantId={mandantId} /> : null}
      {section === 'steuer' ? (
        <>
          <RecordSection mandantId={mandantId} resource={resources.steuerprofile} />
          <RecordSection mandantId={mandantId} resource={resources.gsvgAusnahmen} />
        </>
      ) : null}
      {section === 'personen' ? (
        <>
          <RecordSection mandantId={mandantId} resource={resources.personen} />
          <VerteilungSection mandantId={mandantId} />
        </>
      ) : null}
      {section === 'bank' ? <RecordSection mandantId={mandantId} resource={resources.bankkonten} /> : null}
      {section === 'partner' ? <RecordSection mandantId={mandantId} resource={resources.geschaeftspartner} /> : null}
      {section === 'standorte' ? (
        <>
          <RecordSection mandantId={mandantId} resource={resources.standorte} />
          <RecordSection mandantId={mandantId} resource={resources.anlagen} />
          <RecordSection mandantId={mandantId} resource={resources.zaehlpunkte} />
        </>
      ) : null}
      {section === 'kategorien' ? <RecordSection mandantId={mandantId} resource={resources.kategorien} /> : null}
      {section === 'rechnungen' ? <RechnungseinstellungenSection mandantId={mandantId} /> : null}
      {section === 'vorlagen' ? (
        <>
          <RecordSection mandantId={mandantId} resource={resources.vorlagen} />
          <FehltNochSection mandantId={mandantId} />
        </>
      ) : null}
    </>
  )
}

/** Which Buchungen the Vorlagen expect in the chosen year and are not there, each with the way to enter it. */
function FehltNochSection({ mandantId }: { mandantId: string }) {
  const jahr = useJahr()
  const navigate = useNavigate()
  const { data, isPending, error } = useQuery(fehlendeBuchungenQuery(mandantId, jahr))
  const [alle, setAlle] = useState(false)
  const sichtbar = alle ? (data ?? []) : (data ?? []).slice(0, fehlendSichtbar)

  return (
    <Section title={`Fehlt noch ${jahr}`} lead="Zeiträume, für die eine Vorlage eine Buchung erwartet und keine da ist. Gezählt wird 20 Tage nach dem Ende des Zeitraums, weil Rechnungen und Gutschriften später kommen.">
      {isPending ? (
        <Loading />
      ) : error ? (
        <Notice kind="error">{errorText(error)}</Notice>
      ) : data.length === 0 ? (
        <EmptyState title="Nichts fehlt">Für {jahr} ist jede erwartete Buchung da oder ihr Zeitraum noch nicht vorbei.</EmptyState>
      ) : (
        <>
          <RowList>
            {sichtbar.map((eintrag) => (
              <RowButton
                key={`${eintrag.vorlageId}/${eintrag.von}`}
                // The Buchung form takes the Vorlage and the last day of the period from the address.
                onClick={() => void navigate({ to: '/m/$mandantId/buchungen/neu', params: { mandantId }, search: { vorlage: eintrag.vorlageId, leistungsdatum: eintrag.leistungsdatum } })}
              >
                <RowTitle
                  title={`${eintrag.bezeichnung} fehlt`}
                  sub={
                    <>
                      {eintrag.zeitraum} · sonst etwa <Amount value={eintrag.erwartetBrutto} />
                    </>
                  }
                />
                <span className="flex shrink-0 items-center gap-1 font-semibold text-accent">
                  Erfassen
                  <ChevronRight aria-hidden="true" className="size-5" />
                </span>
              </RowButton>
            ))}
          </RowList>
          {data.length > fehlendSichtbar ? (
            // Stays in place when the list opens, so the focus does not get lost.
            <TextButton className="mt-3" aria-expanded={alle} onClick={() => setAlle(!alle)}>
              {alle ? 'Weniger anzeigen' : `Alle ${data.length} fehlenden Buchungen anzeigen`}
            </TextButton>
          ) : null}
        </>
      )}
    </Section>
  )
}

/** How many missing Buchungen show before "Alle anzeigen". */
const fehlendSichtbar = 5

/** Name, address and tax numbers of the Mandant. One record; it is simply filled in and saved. */
function GeneralSection({ mandantId }: { mandantId: string }) {
  const queryClient = useQueryClient()
  const { data, isPending, error, dataUpdatedAt } = useQuery(mandantStammdatenQuery(mandantId))
  const [saved, setSaved] = useState(false)

  return (
    <Section title="Allgemein" lead="So tritt der Mandant gegenüber Finanzamt und Geschäftspartnern auf.">
      {isPending ? (
        <Loading />
      ) : error ? (
        <Notice kind="error">{errorText(error)}</Notice>
      ) : (
        <Card className="p-5">
          {saved ? (
            <Notice kind="success" className="mb-4">
              Stammdaten gespeichert.
            </Notice>
          ) : null}
          <RecordForm
            // Start over with what the server stored, so that "unchanged" is measured against it.
            key={dataUpdatedAt}
            mandantId={mandantId}
            fields={resources.mandantFields}
            data={data}
            submitLabel="Speichern"
            onSubmit={async (values) => {
              setSaved(false)
              await saveMandantStammdaten(mandantId, values)
              await queryClient.invalidateQueries({ queryKey: stammdatenKey(mandantId, 'stammdaten') })
              setSaved(true)
            }}
          />
        </Card>
      )}
    </Section>
  )
}

/** Who gets which share of the result, from which day on. */
function VerteilungSection({ mandantId }: { mandantId: string }) {
  const queryClient = useQueryClient()
  const keys = useQuery(verteilungenQuery(mandantId))
  const persons = useQuery(stammdatenQuery(mandantId, 'personen'))
  const [editing, setEditing] = useState<Verteilung | 'new' | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  const nameOf = (id: string) => {
    const person = persons.data?.find((entry) => entry.id === id)
    return person ? resources.personen.label(person.data) : 'Unbekannt'
  }

  async function done(text: string) {
    await queryClient.invalidateQueries({ queryKey: stammdatenKey(mandantId, 'beteiligungen') })
    setNotice(text)
    setEditing(null)
  }

  return (
    <Section
      title="Beteiligungen"
      lead="Wie das Ergebnis auf die Beteiligten verteilt wird. Eine Änderung ist ein neuer Schlüssel mit eigenem Beginn; frühere Jahre behalten ihren."
      actions={
        <Button onClick={() => setEditing('new')} disabled={!persons.data || persons.data.length === 0}>
          Neuer Verteilungsschlüssel
        </Button>
      }
    >
      <div className="grid gap-4">
        {notice ? <Notice kind="success">{notice}</Notice> : null}
        {keys.isPending ? (
          <Loading />
        ) : keys.error ? (
          <Notice kind="error">{errorText(keys.error)}</Notice>
        ) : keys.data.length === 0 ? (
          <EmptyState title="Noch kein Verteilungsschlüssel erfasst">
            {persons.data?.length === 0 ? 'Dafür müssen zuerst die Personen erfasst sein.' : 'Bei nur einer Person sind es 100 %.'}
          </EmptyState>
        ) : (
          <RowList>
            {keys.data.map((key) => (
              <RowButton key={key.validFrom} onClick={() => setEditing(key)}>
                <RowTitle
                  title={`Ab ${formatDate(key.validFrom)}`}
                  sub={key.anteile.map((anteil) => `${nameOf(anteil.personId)} ${formatPercent(anteil.sharePercent)}`).join(' · ')}
                />
              </RowButton>
            ))}
          </RowList>
        )}
      </div>

      {editing ? (
        <VerteilungDialog
          mandantId={mandantId}
          verteilung={editing === 'new' ? null : editing}
          persons={(persons.data ?? []).map((person) => ({ id: person.id, name: resources.personen.label(person.data) }))}
          onClose={() => setEditing(null)}
          onDone={done}
        />
      ) : null}
    </Section>
  )
}

/** 50 → "50 %", 33.3333 → "33,3333 %". */
function formatPercent(value: number): string {
  return `${Number.isInteger(value) ? String(value) : String(value).replace('.', ',')} %`
}

function VerteilungDialog({
  mandantId,
  verteilung,
  persons,
  onClose,
  onDone,
}: {
  mandantId: string
  verteilung: Verteilung | null
  persons: { id: string; name: string }[]
  onClose: () => void
  onDone: (text: string) => Promise<void>
}) {
  const [validFrom, setValidFrom] = useState(verteilung?.validFrom ?? '')
  const [shares, setShares] = useState<Record<string, string>>(() =>
    Object.fromEntries(persons.map((person) => [person.id, shareText(verteilung?.anteile.find((anteil) => anteil.personId === person.id)?.sharePercent)])),
  )
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Readonly<Record<string, readonly string[]>>>({})

  const parsed = persons.map((person) => ({ personId: person.id, sharePercent: Number((shares[person.id] ?? '').trim().replace(',', '.')) }))
  const given = parsed.filter((_, index) => (shares[persons[index]!.id] ?? '').trim() !== '')
  const sum = given.reduce((total, anteil) => total + (Number.isNaN(anteil.sharePercent) ? 0 : anteil.sharePercent), 0)
  const complete = given.length > 0 && Math.abs(sum - 100) < 0.00005 && given.every((anteil) => !Number.isNaN(anteil.sharePercent))

  async function submit(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      await saveVerteilung(mandantId, { validFrom, anteile: given })
      await onDone(`Verteilungsschlüssel ab ${formatDate(validFrom)} gespeichert.`)
    } catch (failure) {
      if (failure instanceof ApiError && Object.keys(failure.fieldErrors).length > 0) {
        setFieldErrors(failure.fieldErrors)
      } else {
        setError(errorText(failure, 'Der Verteilungsschlüssel konnte nicht gespeichert werden.'))
      }
      setBusy(false)
    }
  }

  async function remove() {
    if (!verteilung) return
    setBusy(true)
    setError(null)
    try {
      await deleteVerteilung(mandantId, verteilung.validFrom)
      await onDone(`Verteilungsschlüssel ab ${formatDate(verteilung.validFrom)} gelöscht.`)
    } catch (failure) {
      setError(errorText(failure, 'Der Verteilungsschlüssel konnte nicht gelöscht werden.'))
      setBusy(false)
    }
  }

  return (
    <Dialog title={verteilung ? `Verteilung ab ${formatDate(verteilung.validFrom)}` : 'Neuer Verteilungsschlüssel'} onClose={onClose}>
      <form onSubmit={submit} noValidate className="grid gap-4">
        <TextField
          label="Gültig ab"
          type="date"
          value={validFrom}
          onChange={(event) => setValidFrom(event.target.value)}
          disabled={verteilung !== null}
          hint={verteilung ? 'Der Beginn eines Schlüssels bleibt; für einen anderen Stichtag einen neuen Schlüssel anlegen.' : undefined}
          error={fieldErrors['validFrom']?.[0]}
          required
        />

        <fieldset className="grid gap-3">
          <legend className="mb-2 text-[0.9375rem] font-semibold">Anteile in Prozent</legend>
          {persons.map((person) => (
            <label key={person.id} className="grid grid-cols-[1fr_7rem] items-center gap-3">
              <span>{person.name}</span>
              <input
                inputMode="decimal"
                autoComplete="off"
                aria-label={`Anteil von ${person.name} in Prozent`}
                className="min-h-11 w-full rounded-control border border-line-strong bg-surface px-3 text-right tabular-nums"
                value={shares[person.id] ?? ''}
                onChange={(event) => setShares((current) => ({ ...current, [person.id]: event.target.value }))}
              />
            </label>
          ))}
          <p className={cx('flex justify-between border-t border-line pt-3 font-semibold', !complete && given.length > 0 && 'text-danger')}>
            <span>Summe</span>
            <span className="tabular-nums">{formatAmount(sum)} %</span>
          </p>
          <p className="text-sm text-ink-muted">Wer nicht beteiligt ist, bleibt leer. Die Summe muss 100 % ergeben.</p>
          {fieldErrors['anteile'] ? (
            <p className="text-sm text-danger" role="alert">
              {fieldErrors['anteile'].join(' ')}
            </p>
          ) : null}
        </fieldset>

        {error ? <Notice kind="error">{error}</Notice> : null}

        <div className="flex flex-wrap items-center justify-between gap-2">
          <div>
            {verteilung ? (
              <TextButton disabled={busy} onClick={() => void remove()}>
                Löschen
              </TextButton>
            ) : null}
          </div>
          <DialogActions className="mt-0">
            <Button onClick={onClose}>Abbrechen</Button>
            <Button type="submit" variant="primary" disabled={busy || !validFrom || !complete}>
              {busy ? 'Wird gespeichert …' : 'Speichern'}
            </Button>
          </DialogActions>
        </div>
      </form>
    </Dialog>
  )
}

function shareText(value: number | undefined): string {
  return value === undefined ? '' : String(value).replace('.', ',')
}
