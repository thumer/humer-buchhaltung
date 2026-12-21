import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useEffect, useEffectEvent, type ReactNode } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { einordnungQuery, type BuchungEingabe, type BuchungPositionView, type BuchungView, type EinordnungFrage } from '../../../api/buchungen.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { betraegeQuery } from '../../../api/regelwerke.ts'
import type { VorschlagView } from '../../../api/vorschlaege.ts'
import { TextButton } from '../../../ui/Button.tsx'
import { DateField, MoneyField, SelectField, TextField } from '../../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Amount, Card } from '../../../ui/Layout.tsx'
import { zahlungswege } from '../../buchung/werte.ts'
import { useVerzoegert } from '../../buchung/useVerzoegert.ts'
import { zaehltLabel } from '../../buchung/Zaehlt.tsx'
import type { PrototypStammdaten } from '../../model.ts'
import { betragsAnfrage, eingabeMitKorrektur, korrekturSchema, regelJahrVon, type GepruefteKorrektur, type Korrektur } from './vorgang.ts'

/** Asks the open correction form to put the cursor into the first amount. */
export interface BetragFokus {
  vorschlagId: string
  /** Counts up with every request, so that asking twice focuses twice. */
  mal: number
}

/**
 * The prepared Buchung in words, to compare with the Beleg next to it: partner, dates, the period it
 * falls into, each position with its Kategorie and Steuerschlüssel explained, and the sums. With a
 * `korrektur` the fields a person typically corrects become editable; the form submits by confirming.
 */
export function BuchungAnsicht({
  vorschlag,
  stammdaten,
  korrektur,
  formId,
  betragFokus,
  onKorrigieren,
  onKorrekturChange,
  onVerwerfen,
  onBestaetigen,
}: {
  vorschlag: VorschlagView
  stammdaten: PrototypStammdaten
  /** Set while the person corrects the proposal. */
  korrektur?: Korrektur
  formId: string
  betragFokus?: BetragFokus
  onKorrigieren: () => void
  onKorrekturChange: (korrektur: Korrektur) => void
  onVerwerfen: () => void
  onBestaetigen: (eingabe: BuchungEingabe) => void
}) {
  const buchung = vorschlag.buchung
  const anlage = stammdaten.anlagen.find((entry) => entry.id === buchung.technischeAnlageId)
  const zaehlt = useZaehltDesVorschlags(buchung, korrektur)

  return (
    <Card className="px-5 py-5">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h3>Vorbereitete Buchung</h3>
        {/* One button that changes its meaning, so that the focus stays on it when it does. */}
        <TextButton onClick={korrektur ? onVerwerfen : onKorrigieren}>{korrektur ? 'Korrektur verwerfen' : 'Korrigieren'}</TextButton>
      </div>
      <p className="mt-1 text-sm text-ink-muted">
        {korrektur
          ? 'Belegnummer, Daten, Kategorie und Betrag so eintragen, wie sie auf dem Beleg stehen. Enter bestätigt mit diesen Angaben.'
          : 'So wird gebucht, wenn der Vorschlag bestätigt wird.'}
      </p>

      <dl className="mt-4 grid gap-3">
        <Angabe label="Partner">{buchung.partnerName || 'Unbekannt'}</Angabe>
        <Angabe label="Art">{buchung.art}</Angabe>
        {korrektur ? null : (
          <>
            <Angabe label="Belegnummer">{buchung.belegnummer || '–'}</Angabe>
            <Angabe label="Belegdatum">{formatDate(buchung.belegdatum)}</Angabe>
            {buchung.leistungsdatum ? (
              <Angabe label="Leistungsdatum" hint="Wann geliefert oder geleistet wurde.">
                {formatDate(buchung.leistungsdatum)}
              </Angabe>
            ) : null}
          </>
        )}
        <Angabe label="Bezahlt">
          {zahlungswege[buchung.zahlungsweg].label}
          {buchung.zahlungsdatum ? ` am ${formatDate(buchung.zahlungsdatum)}` : ' – noch nicht'}
        </Angabe>
        {anlage ? <Angabe label="Anlage">{anlage.name}</Angabe> : null}
        <Angabe
          label="Gehört zu"
          hint={
            buchung.gemeldetIn
              ? 'Dieser Zeitraum ist schon gemeldet. Bestätigt zählt die Buchung trotzdem hier; die Seite „UVA“ zeigt sie als Unterschied zur Meldung.'
              : vorschlag.zeitraum
                ? 'Die Umsatzsteuer-Voranmeldung dieses Zeitraums.'
                : undefined
          }
        >
          {buchung.gemeldetIn ? `${buchung.gemeldetIn} – schon gemeldet` : (vorschlag.zeitraum ?? 'Noch keinem Zeitraum')}
        </Angabe>
        {/* The server's sentence for the dates of the Vorschlag (or of the correction typed): which day decides. */}
        {zaehlt?.satz ? (
          <Angabe label={zaehltLabel} live strong={zaehlt.belegdatumWoanders}>
            {zaehlt.satz}
          </Angabe>
        ) : null}
      </dl>

      {korrektur ? (
        <KorrekturFormular
          key={buchung.id}
          vorschlag={vorschlag}
          stammdaten={stammdaten}
          korrektur={korrektur}
          formId={formId}
          betragFokus={betragFokus}
          onChange={onKorrekturChange}
          onBestaetigen={onBestaetigen}
        />
      ) : (
        <>
          <h4 className="mt-6 font-semibold">{buchung.positionen.length === 1 ? 'Position' : `${buchung.positionen.length} Positionen`}</h4>
          <ul className="mt-2 divide-y divide-line border-y border-line">
            {buchung.positionen.map((position) => (
              <PositionZeile key={position.nr} position={position} stammdaten={stammdaten} />
            ))}
          </ul>
          <Summen netto={summe(buchung.positionen, 'netto')} umsatzsteuer={summe(buchung.positionen, 'umsatzsteuer')} brutto={summe(buchung.positionen, 'brutto')} />
        </>
      )}
    </Card>
  )
}

