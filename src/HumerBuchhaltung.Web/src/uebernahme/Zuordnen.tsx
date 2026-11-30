import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useForm, type UseFormRegister, type FieldErrors } from 'react-hook-form'
import { z } from 'zod'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import {
  fehlerMitPrefix,
  useUebernehmen,
  type UebernahmeAnlageVorschlag,
  type UebernahmeDatei,
  type UebernahmeErgebnis,
  type UebernahmePartnerVorschlag,
  type UebernahmeProbe,
} from '../api/uebernahme.ts'
import { Button } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { SelectField } from '../ui/Field.tsx'
import { formatCount } from '../ui/format.ts'
import { kategorienDerArt, nachName, type Auswahl } from './texte.ts'

/** The value of the partner select that creates a new Geschäftspartner with the name of the workbook. */
const neuAnlegen = 'neu'

const schema = (probe: UebernahmeProbe) =>
  z
    .object({
      partner: z.array(z.object({ geschaeftspartner: z.string(), kategorieEinnahmeId: z.string(), kategorieAusgabeId: z.string() })),
      anlagen: z.array(z.object({ technischeAnlageId: z.string() })),
    })
    .superRefine((werte, context) => {
      probe.partner.forEach((vorschlag, index) => {
        const zeile = werte.partner[index]
        if (!zeile) return
        if (zeile.geschaeftspartner === '') {
          context.addIssue({ code: 'custom', path: ['partner', index, 'geschaeftspartner'], message: `Bitte einen Geschäftspartner für „${vorschlag.name}“ wählen oder neu anlegen.` })
        }
        if (vorschlag.einnahmen > 0 && zeile.kategorieEinnahmeId === '') {
          context.addIssue({ code: 'custom', path: ['partner', index, 'kategorieEinnahmeId'], message: `Bitte die Kategorie für die Einnahmen von „${vorschlag.name}“ wählen.` })
        }
        if (vorschlag.ausgaben > 0 && zeile.kategorieAusgabeId === '') {
          context.addIssue({ code: 'custom', path: ['partner', index, 'kategorieAusgabeId'], message: `Bitte die Kategorie für die Ausgaben von „${vorschlag.name}“ wählen.` })
        }
      })
    })

type Werte = z.infer<ReturnType<typeof schema>>

/**
 * Step 3: which Geschäftspartner and Kategorie each name of the workbook stands for, and which
 * technical Anlage each heading; then the one main action „Übernehmen“. Refusals of the server are
 * shown at the line they are about, everything else above the action.
 */
