import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm, type FieldPath } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  datenAus,
  maxUnterlageBytes,
  useUnterlageAendern,
  useUnterlageSpeichern,
  type UnterlageArt,
  type UnterlageDaten,
  type UnterlagenOrt,
  type UnterlageView,
} from '../api/unterlagen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { DateField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { artenAllgemein, artenMandant, hinweisDateiname, hinweisScan, unterlageArten } from './texte.ts'

/**
 * What the dialog does: a new Unterlage, a new version of one (its data taken over, the content new), or a change of the
 * data of a version (never its text – a new text is a new version).
 */
export type UnterlageDialogModus = { modus: 'neu' } | { modus: 'ersetzen'; alte: UnterlageView } | { modus: 'aendern'; unterlage: UnterlageView }

type Quelle = 'pdf' | 'text'

interface Werte {
  titel: string
  art: string
  jahrVon: string
  jahrBis: string
  herausgeber: string
  quelleAdresse: string
  stand: string
  text: string
}

const jahr = (pflicht: boolean) =>
  z
    .string()
    .trim()
    .refine((wert) => (wert === '' ? !pflicht : /^\d{4}$/.test(wert) && Number(wert) >= 2000 && Number(wert) <= 2100), 'Bitte ein Jahr zwischen 2000 und 2100 angeben.')

const schema = z
  .object({
    titel: z.string().trim().min(1, 'Bitte einen Titel eingeben.').max(200, 'Bitte höchstens 200 Zeichen.'),
    art: z.string().min(1, 'Bitte die Art wählen.'),
    jahrVon: jahr(true),
    jahrBis: jahr(false),
    herausgeber: z.string().trim().min(1, 'Bitte angeben, von wem die Unterlage stammt (etwa „Eigene Notiz“).').max(200, 'Bitte höchstens 200 Zeichen.'),
    quelleAdresse: z
      .string()
      .trim()
      .refine((wert) => wert === '' || /^https:\/\/\S+$/.test(wert), 'Bitte eine vollständige https-Adresse angeben oder das Feld leer lassen.'),
    stand: z.string().min(1, 'Bitte das Datum angeben, auf dem die Unterlage steht.'),
    text: z.string(),
  })
  .refine((werte) => werte.jahrBis.trim() === '' || Number(werte.jahrBis) >= Number(werte.jahrVon), {
    path: ['jahrBis'],
    message: '„Bis“ darf nicht vor „von“ liegen.',
  })

const heute = () => new Date().toISOString().slice(0, 10)

function werteAus(vorlage: UnterlageView | null, ort: UnterlagenOrt, jahrVorgabe: number): Werte {
  if (vorlage) {
    const daten = datenAus(vorlage)
    return {
      titel: daten.titel,
      art: daten.art,
      jahrVon: String(daten.jahrVon),
      jahrBis: daten.jahrBis === daten.jahrVon ? '' : String(daten.jahrBis),
      herausgeber: daten.herausgeber,
      quelleAdresse: daten.quelleAdresse ?? '',
      stand: daten.stand,
      text: '',
    }
  }
  return {
    titel: '',
    art: ort.bereich === 'Mandant' ? 'Notiz' : 'Anleitung',
    jahrVon: String(jahrVorgabe),
    jahrBis: '',
    herausgeber: ort.bereich === 'Mandant' ? 'Eigene Notiz' : '',
    quelleAdresse: '',
    stand: heute(),
    text: '',
  }
}

const datenAusWerten = (werte: Werte): UnterlageDaten => ({
  titel: werte.titel.trim(),
  art: werte.art as UnterlageArt,
  jahrVon: Number(werte.jahrVon),
  jahrBis: werte.jahrBis.trim() === '' ? null : Number(werte.jahrBis),
  herausgeber: werte.herausgeber.trim(),
  quelleAdresse: werte.quelleAdresse.trim() || null,
  stand: werte.stand,
})

