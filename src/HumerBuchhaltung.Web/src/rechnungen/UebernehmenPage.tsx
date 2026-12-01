import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { FileStack, Plus } from 'lucide-react'
import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { FormProvider, useFieldArray, useForm, useWatch, type FieldPath } from 'react-hook-form'
import { z } from 'zod'
import { belegAccept, useDiscardBeleg, useUploadBeleg } from '../api/belege.ts'
import { buchungenJahrQuery } from '../api/buchungen.ts'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  naechsteNummerQuery,
  rechnungseinstellungenQuery,
  useUebernehmen,
  vorschauQuery,
  type Pflichtangabe,
  type RechnungPositionView,
  type RechnungZahlungsweg,
} from '../api/rechnungen.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import { vermittlungsfaelleQuery, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { useMandantId } from '../app/mandantContext.ts'
import { useVerzoegert } from '../prototype/buchung/useVerzoegert.ts'
import { Button } from '../ui/Button.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, DateField, FieldGroup, SelectField, TextField } from '../ui/Field.tsx'
import { FilePicker } from '../ui/FilePicker.tsx'
import { formatBytes, formatDate } from '../ui/format.ts'
import { Kbd, keyShortcuts, useHotkey } from '../ui/Keyboard.tsx'
import { PageHeader } from '../ui/Layout.tsx'
import { Segmented } from '../ui/Segmented.tsx'
import { useToast } from '../ui/Toast.tsx'
import { FallWahlDialog } from './EntwurfDialoge.tsx'
import { PositionZeile, type KategorieOption } from './Positionen.tsx'
import { Summen } from './Pruefung.tsx'
import { ZurListe } from './RechnungPage.tsx'
import { heute, istDatum } from './texte.ts'
import { entwurfSchema, fallPosition, formFeld, istLeer, leerePosition, zuEingabe, type EntwurfWerte } from './werte.ts'

interface UebernahmeWerte extends EntwurfWerte {
  nummer: string
  rechnungsdatum: string
  faelligAm: string
  bezahlt: boolean
  bezahltAm: string
}

const schema = z
  .object({
    nummer: z.string().trim().min(1, 'Bitte die Nummer angeben, die auf der Rechnung steht.').max(40, 'Bitte höchstens 40 Zeichen.'),
    rechnungsdatum: z.string().refine(istDatum, 'Bitte das Datum der Rechnung angeben.'),
    faelligAm: z.string(),
    bezahlt: z.boolean(),
    bezahltAm: z.string(),
  })
  .and(entwurfSchema)
  .refine((werte) => !werte.bezahlt || istDatum(werte.bezahltAm), {
    path: ['bezahltAm'],
    message: 'Bitte den Tag angeben, an dem das Geld eingegangen ist.',
  })

/** What the server leaves out for an invoice written outside: its issuer details are on the paper. */
const nichtFuerUebernahme = new Set(['AusstellerName', 'AusstellerAnschrift', 'AusstellerUid', 'Bankkonto', 'EmpfaengerAnschrift'])

const locale = 'de-AT'

/**
 * Taking over an invoice written before the application (H-12): its number as printed, dates,
 * customer, the amount lines, and – if already paid – the day of payment; optionally its PDF. It is
 * booked like an issued invoice. The number range of the year continues after it when the number
 * fits the pattern of the settings.
 */