export function Zuordnen({
  mandantId,
  datei,
  probe,
  ersetzen,
  onFehlerErsetzen,
  onFertig,
}: {
  mandantId: string
  datei: UebernahmeDatei
  probe: UebernahmeProbe
  ersetzen: ReadonlySet<string>
  /** Sentences of the server about the rows to replace; shown at the trial run. */
  onFehlerErsetzen: (saetze: readonly string[]) => void
  onFertig: (ergebnis: UebernahmeErgebnis) => void
}) {
  const uebernehmen = useUebernehmen(mandantId)
  const partnerListe = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const kategorienListe = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const anlagenListe = useQuery(stammdatenQuery(mandantId, 'anlagen'))
  const [fehler, setFehler] = useState<{ oben: readonly string[]; partner: Record<string, readonly string[]>; anlagen: Record<string, readonly string[]> }>({
    oben: [],
    partner: {},
    anlagen: {},
  })

  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<Werte>({
    resolver: zodResolver(schema(probe)),
    defaultValues: {
      partner: probe.partner.map((vorschlag) => ({
        geschaeftspartner: vorschlag.geschaeftspartnerId ?? neuAnlegen,
        kategorieEinnahmeId: vorschlag.kategorieEinnahmeId ?? '',
        kategorieAusgabeId: vorschlag.kategorieAusgabeId ?? '',
      })),
      anlagen: probe.anlagen.map((vorschlag) => ({ technischeAnlageId: vorschlag.technischeAnlageId ?? '' })),
    },
  })

  const zuUebernehmen = probe.neu + ersetzen.size

  const absenden = handleSubmit(async (werte) => {
    setFehler({ oben: [], partner: {}, anlagen: {} })
    onFehlerErsetzen([])
    try {
      const ergebnis = await uebernehmen.mutateAsync({
        datei,
        partner: probe.partner.map((vorschlag, index) => {
          const zeile = werte.partner[index]
          const neu = zeile?.geschaeftspartner === neuAnlegen
          return {
            normalisiert: vorschlag.normalisiert,
            geschaeftspartnerId: neu || !zeile?.geschaeftspartner ? null : zeile.geschaeftspartner,
            neuAnlegen: neu,
            kategorieEinnahmeId: vorschlag.einnahmen > 0 && zeile?.kategorieEinnahmeId ? zeile.kategorieEinnahmeId : null,
            kategorieAusgabeId: vorschlag.ausgaben > 0 && zeile?.kategorieAusgabeId ? zeile.kategorieAusgabeId : null,
          }
        }),
        anlagen: probe.anlagen.map((vorschlag, index) => ({ anlage: vorschlag.anlage, technischeAnlageId: werte.anlagen[index]?.technischeAnlageId || null })),
        ersetzen: [...ersetzen],
      })
      onFertig(ergebnis)
    } catch (error) {
      if (!(error instanceof ApiError) || error.status !== 400) {
        setFehler({ oben: [errorText(error, 'Die Übernahme ist nicht gelungen. Bitte noch einmal versuchen.')], partner: {}, anlagen: {} })
        return
      }

      const felder = error.fieldErrors
      const partner = fehlerMitPrefix(felder, 'partner:')
      const anlagen = fehlerMitPrefix(felder, 'anlage:')
      onFehlerErsetzen(felder['ersetzen'] ?? [])
      // Whatever has no place of its own (the file, an unknown key) stands above the action.
      const oben = Object.entries(felder)
        .filter(([key]) => !key.startsWith('partner:') && !key.startsWith('anlage:') && key !== 'ersetzen')
        .flatMap(([, saetze]) => saetze)
      if (felder['ersetzen']) oben.push('Bitte die Häkchen bei „Vorschlag ersetzen“ im Probelauf prüfen.')
      setFehler({ oben: oben.length > 0 || Object.keys(partner).length > 0 || Object.keys(anlagen).length > 0 ? oben : [error.message], partner, anlagen })
    }
  })

  const laden = partnerListe.isPending || kategorienListe.isPending || anlagenListe.isPending
  const ladeFehler = partnerListe.error ?? kategorienListe.error ?? anlagenListe.error
  if (laden) return <Loading>Die Stammdaten werden geladen …</Loading>
  if (ladeFehler) return <Notice kind="error">{errorText(ladeFehler)}</Notice>

  const partnerAuswahl = nachName(partnerListe.data)
  const anlagenAuswahl = nachName(anlagenListe.data)

  return (
    <form onSubmit={(event) => void absenden(event)} noValidate className="grid gap-6">
      {zuUebernehmen > 0 && probe.partner.length === 0 && probe.anlagen.length === 0 ? (
        <p className="text-ink-muted">Hier ist nichts zuzuordnen: Die neuen Zeilen kommen ohne Geschäftspartner und ohne Anlage.</p>
      ) : null}

      {probe.partner.length > 0 ? (
        <div className="grid gap-3">
          <h3>Geschäftspartner und Kategorien</h3>
          <p className="max-w-prose text-sm text-ink-muted">
            Je Name der Mappe: wer das ist und in welche Kategorie die Zeilen gehen. Vorgeschlagen ist, was zum Namen passt; ein unbekannter Name wird neu angelegt.
          </p>
          <ul className="grid gap-3">
            {probe.partner.map((vorschlag, index) => (
              <PartnerZeile
                key={vorschlag.normalisiert}
                index={index}
                vorschlag={vorschlag}
                partner={partnerAuswahl}
                einnahmeKategorien={kategorienDerArt(kategorienListe.data, 'Einnahme', vorschlag.kategorieEinnahmeId)}
                ausgabeKategorien={kategorienDerArt(kategorienListe.data, 'Ausgabe', vorschlag.kategorieAusgabeId)}
                register={register}
                errors={errors}
                serverFehler={fehler.partner[vorschlag.normalisiert] ?? []}
              />
            ))}
          </ul>
        </div>
      ) : null}

      {probe.anlagen.length > 0 ? (
        <div className="grid gap-3">
          <h3>Anlagen</h3>
          <p className="max-w-prose text-sm text-ink-muted">Je Überschrift der Mappe die technische Anlage, zu der ihre Zeilen gehören; „keine“, wenn sie zu keiner bestimmten gehören.</p>
          <ul className="grid gap-3">
            {probe.anlagen.map((vorschlag, index) => (
              <AnlageZeile key={vorschlag.anlage} index={index} vorschlag={vorschlag} anlagen={anlagenAuswahl} register={register} serverFehler={fehler.anlagen[vorschlag.anlage] ?? []} />
            ))}
          </ul>
        </div>
      ) : null}

      {fehler.oben.length > 0 ? (
        <Notice kind="error">
          <span className="block font-semibold">Nicht übernommen.</span>
          {fehler.oben.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}

      {zuUebernehmen === 0 ? (
        <Notice kind="info">Diese Datei bringt nichts Neues: Alle Zeilen sind schon übernommen oder werden nicht übernommen.</Notice>
      ) : (
        <div className="grid justify-items-start gap-2">
          <p className="text-sm text-ink-muted">
            {formatCount(zuUebernehmen, 'Zeile kommt', 'Zeilen kommen')} als Vorschlag in den Eingang. Gebucht ist erst, was dort bestätigt wird.
          </p>
          <Button type="submit" variant="primary" disabled={isSubmitting} className="max-sm:w-full">
            {isSubmitting ? 'Wird übernommen …' : 'Übernehmen'}
          </Button>
        </div>
      )}
    </form>
  )
}

function PartnerZeile({
  index,
  vorschlag,
  partner,
  einnahmeKategorien,
  ausgabeKategorien,
  register,
  errors,
  serverFehler,
}: {
  index: number
  vorschlag: UebernahmePartnerVorschlag
  partner: Auswahl[]
  einnahmeKategorien: Auswahl[]
  ausgabeKategorien: Auswahl[]
  register: UseFormRegister<Werte>
  errors: FieldErrors<Werte>
  serverFehler: readonly string[]
}) {
  const feldFehler = errors.partner?.[index]
  const anzahl = [
    vorschlag.einnahmen > 0 ? formatCount(vorschlag.einnahmen, 'Einnahme', 'Einnahmen') : null,
    vorschlag.ausgaben > 0 ? formatCount(vorschlag.ausgaben, 'Ausgabe', 'Ausgaben') : null,
  ]
    .filter(Boolean)
    .join(', ')

  return (
    <li className="grid gap-3 rounded-control border border-line p-3 sm:p-4">
      <div>
        <p className="font-semibold [overflow-wrap:anywhere]">{vorschlag.name}</p>
        <p className="text-sm text-ink-muted">{anzahl}</p>
      </div>
      <div className="grid items-start gap-3 sm:grid-cols-2">
        <SelectField label="Geschäftspartner" error={feldFehler?.geschaeftspartner?.message} {...register(`partner.${index}.geschaeftspartner`)}>
          <option value={neuAnlegen}>Neu anlegen: {vorschlag.name}</option>
          {partner.map((entry) => (
            <option key={entry.id} value={entry.id}>
              {entry.name}
            </option>
          ))}
        </SelectField>
        {vorschlag.einnahmen > 0 ? (
          <SelectField label="Kategorie der Einnahmen" error={feldFehler?.kategorieEinnahmeId?.message} {...register(`partner.${index}.kategorieEinnahmeId`)}>
            <option value="">Bitte wählen</option>
            {einnahmeKategorien.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {entry.name}
              </option>
            ))}
          </SelectField>
        ) : null}
        {vorschlag.ausgaben > 0 ? (
          <SelectField label="Kategorie der Ausgaben" error={feldFehler?.kategorieAusgabeId?.message} {...register(`partner.${index}.kategorieAusgabeId`)}>
            <option value="">Bitte wählen</option>
            {ausgabeKategorien.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {entry.name}
              </option>
            ))}
          </SelectField>
        ) : null}
      </div>
      <ServerFehler saetze={serverFehler} />
    </li>
  )
}

function AnlageZeile({
  index,
  vorschlag,
  anlagen,
  register,
  serverFehler,
}: {
  index: number
  vorschlag: UebernahmeAnlageVorschlag
  anlagen: Auswahl[]
  register: UseFormRegister<Werte>
  serverFehler: readonly string[]
}) {
  return (
    <li className="grid gap-2 rounded-control border border-line p-3 sm:p-4">
      <SelectField label={`Anlage zu „${vorschlag.anlage}“`} hint={formatCount(vorschlag.zeilen, 'Zeile', 'Zeilen')} {...register(`anlagen.${index}.technischeAnlageId`)}>
        <option value="">keine</option>
        {anlagen.map((entry) => (
          <option key={entry.id} value={entry.id}>
            {entry.name}
          </option>
        ))}
      </SelectField>
      <ServerFehler saetze={serverFehler} />
    </li>
  )
}

function ServerFehler({ saetze }: { saetze: readonly string[] }) {
  if (saetze.length === 0) return null
  return (
    <div role="alert" className="grid gap-0.5 text-sm text-danger">
      {saetze.map((satz) => (
        <p key={satz}>{satz}</p>
      ))}
    </div>
  )
}
