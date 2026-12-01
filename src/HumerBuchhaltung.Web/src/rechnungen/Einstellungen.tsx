import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useForm, useWatch, type FieldPath } from 'react-hook-form'
import { z } from 'zod'
import { ApiError, api } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { rechnungseinstellungenQuery, useSaveRechnungseinstellungen, type NummerVorschau, type Rechnungseinstellungen } from '../api/rechnungen.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import { useVerzoegert } from '../prototype/buchung/useVerzoegert.ts'
import { Button } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { Card, Section } from '../ui/Layout.tsx'

interface Werte {
  nummernmuster: string
  mindeststellen: string
  zahlungszielTage: string
  kategorieId: string
  bankkontoId: string
  schlusstext: string
}

const schema = z.object({
  nummernmuster: z.string().trim().min(1, 'Bitte ein Muster angeben, etwa {Jahr}-{Nummer}.').max(30, 'Bitte höchstens 30 Zeichen.'),
  mindeststellen: z.string(),
  zahlungszielTage: z
    .string()
    .refine((wert) => /^\d{1,3}$/.test(wert.trim()) && Number(wert) <= 365, 'Bitte ein Zahlungsziel zwischen 0 und 365 Tagen angeben.'),
  kategorieId: z.string(),
  bankkontoId: z.string(),
  schlusstext: z.string().max(2000, 'Bitte höchstens 2000 Zeichen.'),
})

const werteAus = (daten: Rechnungseinstellungen): Werte => ({
  nummernmuster: daten.nummernmuster ?? '{Jahr}-{Nummer}',
  mindeststellen: String(daten.mindeststellen ?? 3),
  zahlungszielTage: String(daten.zahlungszielTage ?? 14),
  kategorieId: daten.kategorieId ?? '',
  bankkontoId: daten.bankkontoId ?? '',
  schlusstext: daten.schlusstext ?? '',
})

/** How the Mandant writes its invoices, in the Stammdaten: number pattern with the next number, payment term, defaults. */
export function RechnungseinstellungenSection({ mandantId }: { mandantId: string }) {
  const einstellungen = useQuery(rechnungseinstellungenQuery(mandantId))
  // The choices must be there before the form starts, or the stored Kategorie and account would find no option.
  const kategorien = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const konten = useQuery(stammdatenQuery(mandantId, 'bankkonten'))
  const fehler = einstellungen.error ?? kategorien.error ?? konten.error
  // Kept here, above the form that starts over with the stored values, so that the message stays on screen.
  const [gespeichert, setGespeichert] = useState(false)
  return (
    <Section title="Rechnungen" lead="Wie Rechnungen nummeriert werden, wann sie fällig sind und was auf jeder steht.">
      {einstellungen.isPending || kategorien.isPending || konten.isPending ? (
        <Loading />
      ) : fehler || !einstellungen.data ? (
        <Notice kind="error">{errorText(fehler)}</Notice>
      ) : (
        <Card className="grid gap-5 p-5">
          {gespeichert ? <Notice kind="success">Einstellungen gespeichert. Sie gelten für die nächsten Rechnungen.</Notice> : null}
          {/* Starts over with what the server stored, so that „unchanged“ is measured against it. */}
          <Formular key={JSON.stringify(einstellungen.data)} mandantId={mandantId} daten={einstellungen.data} onGespeichert={setGespeichert} />
        </Card>
      )}
    </Section>
  )
}