/** Adds amounts as printed, in cents, for showing the sums of a Beleg. */
function summe(positionen: readonly BuchungPositionView[], feld: 'netto' | 'umsatzsteuer' | 'brutto'): number {
  return positionen.reduce((cents, position) => cents + Math.round(position[feld] * 100), 0) / 100
}

/**
 * Where the Vorschlag would count, as the server says it for its dates – a Vorschlag itself has no `zaehlt` yet. While a
 * correction is typed, for the corrected dates, asked once typing pauses.
 */
function useZaehltDesVorschlags(buchung: BuchungView, korrektur: Korrektur | undefined) {
  const datum = (wert: string | undefined | null) => (wert && /^\d{4}-\d{2}-\d{2}$/.test(wert) ? wert : null)
  const frage = useVerzoegert<EinordnungFrage>(
    {
      art: buchung.art,
      belegdatum: datum(korrektur ? korrektur.belegdatum : buchung.belegdatum),
      leistungsdatum: datum(korrektur ? korrektur.leistungsdatum : buchung.leistungsdatum),
      zahlungsdatum: datum(buchung.zahlungsdatum),
      positionen: buchung.positionen.map((position) => ({
        kategorieId: position.kategorieId,
        netto: position.netto,
        steuerschluessel: position.steuerschluessel,
        umsatzsteuer: position.umsatzsteuer,
        privatanteilProzent: position.privatanteilProzent,
      })),
      exceptBuchungId: buchung.id,
      geschaeftspartnerId: buchung.geschaeftspartnerId || null,
    },
    400,
  )
  return useQuery({ ...einordnungQuery(useMandantId(), frage), placeholderData: keepPreviousData }).data?.zaehlt
}

function Angabe({ label, hint, live, strong, children }: { label: string; hint?: string; live?: boolean; strong?: boolean; children: ReactNode }) {
  return (
    <div className="grid gap-0.5 sm:grid-cols-[8.5rem_minmax(0,1fr)] sm:gap-4">
      <dt className="text-ink-muted">{label}</dt>
      <dd className="[overflow-wrap:anywhere]" aria-live={live ? 'polite' : undefined}>
        <span className={strong ? 'font-medium' : undefined}>{children}</span>
        {hint ? <span className="block text-sm text-ink-muted">{hint}</span> : null}
      </dd>
    </div>
  )
}

