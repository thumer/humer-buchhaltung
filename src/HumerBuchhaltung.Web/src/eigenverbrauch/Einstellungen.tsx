import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { useEinstellungenSpeichern, type Bewertungsmethode, type EigenverbrauchJahr, type Preisbestandteil } from '../api/eigenverbrauch.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { ChoiceCards } from '../ui/ChoiceCards.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { CheckField, FieldGroup, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { useToast } from '../ui/Toast.tsx'
import { bestandteile, bewertungText, formatCent, parseCent, preisbestandteilText } from './texte.ts'

const schema = z
  .object({
    methode: z.enum(['EigenerWert', 'Durchschnittspreis']),
    eigenerWertCent: z.string(),
    eigenerWertQuelle: z.string(),
    preisbestandteile: z.array(z.enum(['Energiepreis', 'Grundpreis', 'Netzentgelte', 'AbgabenUndSteuern'])).min(1, 'Bitte mindestens einen Preisbestandteil wählen, üblicherweise den Energiepreis.'),
    preisbestandteileBegruendung: z.string().trim().min(1, 'Bitte begründen, warum genau diese Preisbestandteile zählen.'),
    umsatzsteuer: z.enum(['KeineUmsatzsteuer', 'Umsatzsteuerpflichtig']),
    steuerschluessel: z.string(),
    umsatzsteuerBegruendung: z.string().trim().min(1, 'Bitte begründen, warum die Umsatzsteuer so behandelt wird.'),
    note: z.string(),
  })
  .superRefine((werte, ctx) => {
    if (werte.umsatzsteuer === 'Umsatzsteuerpflichtig' && werte.steuerschluessel === '') {
      ctx.addIssue({ code: 'custom', path: ['steuerschluessel'], message: 'Bitte den Steuerschlüssel wählen, mit dem der Eigenverbrauch versteuert wird.' })
    }

    if (werte.methode !== 'EigenerWert') return
    const cent = werte.eigenerWertCent.trim()
    const quelle = werte.eigenerWertQuelle.trim()
    if (cent !== '' && parseCent(cent) === null) {
      ctx.addIssue({ code: 'custom', path: ['eigenerWertCent'], message: 'Bitte den Wert in Cent angeben, zum Beispiel 2,9 – höchstens drei Nachkommastellen.' })
    } else if (cent === '' && quelle !== '') {
      ctx.addIssue({ code: 'custom', path: ['eigenerWertCent'], message: 'Bitte den eigenen Wert je kWh in Cent angeben, zum Beispiel 2,9.' })
    }

    if (cent !== '' && quelle === '') {
      ctx.addIssue({ code: 'custom', path: ['eigenerWertQuelle'], message: 'Bitte angeben, woher der Wert kommt, zum Beispiel „Durchschnittlicher Einspeisepreis laut Portal“.' })
    }
  })

type Werte = z.infer<typeof schema>

/** One line that says what the settings are, for the closed state. */
export function einstellungenKurz(daten: EigenverbrauchJahr): string {
  const e = daten.einstellungen
  const ust =
    e.umsatzsteuer === 'KeineUmsatzsteuer'
      ? 'ohne Umsatzsteuer (gewählte Behandlung, mit dem Steuerberater klären)'
      : `mit Umsatzsteuer (${daten.steuerschluessel.find((key) => key.code === e.steuerschluessel)?.label ?? e.steuerschluessel})`
  if (e.methode === 'EigenerWert') {
    const wert = e.eigenerWertCent !== null ? `${formatCent(e.eigenerWertCent / 100)} je kWh${e.eigenerWertZuPruefen ? ', aus dem Vorjahr – bitte prüfen' : ''}` : 'Wert noch nicht eingetragen'
    return `${bewertungText.EigenerWert}: ${wert} · ${ust}`
  }

  const teile = bestandteile(e.preisbestandteile).map((teil) => preisbestandteilText[teil])
  return `${bewertungText.Durchschnittspreis} · zählt: ${teile.join(', ')} · ${ust}`
}

/**
 * The settings of the valuation, folded away but visible as what they are: how the kWh are valued – an own value per kWh
 * with its source, or the purchase price of the supplier's invoices –, and how the Umsatzsteuer is treated and why. All are
 * stated choices for the tax adviser, which the software does not decide. Opens by itself while the own value is missing
 * or waits to be confirmed.
 */
export function Einstellungen({ mandantId, standortId, daten, gesperrt }: { mandantId: string; standortId: string | undefined; daten: EigenverbrauchJahr; gesperrt: boolean }) {
  const fehltWert = !gesperrt && daten.berechnung.fehlt.some((entry) => entry === 'EigenerWert' || entry === 'EigenerWertPruefen')
  const [offen, setOffen] = useState(fehltWert)
  return (
    <Disclosure label={gesperrt ? 'Einstellungen ansehen' : 'Einstellungen ansehen und ändern'} summary={einstellungenKurz(daten)} open={offen || fehltWert} onOpenChange={setOffen}>
      {gesperrt ? <Lesen daten={daten} /> : <Formular key={daten.version} mandantId={mandantId} standortId={standortId} daten={daten} />}
    </Disclosure>
  )
}

function Lesen({ daten }: { daten: EigenverbrauchJahr }) {
  const e = daten.einstellungen
  return (
    <dl className="grid gap-3">
      <div>
        <dt className="font-semibold">Bewertung</dt>
        <dd>
          {daten.berechnung.bewertung ?? bewertungText[e.methode]} {daten.rundungsregel}
        </dd>
      </div>
      {e.methode === 'Durchschnittspreis' ? (
        <div>
          <dt className="font-semibold">Preisbestandteile: {bestandteile(e.preisbestandteile).map((teil) => preisbestandteilText[teil]).join(', ')}</dt>
          <dd className="text-ink-muted">{e.preisbestandteileBegruendung}</dd>
        </div>
      ) : null}
      <div>
        <dt className="font-semibold">{einstellungenKurz(daten).split(' · ').at(-1)}</dt>
        <dd className="text-ink-muted">{e.umsatzsteuerBegruendung}</dd>
      </div>
    </dl>
  )
}

const centFormat = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 3 })