function Formular({ mandantId, daten, onGespeichert }: { mandantId: string; daten: Rechnungseinstellungen; onGespeichert: (gespeichert: boolean) => void }) {
  const kategorien = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const konten = useQuery(stammdatenQuery(mandantId, 'bankkonten'))
  const save = useSaveRechnungseinstellungen(mandantId)
  const { register, control, handleSubmit, setError, formState } = useForm<Werte>({
    defaultValues: werteAus(daten),
    resolver: zodResolver(schema),
  })
  const [fehlschlag, setFehlschlag] = useState<string | null>(null)
  const jahr = new Date().getFullYear()

  // The next number as the server would write it with what is typed now; nothing is stored. The server offers
  // this only as GET, so the typed pattern (plain text, never personal data) travels in the query.
  const muster = useWatch({ control, name: 'nummernmuster' })
  const stellen = useWatch({ control, name: 'mindeststellen' })
  const frage = useVerzoegert({ muster: muster.trim(), stellen }, 300)
  const beispiel = useQuery({
    queryKey: ['mandanten', mandantId, 'rechnungen', 'naechste-nummer', jahr, frage.muster, frage.stellen],
    queryFn: ({ signal }) =>
      api<NummerVorschau>(
        `/mandanten/${mandantId}/rechnungen/naechste-nummer?${new URLSearchParams({ jahr: String(jahr), muster: frage.muster, mindeststellen: frage.stellen }).toString()}`,
        { signal },
      ),
    enabled: frage.muster !== '',
    placeholderData: keepPreviousData,
    retry: false,
  })
  const musterFehler = beispiel.error instanceof ApiError ? Object.values(beispiel.error.fieldErrors).flat().join(' ') : undefined

  const einnahmeKategorien = (kategorien.data ?? []).filter((kategorie) => kategorie.data['kind'] === 'Einnahme' && kategorie.data['isActive'] !== false)
  const aktiveKonten = (konten.data ?? []).filter((konto) => konto.data['isActive'] !== false || konto.id === daten.bankkontoId)

  const senden = handleSubmit(async (werte) => {
    onGespeichert(false)
    setFehlschlag(null)
    try {
      await save.mutateAsync({
        nummernmuster: werte.nummernmuster.trim(),
        mindeststellen: Number(werte.mindeststellen),
        zahlungszielTage: Number(werte.zahlungszielTage),
        kategorieId: werte.kategorieId || null,
        bankkontoId: werte.bankkontoId || null,
        schlusstext: werte.schlusstext.trim() || null,
      })
      onGespeichert(true)
    } catch (error) {
      if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        for (const [feld, saetze] of Object.entries(error.fieldErrors)) {
          if (feld in werte) setError(feld as FieldPath<Werte>, { message: saetze.join(' ') })
          else setFehlschlag(saetze.join(' '))
        }
        return
      }
      setFehlschlag(errorText(error, 'Die Einstellungen konnten nicht gespeichert werden.'))
    }
  })

  return (
    <form noValidate onSubmit={(event) => void senden(event)} className="grid gap-5">
      <div className="grid items-start gap-4 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
        <TextField
          label="Muster der Nummern"
          autoComplete="off"
          error={formState.errors.nummernmuster?.message ?? musterFehler}
          hint={
            beispiel.data && !musterFehler ? (
              <>
                Nächste Nummer {jahr} wäre <span className="font-semibold text-ink tabular-nums">{beispiel.data.nummer}</span>. {'{Jahr}'} und {'{Nummer}'} je
                einmal, dazwischen Buchstaben oder - / . _
              </>
            ) : (
              <>
                {'{Jahr}'} und {'{Nummer}'} je einmal, dazwischen Buchstaben oder - / . _ – etwa {'{Jahr}-{Nummer}'}.
              </>
            )
          }
          {...register('nummernmuster')}
        />
        <SelectField
          label="Stellen der Nummer"
          hint="Mindestens; mit Nullen davor."
          error={formState.errors.mindeststellen?.message}
          {...register('mindeststellen')}
        >
          {[1, 2, 3, 4, 5, 6].map((anzahl) => (
            <option key={anzahl} value={String(anzahl)}>
              {anzahl} ({String(1).padStart(anzahl, '0')})
            </option>
          ))}
        </SelectField>
      </div>
      <p className="-mt-2 text-sm text-ink-muted">Ein geändertes Muster gilt für die nächsten Nummern; gezählt wird im Jahr weiter.</p>
      <div className="grid items-start gap-4 sm:grid-cols-2">
        <TextField
          label="Zahlungsziel in Tagen"
          inputMode="numeric"
          autoComplete="off"
          className="tabular-nums"
          hint="So viele Tage nach dem Rechnungsdatum ist eine Rechnung fällig."
          error={formState.errors.zahlungszielTage?.message}
          {...register('zahlungszielTage')}
        />
        <SelectField
          label="Kategorie der Einnahmen"
          hint="Vorgabe für jede Position; in der Rechnung änderbar."
          error={formState.errors.kategorieId?.message}
          {...register('kategorieId')}
        >
          <option value="">Keine Vorgabe</option>
          {einnahmeKategorien.map((kategorie) => (
            <option key={kategorie.id} value={kategorie.id}>
              {String(kategorie.data['name'])}
            </option>
          ))}
        </SelectField>
      </div>
      <SelectField
        label="Bankkonto für den Zahlungshinweis"
        hint={aktiveKonten.length === 0 ? 'Zuerst unter „Bankkonten“ ein Konto anlegen.' : 'IBAN und Kontoinhaber stehen auf jeder Rechnung.'}
        error={formState.errors.bankkontoId?.message}
        {...register('bankkontoId')}
      >
        <option value="">Bitte wählen</option>
        {aktiveKonten.map((konto) => (
          <option key={konto.id} value={konto.id}>
            {String(konto.data['label'])}
          </option>
        ))}
      </SelectField>
      <TextAreaField
        label="Schlusssatz"
        rows={2}
        hint="Optional; steht unter jeder Rechnung, etwa „Vielen Dank für die gute Zusammenarbeit.“"
        error={formState.errors.schlusstext?.message}
        {...register('schlusstext')}
      />
      {fehlschlag ? <Notice kind="error">{fehlschlag}</Notice> : null}
      <div className="flex justify-end">
        <Button type="submit" variant="primary" disabled={formState.isSubmitting || !formState.isDirty} className="max-sm:w-full">
          {formState.isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
        </Button>
      </div>
    </form>
  )
}