function steuerVon(stammdaten: PrototypStammdaten, code: string) {
  return stammdaten.steuerschluessel.find((entry) => entry.key === code)
}

function PositionZeile({ position, stammdaten }: { position: BuchungPositionView; stammdaten: PrototypStammdaten }) {
  const kategorie = stammdaten.kategorien.find((entry) => entry.id === position.kategorieId)
  const steuer = steuerVon(stammdaten, position.steuerschluessel)
  return (
    <li className="grid gap-1 py-3">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <span className="font-medium [overflow-wrap:anywhere]">{position.bezeichnung ?? position.kategorieName}</span>
        <Amount value={position.brutto} className="font-medium" />
      </div>
      <p className="text-sm text-ink-muted">
        Kategorie {position.kategorieName || 'fehlt'} · {steuer?.label ?? position.steuerschluessel}
      </p>
      {steuer ? <p className="text-sm text-ink-muted">{steuer.erklaerung}</p> : null}
      {position.umsatzsteuer !== 0 ? (
        <p className="text-sm text-ink-muted tabular-nums">
          Netto {formatEuro(position.netto)} + Umsatzsteuer {formatEuro(position.umsatzsteuer)}
        </p>
      ) : null}
      {position.privatanteilProzent ? <p className="text-sm text-ink-muted">Privatanteil {position.privatanteilProzent} %</p> : null}
      {kategorie?.hinweis ? <p className="text-sm text-ink-muted">{kategorie.hinweis}</p> : null}
    </li>
  )
}

function Summen({ netto, umsatzsteuer, brutto }: { netto: number; umsatzsteuer: number; brutto: number }) {
  return (
    <dl className="mt-4 ml-auto grid max-w-xs grid-cols-[1fr_auto] gap-x-6 gap-y-1">
      <dt className="text-ink-muted">Netto</dt>
      <dd className="text-right">
        <Amount value={netto} />
      </dd>
      <dt className="text-ink-muted">Umsatzsteuer</dt>
      <dd className="text-right">
        <Amount value={umsatzsteuer} />
      </dd>
      <dt className="mt-1 border-t border-line pt-2 font-semibold">Gesamt</dt>
      <dd className="mt-1 border-t border-line pt-2 text-right text-lg font-semibold">
        <Amount value={brutto} />
      </dd>
    </dl>
  )
}

/**
 * The fields a person typically corrects, as a form whose submit confirms the Vorschlag. A changed
 * gross amount is split by the server with the rule set of the year, as in the Buchung form.
 */