export function UebernehmenPage() {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const toast = useToast()
  const formular = useRef<HTMLFormElement>(null)

  const partnerListe = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const kategorienListe = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const einstellungen = useQuery(rechnungseinstellungenQuery(mandantId))
  const faelle = useQuery(vermittlungsfaelleQuery(mandantId))
  const uebernehmen = useUebernehmen(mandantId)
  const upload = useUploadBeleg(mandantId)

  const form = useForm<UebernahmeWerte>({
    defaultValues: {
      nummer: '',
      rechnungsdatum: '',
      faelligAm: '',
      bezahlt: false,
      bezahltAm: '',
      geschaeftspartnerId: '',
      leistungVon: '',
      leistungBis: '',
      betreff: '',
      text: '',
      positionen: [leerePosition()],
    },
    resolver: zodResolver(schema),
    shouldFocusError: false,
  })
  const { control, register, getValues, setValue, setError, setFocus, handleSubmit, formState } = form
  const positionen = useFieldArray({ control, name: 'positionen' })
  const [weg, setWeg] = useState<RechnungZahlungsweg>('Bank')
  const [beleg, setBeleg] = useState<{
    id: string
    name: string
    size: number
    neu: boolean
  } | null>(null)
  const verwerfen = useDiscardBeleg(mandantId)
  const [belegFehler, setBelegFehler] = useState<string | null>(null)
  const [pickerKey, setPickerKey] = useState(0)
  const [fallWahl, setFallWahl] = useState(false)
  const [fehlschlag, setFehlschlag] = useState<string | null>(null)
  const [befunde, setBefunde] = useState<Pflichtangabe[]>([])

  const alle = useWatch({ control }) as UebernahmeWerte
  const rechnungsjahr = istDatum(alle.rechnungsdatum) ? Number(alle.rechnungsdatum.slice(0, 4)) : new Date().getFullYear()
  const naechste = useQuery(naechsteNummerQuery(mandantId, rechnungsjahr))
  // Only the fields of a draft go to the preview; its date is the invoice date typed.
  const entwurfsteil = (werte: UebernahmeWerte): EntwurfWerte => ({
    geschaeftspartnerId: werte.geschaeftspartnerId,
    leistungVon: werte.leistungVon,
    leistungBis: werte.leistungBis || (istDatum(werte.rechnungsdatum) ? werte.rechnungsdatum : ''),
    betreff: werte.betreff,
    text: werte.text,
    positionen: werte.positionen,
    rechnungsdatum: istDatum(werte.rechnungsdatum) ? werte.rechnungsdatum : '',
    faelligAm: '',
  })
  const gefragt = useVerzoegert(entwurfsteil(alle), 300)
  const { eingabe, index } = useMemo(() => zuEingabe(gefragt), [gefragt])
  const vorschau = useQuery({ ...vorschauQuery(mandantId, eingabe), placeholderData: keepPreviousData })
  // The sums belong to what is typed only once the server answered exactly that; until then nothing is booked.
  const rechnet = vorschau.isPlaceholderData || vorschau.isFetching || JSON.stringify(zuEingabe(entwurfsteil(alle)).eingabe) !== JSON.stringify(eingabe)

  // An Einnahme booked already (Mandant 1: from the take-over of the Quartalsmappen) can become the invoice's Buchung:
  // confirmed, of this customer, no Storno and not cancelled, not of another invoice or yearly transfer, same gross amount.
  const buchungenJahr = useQuery({ ...buchungenJahrQuery(mandantId, rechnungsjahr), enabled: istDatum(alle.rechnungsdatum) && alle.geschaeftspartnerId !== '' })
  const brutto = !rechnet ? (vorschau.data?.summeBrutto ?? null) : null
  const kandidaten = (buchungenJahr.data?.buchungen ?? []).filter(
    (buchung) =>
      buchung.art === 'Einnahme' &&
      buchung.geschaeftspartnerId === alle.geschaeftspartnerId &&
      (buchung.status === 'Geprueft' || buchung.status === 'Gemeldet') &&
      !buchung.stornoVonId &&
      !buchung.storniertDurch &&
      !buchung.rechnung &&
      !buchung.jahresuebernahme &&
      brutto !== null &&
      // The server compares the same and refuses otherwise; here only the cents of the positions are put together.
      Math.round(buchung.positionen.reduce((summe, position) => summe + position.brutto, 0) * 100) === Math.round(brutto * 100),
  )
  const [uebernommeneBuchung, setUebernommeneBuchung] = useState('')
  const gewaehlteBuchung = kandidaten.find((buchung) => buchung.id === uebernommeneBuchung)
  // A number that is not the next of the year is asked about once; changing the number asks again.
  const [nummerFrage, setNummerFrage] = useState<{ nummer: string; erwartet: string; satz: string } | null>(null)
  const nummerOffen = nummerFrage !== null && nummerFrage.nummer === alle.nummer.trim()
  const nummerKnopf = useRef<HTMLButtonElement>(null)
  // The question takes the focus once it can be answered (not while the refused request still counts as running).
  useEffect(() => {
    if (nummerOffen && !uebernehmen.isPending) nummerKnopf.current?.focus()
  }, [nummerOffen, uebernehmen.isPending])
  const jeZeile = useMemo(() => {
    const zeilen = new Map<number, RechnungPositionView>()
    if (vorschau.data && vorschau.data.positionen.length === index.length)
      index.forEach((stelle, gesendet) => zeilen.set(stelle, vorschau.data.positionen[gesendet]!))
    return zeilen
  }, [vorschau.data, index])
  const regelbesteuerung = vorschau.data?.umsatzsteuer === 'Regelbesteuerung'

  const partner = useMemo(
    () => [...(partnerListe.data ?? [])].sort((a, b) => String(a.data['name']).localeCompare(String(b.data['name']), locale)),
    [partnerListe.data],
  )
  const kategorien: KategorieOption[] = (kategorienListe.data ?? [])
    .filter((kategorie) => kategorie.data['kind'] === 'Einnahme' && kategorie.data['isActive'] !== false)
    .map((kategorie) => ({
      id: kategorie.id,
      name: String(kategorie.data['name'] ?? ''),
    }))
  const standardKategorie = kategorien.find((kategorie) => kategorie.id === einstellungen.data?.kategorieId)

  function neuePosition() {
    const anzahl = getValues('positionen').length
    positionen.append(leerePosition(), {
      shouldFocus: true,
      focusName: `positionen.${anzahl}.bezeichnung`,
    })
  }

  function faelleUebernehmen(gewaehlt: VermittlungsfallView[]) {
    setFallWahl(false)
    const jetzt = getValues('positionen')
    if (jetzt.length === 1 && jetzt[0] && istLeer(jetzt[0])) positionen.remove(0)
    const auftraggeber = [...new Set(gewaehlt.map((fall) => fall.auftraggeberId).filter(Boolean))]
    if (!getValues('geschaeftspartnerId') && auftraggeber.length === 1 && auftraggeber[0]) setValue('geschaeftspartnerId', auftraggeber[0])
    positionen.append(gewaehlt.map((fall) => fallPosition(fall.id)))
  }

  function pdfWaehlen(files: File[]) {
    const datei = files[0]
    if (!datei) return
    setBelegFehler(null)
    upload.mutate(
      { file: datei },
      {
        onSuccess: (ergebnis) => {
          if (ergebnis.beleg.zustand !== 'Offen') {
            setBelegFehler('Diese Datei liegt schon bei einer Buchung oder ist verworfen. Bitte das PDF dieser Rechnung wählen.')
            return
          }
          setBeleg({
            id: ergebnis.beleg.id,
            name: datei.name,
            size: datei.size,
            // Only a file uploaded here for the first time is discarded again when another one is chosen.
            neu: !ergebnis.duplicate,
          })
        },
        onError: (error) => setBelegFehler(errorText(error, 'Die Datei konnte nicht hochgeladen werden.')),
      },
    )
  }

  /** Another file instead: the one uploaded here before would wait in the Belegprüfung, so it is discarded (recoverable). */
  function andereDatei() {
    const vorher = beleg
    setBeleg(null)
    setPickerKey((wert) => wert + 1)
    if (!vorher?.neu) return
    verwerfen.mutate(vorher.id, {
      onSuccess: () => toast({ text: `„${vorher.name}“ verworfen; unter Belege lässt es sich wiederherstellen.` }),
      onError: () => toast({ text: `„${vorher.name}“ wartet in der Belegprüfung; dort lässt es sich verwerfen.` }),
    })
  }

  function uebernehmenMit(werte: UebernahmeWerte, nummerBestaetigt = false) {
    if (rechnet) return
    setFehlschlag(null)
    setBefunde([])
    const { eingabe: neu, index: gesendet } = zuEingabe(werte)
    const uebernommen = gewaehlteBuchung !== undefined
    uebernehmen.mutate(
      {
        ...neu,
        nummer: werte.nummer.trim(),
        rechnungsdatum: werte.rechnungsdatum,
        faelligAm: werte.faelligAm || null,
        // An adopted Buchung brings its own day of payment.
        bezahltAm: !uebernommen && werte.bezahlt ? werte.bezahltAm : null,
        zahlungsweg: !uebernommen && werte.bezahlt ? weg : null,
        belegId: beleg?.id ?? null,
        nummerBestaetigt: nummerBestaetigt || undefined,
        buchungId: gewaehlteBuchung?.id ?? null,
      },
      {
        onSuccess: (rechnung) => {
          toast({
            text: `Rechnung ${rechnung.nummer} übernommen und gebucht.`,
          })
          void navigate({
            to: '/m/$mandantId/rechnungen/$rechnungId',
            params: { mandantId, rechnungId: rechnung.id },
          })
        },
        onError: (error) => {
          const erwartet = error instanceof ApiError ? error.extensions['erwarteteNummer'] : undefined
          if (typeof erwartet === 'string') {
            // Not the next number of the year: asked once, with the server's sentence; confirming sends it again.
            setNummerFrage({ nummer: werte.nummer.trim(), erwartet, satz: (error as ApiError).fieldErrors['nummer']?.join(' ') ?? error.message })
            return
          }
          if (error instanceof ApiError && Array.isArray(error.extensions['pflichtangaben'])) setBefunde(error.extensions['pflichtangaben'] as Pflichtangabe[])
          if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
            const ohneFeld: string[] = []
            for (const [feld, saetze] of Object.entries(error.fieldErrors)) {
              const name = ['nummer', 'rechnungsdatum', 'faelligAm', 'bezahltAm'].includes(feld)
                ? feld
                : feld === 'buchungId'
                  ? undefined
                  : formFeld(feld, gesendet)
              if (name)
                setError(name as FieldPath<UebernahmeWerte>, {
                  message: saetze.join(' '),
                })
              else ohneFeld.push(...saetze)
            }
            if (ohneFeld.length > 0) setFehlschlag(ohneFeld.join(' '))
            window.setTimeout(() => formular.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), 0)
            return
          }
          setFehlschlag(errorText(error, 'Die Rechnung konnte nicht übernommen werden.'))
        },
      },
    )
  }

  function fokusAufFehler() {
    window.setTimeout(() => formular.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), 0)
  }

  function senden() {
    void handleSubmit((werte) => uebernehmenMit(werte), fokusAufFehler)()
  }

  function nummerBestaetigen() {
    void handleSubmit((werte) => uebernehmenMit(werte, true), fokusAufFehler)()
  }

  useHotkey('Mod+Enter', senden, { enabled: !fallWahl })
  useHotkey('Alt+n', neuePosition, { enabled: !fallWahl })

  function tasten(event: KeyboardEvent<HTMLFormElement>) {
    if (event.key !== 'Enter' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey || event.nativeEvent.isComposing) return
    if (event.target instanceof HTMLInputElement && !['checkbox', 'radio', 'button', 'submit', 'file', 'reset'].includes(event.target.type))
      event.preventDefault()
  }

  const vorschauBefunde = (vorschau.data?.pflichtangaben ?? []).filter((befund) => befund.blockiert && !nichtFuerUebernahme.has(String(befund.code)))
  const errors = formState.errors

  return (
    <>
      <ZurListe />
      <PageHeader
        title="Rechnung übernehmen"
        lead="Für eine Rechnung, die außerhalb der Anwendung geschrieben wurde: Sie wird mit ihrer Nummer übernommen und gebucht wie eine ausgestellte Rechnung."
      />
      {partnerListe.isPending || kategorienListe.isPending || einstellungen.isPending ? (
        <Loading className="mt-8" />
      ) : (
        <FormProvider {...form}>
          <form
            ref={formular}
            noValidate
            onKeyDown={tasten}
            onSubmit={(event) => {
              event.preventDefault()
              senden()
            }}
            className="mt-8 grid max-w-3xl gap-8"
          >
            <Notice>
              Passt die Nummer zum Muster der Einstellungen
              {naechste.data ? ` (etwa ${naechste.data.nummer})` : ''}, geht der Nummernkreis danach mit der nächsten freien Nummer weiter. Eine Nummer in
              anderer Form (etwa „R-17/2026“) bleibt, wie sie ist, und lässt den Nummernkreis unberührt.
            </Notice>

            <section aria-labelledby="uebernahme-rechnung" className="grid gap-4">
              <h2 id="uebernahme-rechnung">Die Rechnung</h2>
              <div className="grid items-start gap-4 sm:grid-cols-2">
                <TextField
                  label="Nummer"
                  autoComplete="off"
                  autoFocus
                  hint="Genau wie auf der Rechnung gedruckt."
                  error={errors.nummer?.message}
                  {...register('nummer')}
                />
                <DateField label="Rechnungsdatum" max={heute()} error={errors.rechnungsdatum?.message} {...register('rechnungsdatum')} />
                <DateField
                  label="Zahlbar bis"
                  hint="Optional; sonst nach dem Zahlungsziel der Einstellungen."
                  error={errors.faelligAm?.message}
                  {...register('faelligAm')}
                />
              </div>
              {nummerOffen && nummerFrage ? (
                <div className="grid gap-3 rounded-control bg-warning-soft px-3.5 py-3" role="status">
                  <p>{nummerFrage.satz}</p>
                  <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
                    <Button id="nummer-bestaetigen" ref={nummerKnopf} onClick={nummerBestaetigen} disabled={uebernehmen.isPending || rechnet}>
                      Ja, „{nummerFrage.nummer}“ stimmt – übernehmen
                    </Button>
                    <Button variant="ghost" onClick={() => setFocus('nummer')}>
                      Nummer ändern
                    </Button>
                  </div>
                </div>
              ) : null}
              <SelectField
                label="Kunde"
                error={errors.geschaeftspartnerId?.message}
                hint="Fehlt der Kunde, zuerst unter Stammdaten → Geschäftspartner anlegen."
                {...register('geschaeftspartnerId')}
              >
                <option value="">Bitte wählen</option>
                {partner.map((eintrag) => (
                  <option key={eintrag.id} value={eintrag.id}>
                    {String(eintrag.data['name'])}
                  </option>
                ))}
              </SelectField>
              <div className="grid items-start gap-4 sm:grid-cols-2">
                <DateField label="Leistung von" hint="Optional, für einen Zeitraum." error={errors.leistungVon?.message} {...register('leistungVon')} />
                <DateField label="Leistung bis" hint="Leer: wie das Rechnungsdatum." error={errors.leistungBis?.message} {...register('leistungBis')} />
              </div>
              <TextField label="Betreff" autoComplete="off" hint="Optional." error={errors.betreff?.message} {...register('betreff')} />
            </section>

            <section aria-labelledby="uebernahme-positionen" className="grid gap-5">
              <div>
                <h2 id="uebernahme-positionen">Beträge</h2>
                <p className="mt-1 text-sm text-ink-muted">Wie auf der Rechnung; eine Zeile genügt, wenn dort nur ein Betrag steht.</p>
              </div>
              <div className="grid gap-6">
                {positionen.fields.map((field, stelle) => (
                  <PositionZeile
                    key={field.id}
                    index={stelle}
                    anzahl={positionen.fields.length}
                    vorschau={jeZeile.get(stelle)}
                    fall={faelle.data?.find((fall) => fall.id === alle.positionen[stelle]?.fallId)}
                    regelbesteuerung={regelbesteuerung}
                    kategorien={kategorien}
                    standardKategorie={standardKategorie}
                    onEntfernen={(zeile) => (getValues('positionen').length > 1 ? positionen.remove(zeile) : positionen.update(0, leerePosition()))}
                    onWeiter={(zeile) => (zeile >= getValues('positionen').length - 1 ? neuePosition() : setFocus(`positionen.${zeile + 1}.bezeichnung`))}
                  />
                ))}
              </div>
              <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
                <Button onClick={neuePosition} aria-keyshortcuts={keyShortcuts('Alt+n')}>
                  <Plus aria-hidden="true" className="size-5" />
                  Zeile
                  <Kbd combo="Alt+n" className="text-ink-muted" />
                </Button>
                <Button onClick={() => setFallWahl(true)} disabled={faelle.isPending}>
                  <FileStack aria-hidden="true" className="size-5" />
                  Vermittlungsfall …
                </Button>
              </div>
              {vorschau.data ? <Summen rechnung={vorschau.data} jahr={rechnungsjahr} rechnet={rechnet} /> : null}
            </section>

            {kandidaten.length > 0 ? (
              <FieldGroup
                legend="Ist diese Einnahme schon gebucht?"
                hint="Gefunden: bestätigte Einnahmen dieses Kunden im selben Jahr mit gleichem Bruttobetrag. Eine davon wird dann die Buchung der Rechnung, statt eine zweite anzulegen; ihr Zahlungstag gilt."
              >
                <label className="grid grid-cols-[auto_1fr] items-start gap-2.5">
                  <input
                    type="radio"
                    name="buchung"
                    className="mt-0.5 size-5 accent-accent"
                    checked={uebernommeneBuchung === '' || !gewaehlteBuchung}
                    onChange={() => setUebernommeneBuchung('')}
                  />
                  <span>Nein, neu buchen</span>
                </label>
                {kandidaten.map((buchung) => (
                  <label key={buchung.id} className="grid grid-cols-[auto_1fr] items-start gap-2.5">
                    <input
                      type="radio"
                      name="buchung"
                      className="mt-0.5 size-5 accent-accent"
                      checked={uebernommeneBuchung === buchung.id}
                      onChange={() => setUebernommeneBuchung(buchung.id)}
                    />
                    <span>
                      Ja, Buchung „{buchung.belegnummer}“ vom {formatDate(buchung.belegdatum)}
                      <small className="block text-sm text-ink-muted">
                        {buchung.zahlungsdatum ? `bezahlt am ${formatDate(buchung.zahlungsdatum)}` : 'noch nicht bezahlt'}
                        {buchung.status === 'Gemeldet' ? ' · schon gemeldet' : ''}
                      </small>
                    </span>
                  </label>
                ))}
              </FieldGroup>
            ) : null}

            <section aria-labelledby="uebernahme-zahlung" className="grid gap-4">
              <h2 id="uebernahme-zahlung">Zahlung und PDF</h2>
              {gewaehlteBuchung ? (
                <p className="text-ink-muted">
                  Bezahlt gilt, was die Buchung „{gewaehlteBuchung.belegnummer}“ sagt:{' '}
                  {gewaehlteBuchung.zahlungsdatum ? `bezahlt am ${formatDate(gewaehlteBuchung.zahlungsdatum)}.` : 'noch nicht bezahlt.'}
                </p>
              ) : (
                <CheckField label="Schon bezahlt" hint="Dann wird sie gleich als bezahlt gebucht." {...register('bezahlt')} />
              )}
              {alle.bezahlt && !gewaehlteBuchung ? (
                <div className="grid items-start gap-4 sm:grid-cols-2">
                  <DateField label="Bezahlt am" max={heute()} error={errors.bezahltAm?.message} {...register('bezahltAm')} />
                  <Segmented<RechnungZahlungsweg>
                    label="Zahlungsweg"
                    value={weg}
                    onValueChange={setWeg}
                    options={[
                      { value: 'Bank', label: 'Bank' },
                      { value: 'Bar', label: 'Bar' },
                    ]}
                  />
                </div>
              ) : null}
              {beleg ? (
                <Notice kind="success">
                  PDF „{beleg.name}“ ({formatBytes(beleg.size)}) hochgeladen; mit dem Übernehmen wird es der Beleg der Rechnung. Bis dahin wartet es in der
                  Belegprüfung – auch wenn diese Seite ohne Übernehmen verlassen wird.{' '}
                  <button type="button" className="text-accent underline underline-offset-[3px]" onClick={andereDatei}>
                    Andere Datei wählen
                  </button>
                </Notice>
              ) : (
                <FilePicker
                  key={pickerKey}
                  label="PDF der Rechnung"
                  hint="Optional. Ohne PDF lässt es sich später bei der Buchung ablegen."
                  accept={belegAccept}
                  acceptText="PDF oder Bild"
                  error={belegFehler ?? undefined}
                  disabled={upload.isPending}
                  onFiles={pdfWaehlen}
                />
              )}
              {upload.isPending ? <Loading>Wird hochgeladen …</Loading> : null}
            </section>

            {vorschauBefunde.length > 0 || befunde.length > 0 ? (
              <Notice kind="warning">
                Es fehlt noch: {(befunde.length > 0 ? befunde.filter((befund) => befund.blockiert) : vorschauBefunde).map((befund) => befund.text).join(' ')}
              </Notice>
            ) : null}
            {fehlschlag ? <Notice kind="error">{fehlschlag}</Notice> : null}

            <div className="flex flex-wrap items-center justify-end gap-x-4 gap-y-2 border-t border-line pt-6 max-sm:[&>button]:flex-1">
              {rechnet ? <p className="text-sm text-ink-muted">Die Beträge werden gerade berechnet; übernommen wird erst mit ihnen.</p> : null}
              <Button
                type="submit"
                variant="primary"
                disabled={uebernehmen.isPending || upload.isPending || rechnet}
                aria-keyshortcuts={keyShortcuts('Mod+Enter')}
              >
                {uebernehmen.isPending ? 'Wird übernommen …' : 'Übernehmen und buchen'}
                <Kbd combo="Mod+Enter" />
              </Button>
            </div>
          </form>

          {fallWahl ? (
            <FallWahlDialog
              faelle={faelle.data ?? []}
              kundeId={alle.geschaeftspartnerId}
              kundeName={partner.find((eintrag) => eintrag.id === alle.geschaeftspartnerId)?.data['name'] as string | undefined}
              schonDa={new Set(alle.positionen.map((position) => position.fallId).filter(Boolean))}
              onClose={() => setFallWahl(false)}
              onUebernehmen={faelleUebernehmen}
            />
          ) : null}
        </FormProvider>
      )}
    </>
  )
}