/** Adding, replacing or changing a Unterlage, in one form; the content is a PDF (with text, or a scan) or a typed text. */
export function UnterlageDialog({
  ort,
  auftrag,
  jahrVorgabe,
  onClose,
  onGespeichert,
}: {
  ort: UnterlagenOrt
  auftrag: UnterlageDialogModus
  jahrVorgabe: number
  onClose: () => void
  onGespeichert: (unterlage: UnterlageView, text: string) => void
}) {
  const speichern = useUnterlageSpeichern(ort)
  const aendern = useUnterlageAendern(ort)
  const vorlage = auftrag.modus === 'ersetzen' ? auftrag.alte : auftrag.modus === 'aendern' ? auftrag.unterlage : null
  const { register, handleSubmit, setError, formState } = useForm<Werte>({
    defaultValues: werteAus(vorlage, ort, jahrVorgabe),
    resolver: zodResolver(schema),
  })
  const [quelle, setQuelle] = useState<Quelle>(ort.bereich === 'Mandant' && auftrag.modus === 'neu' ? 'text' : 'pdf')
  const [datei, setDatei] = useState<File | null>(null)
  const [dateiFehler, setDateiFehler] = useState<string | undefined>()
  const [fehlschlag, setFehlschlag] = useState<string | null>(null)
  const arten = ort.bereich === 'Mandant' ? artenMandant : artenAllgemein
  const mitInhalt = auftrag.modus !== 'aendern'

  const senden = handleSubmit(async (werte) => {
    setFehlschlag(null)
    setDateiFehler(undefined)
    const daten = datenAusWerten(werte)
    if (mitInhalt && quelle === 'pdf' && !datei) {
      setDateiFehler('Bitte eine PDF-Datei wählen.')
      return
    }
    if (mitInhalt && quelle === 'text' && werte.text.trim() === '') {
      setError('text', { message: 'Bitte den Text eingeben.' })
      return
    }

    try {
      if (auftrag.modus === 'aendern') {
        const neu = await aendern.mutateAsync({ id: auftrag.unterlage.id, aenderung: { ...daten, version: auftrag.unterlage.version } })
        onGespeichert(neu, 'Angaben gespeichert.')
        return
      }

      const neu = await speichern.mutateAsync({
        daten,
        inhalt: quelle === 'pdf' && datei ? { datei } : { text: werte.text },
        ersetzt: auftrag.modus === 'ersetzen' ? auftrag.alte.id : undefined,
      })
      onGespeichert(
        neu,
        neu.texterkennung === 'Wartet'
          ? `${auftrag.modus === 'ersetzen' ? 'Neue Fassung gespeichert' : 'Gespeichert'}; der Text des Scans wird gelesen, das kann einige Minuten dauern.`
          : auftrag.modus === 'ersetzen'
            ? 'Neue Fassung gespeichert; sie wird für die Suche vorbereitet.'
            : 'Gespeichert; sie wird für die Suche vorbereitet.',
      )
    } catch (error) {
      if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        for (const [feld, saetze] of Object.entries(error.fieldErrors)) {
          if (feld === 'datei') setDateiFehler(saetze.join(' '))
          else if (feld in werte) setError(feld as FieldPath<Werte>, { message: saetze.join(' ') })
          else setFehlschlag(saetze.join(' '))
        }
        return
      }
      setFehlschlag(errorText(error, 'Die Unterlage konnte nicht gespeichert werden.'))
    }
  })

  const titel =
    auftrag.modus === 'neu'
      ? ort.bereich === 'Mandant'
        ? 'Notiz oder Unterlage hinzufügen'
        : 'Unterlage hinzufügen'
      : auftrag.modus === 'ersetzen'
        ? 'Neue Fassung'
        : 'Angaben ändern'

  return (
    <Dialog
      title={titel}
      size="lg"
      onClose={onClose}
      description={
        auftrag.modus === 'ersetzen'
          ? `Ersetzt „${auftrag.alte.titel}“. Die bisherige Fassung bleibt lesbar und wird nicht mehr durchsucht.`
          : auftrag.modus === 'aendern'
            ? 'Der Text einer Fassung bleibt, wie er ist; für einen neuen Text bitte eine neue Fassung anlegen.'
            : undefined
      }
    >
      <form noValidate onSubmit={(event) => void senden(event)} className="grid gap-4">
        {mitInhalt ? (
          <>
            <Segmented
              label="Inhalt"
              value={quelle}
              onValueChange={setQuelle}
              options={[
                { value: 'text', label: 'Text eingeben' },
                { value: 'pdf', label: 'PDF hochladen' },
              ]}
            />
            {quelle === 'pdf' ? (
              <FilePicker
                label="PDF-Datei"
                accept="application/pdf,.pdf"
                acceptText="PDF"
                hint={`Ein PDF, höchstens ${maxUnterlageBytes / (1024 * 1024)} MB. ${hinweisScan} ${hinweisDateiname}`}
                error={dateiFehler}
                onFiles={(files) => {
                  setDatei(files[0] ?? null)
                  setDateiFehler(undefined)
                }}
              />
            ) : (
              <TextAreaField
                label="Text"
                rows={9}
                hint="Überschriften mit # gliedern den Text; jede Stelle lässt sich später genau zitieren."
                error={formState.errors.text?.message}
                {...register('text')}
              />
            )}
          </>
        ) : null}

        <TextField label="Titel" autoComplete="off" error={formState.errors.titel?.message} {...register('titel')} />
        <div className="grid items-start gap-4 sm:grid-cols-2">
          <SelectField label="Art" error={formState.errors.art?.message} {...register('art')}>
            {arten.map((art) => (
              <option key={art} value={art}>
                {unterlageArten[art]}
              </option>
            ))}
          </SelectField>
          <DateField label="Stand" hint="Das Datum, auf dem die Unterlage steht." error={formState.errors.stand?.message} {...register('stand')} />
        </div>
        <div className="grid items-start gap-4 sm:grid-cols-2">
          <TextField
            label="Veranlagungsjahr"
            inputMode="numeric"
            autoComplete="off"
            className="tabular-nums"
            error={formState.errors.jahrVon?.message}
            {...register('jahrVon')}
          />
          <TextField
            label="Gilt bis Jahr"
            inputMode="numeric"
            autoComplete="off"
            className="tabular-nums"
            hint="Leer lassen, wenn sie nur für ein Jahr gilt."
            error={formState.errors.jahrBis?.message}
            {...register('jahrBis')}
          />
        </div>
        <TextField
          label="Herausgeber oder Quelle"
          autoComplete="off"
          hint="Von wem die Unterlage stammt; steht bei jedem Zitat."
          error={formState.errors.herausgeber?.message}
          {...register('herausgeber')}
        />
        <TextField
          label="Adresse der Quelle"
          type="url"
          autoComplete="off"
          hint="Optional: wo das Original zu finden ist (https://…)."
          error={formState.errors.quelleAdresse?.message}
          {...register('quelleAdresse')}
        />

        {fehlschlag ? <Notice kind="error">{fehlschlag}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={formState.isSubmitting}>
            {formState.isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
