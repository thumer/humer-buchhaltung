import { zodResolver } from '@hookform/resolvers/zod'
import { useEffect, useEffectEvent, type ReactNode } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { TextButton } from '../../../ui/Button.tsx'
import { DateField, MoneyField, SelectField, TextField } from '../../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Amount, Card } from '../../../ui/Layout.tsx'
import { zahlungswege } from '../../buchung/werte.ts'
import { betraegeAusBrutto, meldezeitraumIdVon, stichtag, summeBuchung, toCents } from '../../calc.ts'
import { SicherheitBadge } from '../../components/StatusBadge.tsx'
import type { Beleg, BuchungEingabe, Eingangsvorgang, Meldezeitraum, PositionEingabe, PrototypStammdaten, Sicherheit } from '../../model.ts'
import { steuerschluesselVon } from '../../regelwerk.ts'
import { eingabeMitKorrektur, feldSicherheit, korrekturSchema, type GepruefteKorrektur, type Korrektur } from './vorgang.ts'

/** Asks the open correction form to put the cursor into the first amount. */
export interface BetragFokus {
  vorgangId: string
  /** Counts up with every request, so that asking twice focuses twice. */
  mal: number
}

/**
 * The prepared Buchung in words, to compare with the Beleg next to it: partner, dates, each
 * position with its Kategorie and tax key explained, and the sums. With a `korrektur` the fields
 * recognition typically misreads become editable; the form submits by confirming.
 */
export function BuchungAnsicht({
  vorgang,
  stammdaten,
  beleg,
  meldezeitraeume,
  korrektur,
  formId,
  betragFokus,
  onKorrigieren,
  onKorrekturChange,
  onVerwerfen,
  onBestaetigen,
}: {
  vorgang: Eingangsvorgang
  stammdaten: PrototypStammdaten
  beleg?: Beleg
  meldezeitraeume: readonly Meldezeitraum[]
  /** Set while the person corrects the proposal. */
  korrektur?: Korrektur
  formId: string
  betragFokus?: BetragFokus
  onKorrigieren: () => void
  onKorrekturChange: (korrektur: Korrektur) => void
  onVerwerfen: () => void
  onBestaetigen: (eingabe: BuchungEingabe) => void
}) {
  const vorschlag = vorgang.vorschlag
  const partner = stammdaten.partner.find((entry) => entry.id === vorschlag.partnerId)
  const anlage = stammdaten.anlagen.find((entry) => entry.id === vorschlag.anlageId)
  const sicherheit = feldSicherheit(beleg)
  // While correcting, the dates that decide the period may change: the period follows them.
  const eingabe = (korrektur && eingabeMitKorrektur(vorschlag, korrektur)) || vorschlag
  const zeitraum = meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(eingabe)))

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
          : 'So wird gebucht, wenn der Vorgang bestätigt wird.'}
      </p>

      <dl className="mt-4 grid gap-3">
        <Angabe label="Partner">{partner?.name ?? 'Noch nicht erkannt'}</Angabe>
        <Angabe label="Art">{vorschlag.art}</Angabe>
        {korrektur ? null : (
          <>
            <Angabe label="Belegnummer" sicherheit={sicherheit.belegnummer}>
              {vorschlag.belegnummer || '–'}
            </Angabe>
            <Angabe label="Belegdatum" sicherheit={sicherheit.belegdatum}>
              {formatDate(vorschlag.belegdatum)}
            </Angabe>
            {vorschlag.leistungsdatum ? (
              <Angabe label="Leistungsdatum" sicherheit={sicherheit.leistungsdatum} hint="Wann geliefert oder geleistet wurde.">
                {formatDate(vorschlag.leistungsdatum)}
              </Angabe>
            ) : null}
          </>
        )}
        <Angabe label="Bezahlt">
          {zahlungswege[vorschlag.zahlungsweg].label}
          {vorschlag.zahlungsdatum ? ` am ${formatDate(vorschlag.zahlungsdatum)}` : ''}
        </Angabe>
        {anlage ? <Angabe label="Anlage">{anlage.name}</Angabe> : null}
        {zeitraum ? (
          <Angabe label="Gehört zu" hint={zeitraum.status === 'Gemeldet' ? 'Dieser Zeitraum ist schon gemeldet; dorthin lässt sich nichts mehr buchen.' : 'Die Umsatzsteuer-Voranmeldung dieses Zeitraums.'}>
            {zeitraum.bezeichnung}
            {zeitraum.status === 'Gemeldet' ? ' – schon gemeldet' : ''}
          </Angabe>
        ) : null}
      </dl>

      {korrektur ? (
        <KorrekturFormular
          key={vorgang.id}
          vorgang={vorgang}
          stammdaten={stammdaten}
          korrektur={korrektur}
          formId={formId}
          betragFokus={betragFokus}
          onChange={onKorrekturChange}
          onBestaetigen={onBestaetigen}
        />
      ) : (
        <>
          <h4 className="mt-6 font-semibold">{vorschlag.positionen.length === 1 ? 'Position' : `${vorschlag.positionen.length} Positionen`}</h4>
          {vorschlag.positionen.length === 0 ? (
            <p className="mt-2 text-ink-muted">Noch keine Position erkannt.</p>
          ) : (
            <ul className="mt-2 divide-y divide-line border-y border-line">
              {vorschlag.positionen.map((position, index) => (
                <PositionZeile key={index} position={position} stammdaten={stammdaten} betragSicherheit={sicherheit.betrag} />
              ))}
            </ul>
          )}
          <Summen eingabe={vorschlag} />
        </>
      )}
    </Card>
  )
}