function KorrekturFormular({
  vorschlag,
  stammdaten,
  korrektur,
  formId,
  betragFokus,
  onChange,
  onBestaetigen,
}: {
  vorschlag: VorschlagView
  stammdaten: PrototypStammdaten
  korrektur: Korrektur
  formId: string
  betragFokus?: BetragFokus
  onChange: (korrektur: Korrektur) => void
  onBestaetigen: (eingabe: BuchungEingabe) => void
}) {
  const buchung = vorschlag.buchung
  const form = useForm<Korrektur, unknown, GepruefteKorrektur>({ resolver: zodResolver(korrekturSchema), defaultValues: korrektur })
  const werte = useWatch({ control: form.control }) as Korrektur
  const errors = form.formState.errors

  // The page keeps the correction, so that it survives moving to another Vorschlag and back.
  const melden = useEffectEvent((aktuell: Korrektur) => onChange(aktuell))
  useEffect(() => melden(werte), [werte])

  const { setFocus } = form
  useEffect(() => {
    if (betragFokus?.vorschlagId === buchung.id) setFocus('positionen.0.brutto')
  }, [betragFokus, buchung.id, setFocus])

  // The split as it will be booked, from the server, a moment after typing stops.
  const anfrage = useVerzoegert(betragsAnfrage(buchung, werte), 300)
  const betraege = useQuery({ ...betraegeQuery(regelJahrVon(vorschlag), anfrage), placeholderData: keepPreviousData })
  const kategorien = stammdaten.kategorien.filter((kategorie) => kategorie.art === buchung.art && !kategorie.nichtAnsetzbar)

  return (
    <form
      id={formId}
      noValidate
      className="mt-4 grid gap-4"
      onSubmit={form.handleSubmit((geprueft) => {
        const eingabe = eingabeMitKorrektur(buchung, geprueft, betraege.data?.positionen)
        if (eingabe) onBestaetigen(eingabe)
        else form.setError('positionen.0.brutto', { message: 'Der Betrag wird gerade aufgeteilt. Bitte gleich noch einmal bestätigen.' })
      })}
    >
      <TextField label="Belegnummer" autoComplete="off" error={errors.belegnummer?.message} {...form.register('belegnummer')} />
      <div className="grid gap-4">
        <DateField label="Belegdatum" error={errors.belegdatum?.message} {...form.register('belegdatum')} />
        <DateField
          label="Leistungsdatum"
          hint="Wann geliefert oder geleistet wurde; leer, wenn der Beleg keinen Tag nennt."
          error={errors.leistungsdatum?.message}
          {...form.register('leistungsdatum')}
        />
      </div>

      {buchung.positionen.map((position, index) => {
        const steuer = steuerVon(stammdaten, position.steuerschluessel)
        const kategorie = stammdaten.kategorien.find((entry) => entry.id === werte.positionen[index]?.kategorieId)
        const geteilt = betraege.data?.positionen[index]
        const felder = (
          <div className="grid gap-4">
            <SelectField
              label="Kategorie"
              hint={kategorie?.hinweis}
              error={errors.positionen?.[index]?.kategorieId?.message}
              {...form.register(`positionen.${index}.kategorieId`)}
            >
              {kategorien.some((entry) => entry.id === position.kategorieId) ? null : <option value={position.kategorieId}>{position.kategorieName}</option>}
              {kategorien.map((entry) => (
                <option key={entry.id} value={entry.id}>
                  {entry.name}
                </option>
              ))}
            </SelectField>
            <Controller
              control={form.control}
              name={`positionen.${index}.brutto`}
              render={({ field, fieldState }) => (
                <MoneyField
                  label="Bruttobetrag"
                  allowNegative={false}
                  value={field.value}
                  onValueChange={field.onChange}
                  onBlur={field.onBlur}
                  name={field.name}
                  ref={field.ref}
                  error={fieldState.error?.message}
                  hint={
                    geteilt && geteilt.umsatzsteuer !== 0
                      ? `Darin ${formatEuro(geteilt.umsatzsteuer)} Umsatzsteuer${steuer ? ` (${steuer.label})` : ''}, netto ${formatEuro(geteilt.netto)}.`
                      : 'Der Betrag laut Beleg, mit Umsatzsteuer.'
                  }
                />
              )}
            />
          </div>
        )
        return buchung.positionen.length === 1 ? (
          <div key={position.nr}>{felder}</div>
        ) : (
          <fieldset key={position.nr} className="grid gap-3 border-t border-line pt-4">
            <legend className="mb-1 font-semibold">{position.bezeichnung ?? position.kategorieName}</legend>
            {felder}
          </fieldset>
        )
      })}

      {[...new Set(buchung.positionen.map((position) => position.steuerschluessel))].map((code) => {
        const steuer = steuerVon(stammdaten, code)
        return steuer ? (
          <p key={code} className="text-sm text-ink-muted">
            {steuer.label}: {steuer.erklaerung}
          </p>
        ) : null
      })}

      {betraege.data && betraege.data.positionen.every((position) => position !== null) ? (
        <Summen netto={betraege.data.summe.netto} umsatzsteuer={betraege.data.summe.umsatzsteuer} brutto={betraege.data.summe.brutto} />
      ) : (
        <p className="text-ink-muted">Die Summe erscheint, sobald jeder Betrag eingetragen ist.</p>
      )}
    </form>
  )
}
