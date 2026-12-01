import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { FileStack, Plus } from 'lucide-react'
import { useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { FormProvider, useFieldArray, useForm, useWatch, type FieldPath } from 'react-hook-form'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  rechnungenKeys,
  rechnungseinstellungenQuery,
  useDeleteEntwurf,
  useSaveEntwurf,
  vorschauQuery,
  type RechnungPositionView,
  type RechnungView,
} from '../api/rechnungen.ts'
import { stammdatenQuery, type StoredRecord } from '../api/stammdaten.ts'
import { vermittlungsfaelleQuery, type VermittlungsfallView } from '../api/vermittlungsfaelle.ts'
import { useFokusDanach } from '../prototype/buchung/useFokusDanach.ts'
import { useVerzoegert } from '../prototype/buchung/useVerzoegert.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { DateField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { Kbd, keyShortcuts, useHotkey } from '../ui/Keyboard.tsx'
import { useToast } from '../ui/Toast.tsx'
import { AusstellenDialog } from './AusstellenDialog.tsx'
import { FallWahlDialog, KundeDialog } from './EntwurfDialoge.tsx'
import { PositionZeile, type KategorieOption } from './Positionen.tsx'
import { Summen, VorDemAusstellen } from './Pruefung.tsx'
import { heute, istDatum, plusTage } from './texte.ts'
import { entwurfSchema, fallPosition, formFeld, istLeer, leerePosition, werteAus, zeileVon, zuEingabe, type EntwurfWerte } from './werte.ts'

type Offen = { art: 'fall' } | { art: 'kunde'; partner: StoredRecord | null } | { art: 'ausstellen'; id: string; version: number } | null

const locale = 'de-AT'

/**
 * Writing an invoice as a draft: customer, service period, lines (free or from a Vermittlungsfall),
 * text. While typing the server completes the lines and returns the amounts, what is still missing
 * and the number the invoice would get; nothing is calculated here. „Ausstellen …“ is the one main
 * action: it saves what was typed and asks once more in plain words.
 *
 * Keys: Mod+Enter saves the draft, Alt+N adds a line, Enter in the last field of a line goes on to
 * the next (a new one after the last). Enter alone never sends the form.
 */