function Angabe({ label, hint, sicherheit, children }: { label: string; hint?: string; sicherheit?: Sicherheit; children: ReactNode }) {
  return (
    <div className="grid gap-0.5 sm:grid-cols-[8.5rem_minmax(0,1fr)] sm:gap-4">
      <dt className="text-ink-muted">{label}</dt>
      <dd className="[overflow-wrap:anywhere]">
        <span className="inline-flex flex-wrap items-center gap-x-2 gap-y-1">
          <span>{children}</span>
          {sicherheit && sicherheit !== 'Hoch' ? <SicherheitBadge sicherheit={sicherheit} /> : null}
        </span>
        {hint ? <span className="block text-sm text-ink-muted">{hint}</span> : null}
      </dd>
    </div>
  )
}

function PositionZeile({ position, stammdaten, betragSicherheit }: { position: PositionEingabe; stammdaten: PrototypStammdaten; betragSicherheit: Sicherheit }) {
  const kategorie = stammdaten.kategorien.find((entry) => entry.id === position.kategorieId)
  const steuer = steuerschluesselVon(position.steuerschluessel)
  return (
    <li className="grid gap-1 py-3">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <span className="font-medium [overflow-wrap:anywhere]">{position.bezeichnung}</span>
        <span className="inline-flex items-center gap-2">
          {betragSicherheit !== 'Hoch' ? <SicherheitBadge sicherheit={betragSicherheit} /> : null}
          <Amount value={position.brutto} className="font-medium" />
        </span>
      </div>
      <p className="text-sm text-ink-muted">
        Kategorie {kategorie?.name ?? 'fehlt'} · {steuer.label}
      </p>
      <p className="text-sm text-ink-muted">{steuer.erklaerung}</p>
      {steuer.satzProzent > 0 ? (
        <p className="text-sm text-ink-muted tabular-nums">
          Netto {formatEuro(position.netto)} + Umsatzsteuer {formatEuro(position.ust)}
        </p>
      ) : null}
      {kategorie?.hinweis ? <p className="text-sm text-ink-muted">{kategorie.hinweis}</p> : null}
    </li>
  )
}

function Summen({ eingabe }: { eingabe: Pick<BuchungEingabe, 'positionen'> }) {
  const summe = summeBuchung(eingabe)
  return (
    <dl className="mt-4 ml-auto grid max-w-xs grid-cols-[1fr_auto] gap-x-6 gap-y-1">
      <dt className="text-ink-muted">Netto</dt>
      <dd className="text-right">
        <Amount value={summe.netto} />
      </dd>
      <dt className="text-ink-muted">Umsatzsteuer</dt>
      <dd className="text-right">
        <Amount value={summe.ust} />
      </dd>
      <dt className="mt-1 border-t border-line pt-2 font-semibold">Gesamt</dt>
      <dd className="mt-1 border-t border-line pt-2 text-right text-lg font-semibold">
        <Amount value={summe.brutto} />
      </dd>
    </dl>
  )
}