function Formular({ mandantId, standortId, daten }: { mandantId: string; standortId: string | undefined; daten: EigenverbrauchJahr }) {
  const speichern = useEinstellungenSpeichern(mandantId, standortId)
  const toast = useToast()
  const [fehler, setFehler] = useState<string | null>(null)
  const e = daten.einstellungen
  const {
    register,
    handleSubmit,
    setError,
    control,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<Werte>({
    resolver: zodResolver(schema),
    defaultValues: {
      methode: e.methode,
      eigenerWertCent: e.eigenerWertCent !== null ? centFormat.format(e.eigenerWertCent) : '',
      eigenerWertQuelle: e.eigenerWertQuelle ?? '',
      preisbestandteile: bestandteile(e.preisbestandteile),
      preisbestandteileBegruendung: e.preisbestandteileBegruendung,
      umsatzsteuer: e.umsatzsteuer,
      steuerschluessel: e.steuerschluessel ?? '',
      umsatzsteuerBegruendung: e.umsatzsteuerBegruendung,
      note: e.note ?? '',
    },
  })
  const methode = useWatch({ control, name: 'methode' })
  const steuerpflichtig = useWatch({ control, name: 'umsatzsteuer' }) === 'Umsatzsteuerpflichtig'
  // A value carried over from last year is confirmed by saving it unchanged.
  const bestaetigen = e.eigenerWertZuPruefen && !isDirty

  const absenden = handleSubmit(async (werte) => {
    setFehler(null)
    const eigener = werte.methode === 'EigenerWert'
    try {
      await speichern.mutateAsync({
        ziel: { jahr: daten.jahr, standortId: daten.standortId, version: daten.version },
        eingabe: {
          methode: werte.methode,
          eigenerWertCent: eigener ? parseCent(werte.eigenerWertCent) : null,
          eigenerWertQuelle: eigener ? werte.eigenerWertQuelle.trim() || null : null,
          preisbestandteile: werte.preisbestandteile.join(', '),
          preisbestandteileBegruendung: werte.preisbestandteileBegruendung,
          umsatzsteuer: werte.umsatzsteuer,
          steuerschluessel: werte.umsatzsteuer === 'Umsatzsteuerpflichtig' ? werte.steuerschluessel : null,
          umsatzsteuerBegruendung: werte.umsatzsteuerBegruendung,
          note: werte.note.trim() || null,
        },
      })
      toast({ text: bestaetigen ? `Wert für ${daten.jahr} bestätigt.` : 'Einstellungen gespeichert; das Ergebnis ist neu gerechnet.' })
    } catch (error) {
      const zugeordnet = Object.entries(error instanceof ApiError ? error.fieldErrors : {}).filter(([name]) => name in werte)
      zugeordnet.forEach(([name, messages]) => setError(name as keyof Werte, { message: messages.join(' ') }))
      if (zugeordnet.length === 0) setFehler(errorText(error, 'Die Einstellungen konnten nicht gespeichert werden.'))
    }
  })

  return (
    <form onSubmit={(event) => void absenden(event)} noValidate className="grid max-w-prose gap-5">
      <Controller
        control={control}
        name="methode"
        render={({ field }) => (
          <ChoiceCards<Bewertungsmethode>
            legend="Wie die kWh bewertet werden"
            hint="Eine gewählte Bewertung, mit dem Steuerberater klären. Sie gilt für dieses Jahr; ein neues Jahr übernimmt sie."
            name="bewertung"
            value={field.value}
            onChange={field.onChange}
            options={[
              {
                value: 'EigenerWert',
                title: bewertungText.EigenerWert,
                description: 'Ein Wert in Cent mit seiner Quelle, zum Beispiel der durchschnittliche Einspeisepreis des Jahres laut Portal. Rechnungen sind dafür nicht nötig.',
              },
              {
                value: 'Durchschnittspreis',
                title: bewertungText.Durchschnittspreis,
                description: 'Energiekosten netto ÷ gekaufte kWh aller Rechnungen des Jahres, über einen Wechsel des Lieferanten hinweg.',
              },
            ]}
          />
        )}
      />
      {methode === 'EigenerWert' ? (
        <>
          {e.eigenerWertZuPruefen ? (
            <Notice kind="warning">
              Der Wert ist aus dem Vorjahr vorgeschlagen. Bitte für {daten.jahr} prüfen; unverändert gespeichert gilt er als bestätigt.
            </Notice>
          ) : null}
          <TextField
            label="Wert je kWh in Cent"
            hint="Netto, bis zu drei Nachkommastellen. Gerechnet wird mit dem Wert, wie er eingetragen ist; nur der Betrag wird auf Cent gerundet."
            inputMode="decimal"
            autoComplete="off"
            error={errors.eigenerWertCent?.message}
            {...register('eigenerWertCent')}
          />
          <TextField label="Quelle des Werts" hint="Zum Beispiel „Durchschnittlicher Einspeisepreis laut Portal“." maxLength={200} error={errors.eigenerWertQuelle?.message} {...register('eigenerWertQuelle')} />
        </>
      ) : (
        <>
          <FieldGroup
            legend="Welche Teile des Strompreises zählen"
            hint="Der Energiepreis ist der Preis je kWh für den Strom selbst. Grundpreis, Netzentgelte und Abgaben fallen für den Netzanschluss an."
            error={errors.preisbestandteile?.message}
          >
            {(Object.keys(preisbestandteilText) as Preisbestandteil[]).map((teil) => (
              <CheckField key={teil} label={preisbestandteilText[teil]} value={teil} {...register('preisbestandteile')} />
            ))}
          </FieldGroup>
          <TextAreaField label="Warum genau diese Teile" error={errors.preisbestandteileBegruendung?.message} {...register('preisbestandteileBegruendung')} />
        </>
      )}
      <p className="text-sm text-ink-muted">{daten.rundungsregel}</p>
      <SelectField
        label="Umsatzsteuer auf den Eigenverbrauch"
        hint="Eine offene Frage an den Steuerberater: Die Software hält beide Behandlungen und entscheidet sie nicht. Ohne Umsatzsteuer bleibt die UVA unberührt."
        error={errors.umsatzsteuer?.message}
        {...register('umsatzsteuer')}
      >
        <option value="KeineUmsatzsteuer">Keine Umsatzsteuer (wie bisher erklärt)</option>
        <option value="Umsatzsteuerpflichtig">Umsatzsteuerpflichtig</option>
      </SelectField>
      {steuerpflichtig ? (
        <SelectField label="Steuerschlüssel" error={errors.steuerschluessel?.message} {...register('steuerschluessel')}>
          <option value="">Bitte wählen</option>
          {daten.steuerschluessel.map((key) => (
            <option key={key.code} value={key.code}>
              {key.label}
            </option>
          ))}
        </SelectField>
      ) : null}
      <TextAreaField label="Warum so" error={errors.umsatzsteuerBegruendung?.message} {...register('umsatzsteuerBegruendung')} />
      {fehler ? <Notice kind="error">{fehler}</Notice> : null}
      <div>
        <Button type="submit" disabled={isSubmitting || (!isDirty && !bestaetigen)}>
          {isSubmitting ? 'Wird gespeichert …' : bestaetigen ? `Wert für ${daten.jahr} bestätigen` : 'Einstellungen speichern'}
        </Button>
      </div>
    </form>
  )
}