export function EntwurfForm({
  mandantId,
  entwurf,
  startDatum,
  startFaellig,
}: {
  mandantId: string
  /** The saved draft, or null for a new one. Read once; the form keeps what is typed. */
  entwurf: RechnungView | null
  /** Invoice date and due date chosen before (they are not stored with a draft). */
  startDatum?: string
  startFaellig?: string
}) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const toast = useToast()
  const fokusDanach = useFokusDanach()
  const formular = useRef<HTMLFormElement>(null)
  const fallKnopf = useRef<HTMLButtonElement>(null)

  const partnerListe = useQuery(stammdatenQuery(mandantId, 'geschaeftspartner'))
  const kategorienListe = useQuery(stammdatenQuery(mandantId, 'kategorien'))
  const einstellungen = useQuery(rechnungseinstellungenQuery(mandantId))
  const faelle = useQuery(vermittlungsfaelleQuery(mandantId))
  const save = useSaveEntwurf(mandantId)
  const remove = useDeleteEntwurf(mandantId)

  const [startwerte] = useState(() => werteAus(entwurf, einstellungen.data?.kategorieId ?? null))
  const form = useForm<EntwurfWerte>({
    defaultValues: startwerte,
    resolver: zodResolver(entwurfSchema),
    shouldFocusError: false,
  })
  const { control, register, getValues, setValue, setError, setFocus, reset, trigger, formState } = form
  const positionen = useFieldArray({ control, name: 'positionen' })

  const [gespeichert, setGespeichert] = useState<{
    id: string
    version: number
  } | null>(entwurf ? { id: entwurf.id, version: entwurf.version } : null)
  const [datum, setDatum] = useState(startDatum && istDatum(startDatum) ? startDatum : heute())
  const [faellig, setFaellig] = useState(startFaellig && istDatum(startFaellig) ? startFaellig : '')
  const [offen, setOffen] = useState<Offen>(null)
  const [fehlschlag, setFehlschlag] = useState<{
    text: string
    neuLaden: boolean
  } | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  const zielTage = einstellungen.data?.zahlungszielTage ?? 14
  const faelligAnzeige = faellig || (istDatum(datum) ? plusTage(datum, zielTage) : '')

  // --- What the server says about what is typed now ---

  const alle = useWatch({ control }) as EntwurfWerte
  const gefragt = useVerzoegert({ werte: alle, datum: istDatum(datum) ? datum : null }, 300)
  const { eingabe, index } = useMemo(() => zuEingabe(gefragt.werte), [gefragt.werte])
  const vorschau = useQuery({
    ...vorschauQuery(mandantId, eingabe, gefragt.datum),
    placeholderData: keepPreviousData,
  })
  const anzeige: RechnungView | undefined = vorschau.data ?? entwurf ?? undefined
  // The server's line for each line of the form, while the answer is for the lines there are now.
  const jeZeile = useMemo(() => {
    const zeilen = new Map<number, RechnungPositionView>()
    if (vorschau.data && vorschau.data.positionen.length === index.length)
      index.forEach((stelle, gesendet) => zeilen.set(stelle, vorschau.data.positionen[gesendet]!))
    return zeilen
  }, [vorschau.data, index])
  const regelbesteuerung = anzeige?.umsatzsteuer === 'Regelbesteuerung'
  const blockiert = (anzeige?.pflichtangaben ?? []).some((befund) => befund.blockiert)

  // --- Lists to choose from ---

  const partner = useMemo(
    () => [...(partnerListe.data ?? [])].sort((a, b) => String(a.data['name']).localeCompare(String(b.data['name']), locale)),
    [partnerListe.data],
  )
  const kunden = partner.filter((eintrag) => eintrag.data['isCustomer'] === true)
  const andere = partner.filter((eintrag) => eintrag.data['isCustomer'] !== true)
  const kategorien: KategorieOption[] = useMemo(
    () =>
      (kategorienListe.data ?? [])
        .filter((kategorie) => kategorie.data['kind'] === 'Einnahme' && kategorie.data['isActive'] !== false)
        .map((kategorie) => ({
          id: kategorie.id,
          name: String(kategorie.data['name'] ?? ''),
        }))
        .sort((a, b) => a.name.localeCompare(b.name, locale)),
    [kategorienListe.data],
  )
  const standardKategorie = kategorien.find((kategorie) => kategorie.id === einstellungen.data?.kategorieId)
  const kundeId = alle.geschaeftspartnerId
  const kunde = partner.find((eintrag) => eintrag.id === kundeId)
  const fallVon = (id: string): VermittlungsfallView | undefined => faelle.data?.find((fall) => fall.id === id)

  // --- Lines ---

  function neuePosition() {
    const anzahl = getValues('positionen').length
    positionen.append(leerePosition(), {
      shouldFocus: true,
      focusName: `positionen.${anzahl}.bezeichnung`,
    })
  }

  function weiter(stelle: number) {
    if (stelle >= getValues('positionen').length - 1) neuePosition()
    else setFocus(`positionen.${stelle + 1}.bezeichnung`)
  }

  function entfernen(stelle: number) {
    const werte = getValues(`positionen.${stelle}`)
    const anzahl = getValues('positionen').length
    if (anzahl <= 1) {
      // The last line is emptied, not removed: an invoice is written line by line.
      positionen.update(0, leerePosition())
      fokusDanach(() => setFocus('positionen.0.bezeichnung'))
    } else {
      positionen.remove(stelle)
      const ziel = stelle < anzahl - 1 ? stelle : stelle - 1
      fokusDanach(() => setFocus(`positionen.${ziel}.bezeichnung`))
    }
    if (istLeer(werte)) return
    const name = werte.fallId ? (fallVon(werte.fallId)?.bezeichnung ?? 'Vermittlungsfall') : werte.bezeichnung.trim()
    toast({
      text: name ? `Position „${name}“ entfernt.` : `Position ${stelle + 1} entfernt.`,
      undo: () =>
        positionen.insert(stelle, werte, {
          shouldFocus: true,
          focusName: `positionen.${stelle}.bezeichnung`,
        }),
    })
  }

  function faelleUebernehmen(gewaehlt: VermittlungsfallView[]) {
    setOffen(null)
    const jetzt = getValues('positionen')
    // An empty first line gives way to the first case.
    if (jetzt.length === 1 && jetzt[0] && istLeer(jetzt[0])) positionen.remove(0)
    const auftraggeber = [...new Set(gewaehlt.map((fall) => fall.auftraggeberId).filter(Boolean))]
    if (!getValues('geschaeftspartnerId') && auftraggeber.length === 1 && auftraggeber[0])
      setValue('geschaeftspartnerId', auftraggeber[0], { shouldDirty: true })
    const erste = getValues('positionen').length
    positionen.append(
      gewaehlt.map((fall) => fallPosition(fall.id)),
      { shouldFocus: true, focusName: `positionen.${erste}.bezeichnung` },
    )
  }

  // --- Saving ---

  function zeigeFehler(error: unknown, gesendet: readonly number[]) {
    if (error instanceof ApiError && error.status === 409) {
      setFehlschlag({ text: error.message, neuLaden: true })
      return
    }
    if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
      const ohneFeld: string[] = []
      for (const [feld, saetze] of Object.entries(error.fieldErrors)) {
        const name = formFeld(feld, gesendet)
        if (name)
          setError(name as FieldPath<EntwurfWerte>, {
            message: saetze.join(' '),
          })
        else ohneFeld.push(...saetze)
      }
      if (ohneFeld.length > 0) setFehlschlag({ text: ohneFeld.join(' '), neuLaden: false })
      fokusAufErstenFehler()
      return
    }
    setFehlschlag({
      text: errorText(error, 'Der Entwurf konnte nicht gespeichert werden. Bitte noch einmal versuchen.'),
      neuLaden: false,
    })
  }

  function fokusAufErstenFehler() {
    window.setTimeout(() => formular.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), 0)
  }

  /** Saves what is typed; the saved draft, or null when it was refused (the reason stands at the fields). */
  async function speichern(): Promise<RechnungView | null> {
    setFehlschlag(null)
    if (!(await trigger())) {
      fokusAufErstenFehler()
      return null
    }
    const werte = getValues()
    const { eingabe: neu, index: gesendet } = zuEingabe(werte)
    try {
      const view = await save.mutateAsync({
        id: gespeichert?.id,
        eingabe: { ...neu, version: gespeichert?.version },
      })
      setGespeichert({ id: view.id, version: view.version })
      reset(werte)
      queryClient.setQueryData(rechnungenKeys.rechnung(mandantId, view.id), view)
      return view
    } catch (error) {
      zeigeFehler(error, gesendet)
      return null
    }
  }

  async function entwurfSpeichern() {
    if (laeuft) return
    setLaeuft(true)
    const view = await speichern()
    setLaeuft(false)
    if (!view) return
    toast({ text: 'Entwurf gespeichert.' })
    if (!entwurf) {
      // A new draft gets its own address, so that it can be opened again.
      void navigate({
        to: '/m/$mandantId/rechnungen/$rechnungId',
        params: { mandantId, rechnungId: view.id },
        search: (vorher) => ({
          ...vorher,
          datum,
          faellig: faellig || undefined,
        }),
        replace: true,
      })
    }
  }

  async function ausstellenBeginnen() {
    if (laeuft) return
    let ziel = gespeichert
    if (formState.isDirty || !ziel) {
      // What is typed is saved first: the draft is issued as it stands on the screen.
      setLaeuft(true)
      const view = await speichern()
      setLaeuft(false)
      if (!view) return
      ziel = { id: view.id, version: view.version }
    }
    setOffen({ art: 'ausstellen', ...ziel })
  }

  function loeschen() {
    if (!gespeichert) {
      void navigate({ to: '/m/$mandantId/rechnungen', params: { mandantId } })
      return
    }
    remove.mutate(gespeichert, {
      onSuccess: (geloescht) => {
        void navigate({
          to: '/m/$mandantId/rechnungen',
          params: { mandantId },
        })
        toast({
          text: 'Entwurf gelöscht.',
          undo: () =>
            save.mutate(
              {
                eingabe: {
                  geschaeftspartnerId: geloescht.empfaenger.geschaeftspartnerId,
                  leistungVon: geloescht.leistungVon,
                  leistungBis: geloescht.leistungBis,
                  betreff: geloescht.betreff,
                  text: geloescht.text,
                  positionen: zuEingabe(werteAus(geloescht)).eingabe.positionen,
                },
              },
              {
                onSuccess: (zurueck) =>
                  void navigate({
                    to: '/m/$mandantId/rechnungen/$rechnungId',
                    params: { mandantId, rechnungId: zurueck.id },
                  }),
                onError: (error) =>
                  toast({
                    text: errorText(error, 'Der Entwurf ließ sich nicht wiederherstellen.'),
                  }),
              },
            ),
        })
      },
      onError: (error) =>
        setFehlschlag({
          text: errorText(error, 'Der Entwurf konnte nicht gelöscht werden.'),
          neuLaden: error instanceof ApiError && error.status === 409,
        }),
    })
  }

  function neuLaden() {
    void queryClient.invalidateQueries({
      queryKey: rechnungenKeys.all(mandantId),
    })
    // The form starts over with what the server has now.
    window.location.reload()
  }

  /** A finding's field: the field of the form, else the place it stands. */
  function zumFeld(feld: string) {
    if (feld === 'rechnungsdatum') {
      document.getElementById('rechnung-datum')?.focus()
      return
    }
    if (feld === 'positionen') {
      fallKnopf.current?.focus()
      return
    }
    const name = formFeld(feld, index)
    if (name) setFocus(name as FieldPath<EntwurfWerte>)
  }

  useHotkey('Mod+Enter', () => void entwurfSpeichern(), {
    enabled: offen === null,
  })
  useHotkey('Alt+n', neuePosition, { enabled: offen === null })

  /** Enter alone in a field does not send the form. */
  function tasten(event: KeyboardEvent<HTMLFormElement>) {
    if (event.key !== 'Enter' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey || event.nativeEvent.isComposing) return
    if (event.target instanceof HTMLInputElement && !['checkbox', 'radio', 'button', 'submit', 'file', 'reset'].includes(event.target.type))
      event.preventDefault()
  }

  const fehlerPositionen = formState.errors.positionen?.root?.message ?? formState.errors.positionen?.message
  const vorschauFehler = vorschau.error instanceof ApiError ? Object.values(vorschau.error.fieldErrors).flat() : []

  return (
    <FormProvider {...form}>
      <div className="mt-8 grid items-start gap-8 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
        <form
          ref={formular}
          noValidate
          onKeyDown={tasten}
          onSubmit={(event) => {
            event.preventDefault()
            void entwurfSpeichern()
          }}
          className="grid gap-8"
          aria-label="Entwurf der Rechnung"
        >
          {entwurf?.korrekturVon ? (
            <Notice>
              Korrektur zu{' '}
              <Link to="/m/$mandantId/rechnungen/$rechnungId" params={{ mandantId, rechnungId: entwurf.korrekturVon.id }}>
                Rechnung {entwurf.korrekturVon.nummer}
              </Link>
              , die storniert ist. Dieser Entwurf bekommt beim Ausstellen eine neue Nummer.
            </Notice>
          ) : null}

          <section aria-labelledby="entwurf-kunde" className="grid gap-4">
            <h2 id="entwurf-kunde">Kunde</h2>
            <SelectField
              label="Rechnung an"
              error={formState.errors.geschaeftspartnerId?.message}
              disabled={partnerListe.isPending}
              {...register('geschaeftspartnerId')}
            >
              <option value="">{partnerListe.isPending ? 'Wird geladen …' : 'Bitte wählen'}</option>
              {kunden.length > 0 ? (
                <optgroup label="Kunden">
                  {kunden.map((eintrag) => (
                    <option key={eintrag.id} value={eintrag.id}>
                      {String(eintrag.data['name'])}
                    </option>
                  ))}
                </optgroup>
              ) : null}
              {andere.length > 0 ? (
                <optgroup label="Weitere Geschäftspartner">
                  {andere.map((eintrag) => (
                    <option key={eintrag.id} value={eintrag.id}>
                      {String(eintrag.data['name'])}
                    </option>
                  ))}
                </optgroup>
              ) : null}
            </SelectField>
            <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-2">
              {kunde && anzeige?.empfaenger.geschaeftspartnerId === kundeId ? (
                <address className="text-ink-muted not-italic">
                  {[
                    anzeige.empfaenger.zusatz,
                    anzeige.empfaenger.strasse,
                    [anzeige.empfaenger.plz, anzeige.empfaenger.ort].filter(Boolean).join(' '),
                    anzeige.empfaenger.land && anzeige.empfaenger.land !== 'AT' ? anzeige.empfaenger.land : null,
                    anzeige.empfaenger.uid ? `UID ${anzeige.empfaenger.uid}` : null,
                  ]
                    .filter(Boolean)
                    .join(', ') || 'Noch keine Anschrift.'}
                </address>
              ) : (
                <span />
              )}
              <span className="flex flex-wrap gap-x-4 gap-y-1">
                {kunde ? <TextButton onClick={() => setOffen({ art: 'kunde', partner: kunde })}>Anschrift ändern</TextButton> : null}
                <TextButton onClick={() => setOffen({ art: 'kunde', partner: null })}>Neuen Kunden anlegen</TextButton>
              </span>
            </div>
          </section>

          <section aria-labelledby="entwurf-leistung" className="grid gap-4">
            <h2 id="entwurf-leistung">Leistung</h2>
            <div className="grid items-start gap-4 sm:grid-cols-2">
              <DateField label="Leistung von" hint="Optional, für einen Zeitraum." error={formState.errors.leistungVon?.message} {...register('leistungVon')} />
              <DateField
                label="Leistung bis"
                hint="Der Tag der Leistung oder das Ende des Zeitraums."
                error={formState.errors.leistungBis?.message}
                {...register('leistungBis')}
              />
            </div>
            <TextField
              label="Betreff"
              autoComplete="off"
              placeholder="z. B. Vermittlungsprovision November"
              error={formState.errors.betreff?.message}
              {...register('betreff')}
            />
          </section>

          <section aria-labelledby="entwurf-positionen" className="grid gap-5">
            <div>
              <h2 id="entwurf-positionen">Positionen</h2>
              <p className="mt-1 text-sm text-ink-muted">
                {regelbesteuerung
                  ? 'Preise netto; die Umsatzsteuer rechnet die Anwendung je Position.'
                  : anzeige?.umsatzsteuer === 'Kleinunternehmer'
                    ? 'Als Kleinunternehmer ohne Umsatzsteuer; der Betrag ist der Endbetrag.'
                    : 'Je Leistung eine Position.'}
              </p>
            </div>
            {fehlerPositionen ? <Notice kind="error">{fehlerPositionen}</Notice> : null}
            <div className="grid gap-6">
              {positionen.fields.map((field, stelle) => (
                <PositionZeile
                  key={field.id}
                  index={stelle}
                  anzahl={positionen.fields.length}
                  vorschau={jeZeile.get(stelle)}
                  fall={alle.positionen[stelle]?.fallId ? fallVon(alle.positionen[stelle].fallId) : undefined}
                  regelbesteuerung={regelbesteuerung}
                  kategorien={kategorien}
                  standardKategorie={standardKategorie}
                  onEntfernen={entfernen}
                  onWeiter={weiter}
                />
              ))}
            </div>
            <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
              <Button onClick={neuePosition} aria-keyshortcuts={keyShortcuts('Alt+n')}>
                <Plus aria-hidden="true" className="size-5" />
                Position
                <Kbd combo="Alt+n" className="text-ink-muted" />
              </Button>
              <Button ref={fallKnopf} onClick={() => setOffen({ art: 'fall' })} disabled={faelle.isPending}>
                <FileStack aria-hidden="true" className="size-5" />
                Position aus Vermittlungsfall …
              </Button>
            </div>
            {anzeige ? <Summen rechnung={anzeige} jahr={Number(datum.slice(0, 4)) || undefined} /> : null}
          </section>

          <section aria-labelledby="entwurf-text" className="grid gap-4">
            <h2 id="entwurf-text">Text und Datum</h2>
            <TextAreaField
              label="Text unter den Positionen"
              hint={
                einstellungen.data?.schlusstext
                  ? `Optional. Darunter steht der Schlusssatz aus den Einstellungen: „${einstellungen.data.schlusstext}“`
                  : 'Optional, etwa ein Hinweis zur Leistung.'
              }
              error={formState.errors.text?.message}
              {...register('text')}
            />
            <div className="grid items-start gap-4 sm:grid-cols-2">
              <DateField
                id="rechnung-datum"
                label="Rechnungsdatum"
                max={heute()}
                value={datum}
                onChange={(event) => setDatum(event.target.value)}
                hint="Gilt erst beim Ausstellen; Vorgabe heute. Das Jahr bestimmt die Nummer."
              />
              <DateField
                label="Zahlbar bis"
                min={istDatum(datum) ? datum : undefined}
                value={faelligAnzeige}
                onChange={(event) => setFaellig(event.target.value)}
                hint={`Vorgabe: ${zielTage} Tage nach dem Rechnungsdatum (Einstellungen).`}
              />
            </div>
          </section>

          <div className="grid gap-3 border-t border-line pt-6">
            {fehlschlag ? (
              <Notice kind="error">
                {fehlschlag.text} {fehlschlag.neuLaden ? <TextButton onClick={neuLaden}>Neu laden</TextButton> : null}
              </Notice>
            ) : null}
            <div className="flex flex-wrap items-center justify-between gap-3">
              <TextButton onClick={loeschen} disabled={remove.isPending}>
                {gespeichert ? 'Entwurf löschen' : 'Verwerfen'}
              </TextButton>
              <Button type="submit" disabled={laeuft} aria-keyshortcuts={keyShortcuts('Mod+Enter')} className="max-sm:w-full">
                {laeuft && !offen ? 'Wird gespeichert …' : 'Entwurf speichern'}
                <Kbd combo="Mod+Enter" className="text-ink-muted" />
              </Button>
            </div>
          </div>
        </form>

        <aside className="grid gap-4 lg:sticky lg:top-4" aria-label="Prüfung und Ausstellen">
          <VorDemAusstellen
            mandantId={mandantId}
            rechnung={anzeige}
            laedt={vorschau.isFetching}
            positionVon={(feld) => zeileVon(feld, index)}
            onFeld={zumFeld}
          />
          {vorschauFehler.length > 0 ? <Notice kind="warning">{vorschauFehler.join(' ')}</Notice> : null}
          {vorschau.isError && vorschauFehler.length === 0 ? (
            <Notice kind="error">{errorText(vorschau.error, 'Die Prüfung ist gerade nicht möglich.')}</Notice>
          ) : null}
          <div className="grid gap-2">
            <Button variant="primary" onClick={() => void ausstellenBeginnen()} disabled={laeuft || blockiert || !anzeige} className="w-full">
              Ausstellen …
            </Button>
            <p className="text-sm text-ink-muted">
              {blockiert
                ? 'Ausstellen geht, sobald oben nichts mehr fehlt.'
                : `Mit Nummer, Buchung und PDF; danach unveränderlich. Rechnungsdatum ${istDatum(datum) ? formatDate(datum) : 'heute'}.`}
            </p>
          </div>
        </aside>
      </div>

      {offen?.art === 'fall' ? (
        <FallWahlDialog
          faelle={faelle.data ?? []}
          kundeId={kundeId}
          kundeName={kunde ? String(kunde.data['name']) : undefined}
          schonDa={new Set(alle.positionen.map((position) => position.fallId).filter(Boolean))}
          onClose={() => setOffen(null)}
          onUebernehmen={faelleUebernehmen}
        />
      ) : null}

      {offen?.art === 'kunde' ? (
        <KundeDialog
          mandantId={mandantId}
          partner={offen.partner}
          onClose={() => setOffen(null)}
          onGespeichert={(gespeicherterPartner) => {
            setOffen(null)
            setValue('geschaeftspartnerId', gespeicherterPartner.id, {
              shouldDirty: true,
            })
            toast({
              text: offen.partner ? 'Anschrift gespeichert.' : `Kunde „${String(gespeicherterPartner.data['name'])}“ angelegt.`,
            })
          }}
        />
      ) : null}

      {offen?.art === 'ausstellen' ? (
        <AusstellenDialog
          mandantId={mandantId}
          id={offen.id}
          version={offen.version}
          datum={istDatum(datum) ? datum : heute()}
          faelligAm={faelligAnzeige || null}
          onClose={() => setOffen(null)}
          onAusgestellt={(rechnung) => {
            setOffen(null)
            toast({
              text: `Rechnung ${rechnung.nummer} ausgestellt und gebucht.`,
            })
            void navigate({
              to: '/m/$mandantId/rechnungen/$rechnungId',
              params: { mandantId, rechnungId: rechnung.id },
              search: (vorher) => ({ jahr: vorher.jahr, ausgestellt: true }),
              replace: true,
            })
          }}
        />
      ) : null}
    </FormProvider>
  )
}