/** The fields recognition typically misreads, as a form whose submit confirms the Vorgang. */
function KorrekturFormular({
  vorgang,
  stammdaten,
  korrektur,
  formId,
  betragFokus,
  onChange,
  onBestaetigen,
}: {
  vorgang: Eingangsvorgang
  stammdaten: PrototypStammdaten
  korrektur: Korrektur
  formId: string
  betragFokus?: BetragFokus
  onChange: (korrektur: Korrektur) => void
  onBestaetigen: (eingabe: BuchungEingabe) => void
}) {
  const vorschlag = vorgang.vorschlag
  const form = useForm<Korrektur, unknown, GepruefteKorrektur>({ resolver: zodResolver(korrekturSchema), defaultValues: korrektur })
  const werte = useWatch({ control: form.control }) as Korrektur
  const errors = form.formState.errors

  // The page keeps the correction, so that it survives moving to another Vorgang and back.
  const melden = useEffectEvent((aktuell: Korrektur) => onChange(aktuell))
  useEffect(() => melden(werte), [werte])

  const { setFocus } = form
  useEffect(() => {
    if (betragFokus?.vorgangId === vorgang.id) setFocus('positionen.0.brutto')
  }, [betragFokus, vorgang.id, setFocus])

  const kategorien = stammdaten.kategorien.filter((kategorie) => kategorie.art === vorschlag.art)
  const ergebnis = eingabeMitKorrektur(vorschlag, werte)

  return (
    <form
      id={formId}
      noValidate
      className="mt-4 grid gap-4"
      onSubmit={form.handleSubmit((geprueft) => {
        const eingabe = eingabeMitKorrektur(vorschlag, geprueft)
        if (eingabe) onBestaetigen(eingabe)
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

      {vorschlag.positionen.map((position, index) => {
        const steuer = steuerschluesselVon(position.steuerschluessel)
        const brutto = werte.positionen[index]?.brutto ?? null
        const kategorie = kategorien.find((entry) => entry.id === werte.positionen[index]?.kategorieId)
        // The split as it will be booked: as printed while unchanged, otherwise recalculated.
        const aufteilung = brutto === null ? undefined : toCents(brutto) === toCents(position.brutto) ? position : betraegeAusBrutto(brutto, position.steuerschluessel)
        const felder = (
          <div className="grid gap-4">
            <SelectField
              label="Kategorie"
              hint={kategorie?.hinweis}
              error={errors.positionen?.[index]?.kategorieId?.message}
              {...form.register(`positionen.${index}.kategorieId`)}
            >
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
                    aufteilung && steuer.satzProzent > 0
                      ? `Darin ${formatEuro(aufteilung.ust)} Umsatzsteuer (${steuer.satzProzent} %), netto ${formatEuro(aufteilung.netto)}.`
                      : 'Der Betrag laut Beleg, mit Umsatzsteuer.'
                  }
                />
              )}
            />
          </div>
        )
        return vorschlag.positionen.length === 1 ? (
          <div key={index}>{felder}</div>
        ) : (
          <fieldset key={index} className="grid gap-3 border-t border-line pt-4">
            <legend className="mb-1 font-semibold">{position.bezeichnung}</legend>
            {felder}
          </fieldset>
        )
      })}

      {[...new Set(vorschlag.positionen.map((position) => position.steuerschluessel))].map((key) => {
        const steuer = steuerschluesselVon(key)
        return (
          <p key={key} className="text-sm text-ink-muted">
            {steuer.label}: {steuer.erklaerung}
          </p>
        )
      })}

      {ergebnis ? <Summen eingabe={ergebnis} /> : <p className="text-ink-muted">Die Summe erscheint, sobald jeder Betrag eingetragen ist.</p>}
    </form>
  )
}
