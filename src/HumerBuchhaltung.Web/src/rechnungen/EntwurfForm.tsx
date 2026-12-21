import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { Eye, FileStack, Plus } from 'lucide-react'
import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { FormProvider, useFieldArray, useForm, useWatch, type FieldPath } from 'react-hook-form'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  rechnungenKeys,
  rechnungQuery,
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
import { CheckField, DateField, SelectField, TextAreaField, TextField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { Kbd, keyShortcuts, useHotkey } from '../ui/Keyboard.tsx'
import { useToast } from '../ui/Toast.tsx'
import { AusstellenDialog } from './AusstellenDialog.tsx'
import { FallWahlDialog, KundeDialog } from './EntwurfDialoge.tsx'
import { PositionZeile, type KategorieOption } from './Positionen.tsx'
import { Summen, VorDemAusstellen } from './Pruefung.tsx'
import { heute } from './texte.ts'
import { VorschauDialog } from './VorschauDialog.tsx'
import { entwurfSchema, fallPosition, formFeld, istLeer, leerePosition, werteAus, zeileVon, zuEingabe, type EntwurfWerte } from './werte.ts'

/** What a step on the saved draft opens: the confirmation to issue, or the PDF it would become. */
export type Sofort = 'ausstellen' | 'vorschau'

type Offen = { art: 'fall' } | { art: 'kunde'; partner: StoredRecord | null } | { art: Sofort; id: string; version: number } | null

const locale = 'de-AT'

/**
 * Writing an invoice as a draft: customer, service period, lines (free or from a Vermittlungsfall),
 * text. While typing the server completes the lines and returns the amounts, what is still missing
 * and the number the invoice would get; nothing is calculated here. „Ausstellen …“ is the one main
 * action: it saves what was typed and asks once more in plain words. „Vorschau“ saves the same way and
 * shows the PDF the invoice would become, without issuing it.
 *
 * Keys: Mod+Enter saves the draft, Alt+N adds a line, Enter in the last field of a line goes on to
 * the next (a new one after the last). Enter alone never sends the form.
 */
export function EntwurfForm({
  mandantId,
  entwurf,
  sofort,
  onSofortGelesen,
}: {
  mandantId: string
  /** The saved draft, or null for a new one. Read once; the form keeps what is typed. */
  entwurf: RechnungView | null
  /** „Ausstellen …“ or „Vorschau“ was chosen on the new draft just saved: the confirmation or the preview opens at once. */
  sofort?: Sofort
  onSofortGelesen?: () => void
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

  const [startwerte] = useState(() => werteAus(entwurf))
  const form = useForm<EntwurfWerte>({
    defaultValues: startwerte,
    resolver: zodResolver(entwurfSchema),
    shouldFocusError: false,
  })
  const { control, register, getValues, setValue, setError, setFocus, reset, trigger, formState } = form
  // Read while rendering, never only inside a click: React Hook Form follows „changed“ from the first read on. Read
  // first in the click on „Vorschau“ or „Ausstellen“, a change made before that click went unnoticed, and the draft was
  // shown or issued as last saved instead of as it stood on the screen.
  const { isDirty } = formState
  const positionen = useFieldArray({ control, name: 'positionen' })

  const [gespeichert, setGespeichert] = useState<{
    id: string
    version: number
  } | null>(entwurf ? { id: entwurf.id, version: entwurf.version } : null)
  const [offen, setOffen] = useState<Offen>(sofort && entwurf ? { art: sofort, id: entwurf.id, version: entwurf.version } : null)
  const [fehlschlag, setFehlschlag] = useState<{
    text: string
    /** Someone else changed the draft: offer to load theirs or to keep these values and save them again. */
    konflikt: boolean
  } | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  // The wish to issue or preview at once is read once; the address forgets it.
  useEffect(() => {
    if (sofort) onSofortGelesen?.()
  }, [sofort, onSofortGelesen])

  const zielTage = einstellungen.data?.zahlungszielTage ?? 14

  // --- What the server says about what is typed now ---

  const alle = useWatch({ control }) as EntwurfWerte
  const gefragt = useVerzoegert(alle, 300)
  const { eingabe, index } = useMemo(() => zuEingabe(gefragt), [gefragt])
  const vorschau = useQuery({
    ...vorschauQuery(mandantId, eingabe),
    placeholderData: keepPreviousData,
  })
  const anzeige: RechnungView | undefined = vorschau.data ?? entwurf ?? undefined
  // The sums on screen belong to what is typed only once the server answered exactly that.
  const jetzt = JSON.stringify(zuEingabe(alle).eingabe)
  const rechnet = vorschau.isPlaceholderData || vorschau.isFetching || jetzt !== JSON.stringify(eingabe)
  // The server's line for each line of the form, while the answer is for the lines there are now.
  const jeZeile = useMemo(() => {
    const zeilen = new Map<number, RechnungPositionView>()
    if (vorschau.data && vorschau.data.positionen.length === index.length)
      index.forEach((stelle, gesendet) => zeilen.set(stelle, vorschau.data.positionen[gesendet]!))
    return zeilen
  }, [vorschau.data, index])
  const regelbesteuerung = anzeige?.umsatzsteuer === 'Regelbesteuerung'
  // A finding about the Kleinunternehmer limit blocks only until it is confirmed in the dialog; the others block.
  const blockiert = (anzeige?.pflichtangaben ?? []).some((befund) => befund.blockiert && befund.field !== 'grenzeBestaetigt')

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
      setFehlschlag({ text: error.message, konflikt: error.title === 'Inzwischen geändert' })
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
      if (ohneFeld.length > 0) setFehlschlag({ text: ohneFeld.join(' '), konflikt: false })
      fokusAufErstenFehler()
      return
    }
    setFehlschlag({
      text: errorText(error, 'Der Entwurf konnte nicht gespeichert werden. Bitte noch einmal versuchen.'),
      konflikt: false,
    })
  }

  /** A new draft gets its own address once saved, so that a reload opens it and no second one follows. */
  function zurEigenenAdresse(view: RechnungView, danach?: Sofort) {
    void navigate({
      to: '/m/$mandantId/rechnungen/$rechnungId',
      params: { mandantId, rechnungId: view.id },
      search: (vorher) => ({
        jahr: vorher.jahr,
        ausstellen: danach === 'ausstellen' ? true : undefined,
        vorschau: danach === 'vorschau' ? true : undefined,
      }),
      replace: true,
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
    if (!entwurf) zurEigenenAdresse(view)
  }

  /** Issuing and its preview both start from the saved draft: what is typed is saved first. */
  async function gespeichertWeiter(art: Sofort) {
    if (laeuft) return
    let ziel = gespeichert
    if (isDirty || !ziel) {
      // The draft is issued (or shown) as it stands on the screen.
      setLaeuft(true)
      const view = await speichern()
      setLaeuft(false)
      if (!view) return
      if (!entwurf) {
        // The new draft moves to its own address; the confirmation or the preview opens there.
        zurEigenenAdresse(view, art)
        return
      }
      ziel = { id: view.id, version: view.version }
    }
    setOffen({ art, ...ziel })
  }

  function loeschen() {
    if (!gespeichert) {
      void navigate({ to: '/m/$mandantId/rechnungen', params: { mandantId } })
      return
    }
    // Awaited rather than callbacks: the page of the draft is gone afterwards, and the undo runs from the list.
    const geloeschtAm = gespeichert
    void (async () => {
      let geloescht: RechnungView
      try {
        geloescht = await remove.mutateAsync(geloeschtAm)
      } catch (error) {
        setFehlschlag({
          text: errorText(error, 'Der Entwurf konnte nicht gelöscht werden.'),
          konflikt: error instanceof ApiError && error.title === 'Inzwischen geändert',
        })
        return
      }
      void navigate({ to: '/m/$mandantId/rechnungen', params: { mandantId } })
      toast({
        text: 'Entwurf gelöscht.',
        undo: () =>
          void save
            .mutateAsync({ eingabe: zuEingabe(werteAus(geloescht)).eingabe })
            .then((zurueck) => navigate({ to: '/m/$mandantId/rechnungen/$rechnungId', params: { mandantId, rechnungId: zurueck.id } }))
            .catch((error: unknown) => toast({ text: errorText(error, 'Der Entwurf ließ sich nicht wiederherstellen.') })),
      })
    })()
  }

  /** The draft as the server has it now; null when it is gone or issued meanwhile (the message says so). */
  async function stand(): Promise<RechnungView | null> {
    if (!gespeichert) return null
    try {
      const aktuell = await queryClient.fetchQuery({ ...rechnungQuery(mandantId, gespeichert.id), staleTime: 0 })
      if (aktuell.status !== 'Entwurf') {
        // Issued elsewhere: the page shows the invoice as it is now.
        void queryClient.invalidateQueries({ queryKey: rechnungenKeys.all(mandantId) })
        return null
      }
      return aktuell
    } catch (error) {
      setFehlschlag({ text: errorText(error, 'Der Entwurf ließ sich nicht neu laden.'), konflikt: false })
      return null
    }
  }

  /** After a conflict: the other person's version replaces what was typed here. */
  async function fremdenStandLaden() {
    const aktuell = await stand()
    if (!aktuell) return
    reset(werteAus(aktuell))
    setGespeichert({ id: aktuell.id, version: aktuell.version })
    setFehlschlag(null)
    toast({ text: 'Der Entwurf zeigt jetzt den gespeicherten Stand.' })
  }

  /** After a conflict: what was typed here is saved over the newer version, on purpose. */
  async function eigeneEingabenSpeichern() {
    const aktuell = await stand()
    if (!aktuell) return
    setGespeichert({ id: aktuell.id, version: aktuell.version })
    setLaeuft(true)
    // The version just read is the one this save replaces.
    const werte = getValues()
    try {
      const view = await save.mutateAsync({ id: aktuell.id, eingabe: { ...zuEingabe(werte).eingabe, version: aktuell.version } })
      setGespeichert({ id: view.id, version: view.version })
      reset(werte)
      setFehlschlag(null)
      toast({ text: 'Entwurf mit den Eingaben von hier gespeichert.' })
    } catch (error) {
      zeigeFehler(error, zuEingabe(werte).index)
    } finally {
      setLaeuft(false)
    }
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

  // The choice of order details matters only with a line of a case; otherwise it is kept as stored and not shown.
  const mitFall = alle.positionen.some((position) => position.fallId)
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
            {mitFall ? (
              <CheckField
                label="Auftragssumme und Provisionssatz auf der Rechnung anführen"
                hint={
                  alle.auftragsangabenDrucken === false
                    ? 'Auftragssumme und Provisionssatz stehen nicht auf der Rechnung. Was die Positionen oben dazu zeigen, ist nur zur eigenen Information.'
                    : 'Unter jeder Provisionszeile steht dann klein: Auftrag, Auftragssumme und Provisionssatz.'
                }
                {...register('auftragsangabenDrucken')}
              />
            ) : null}
            {anzeige ? <Summen rechnung={anzeige} rechnet={rechnet} jahr={Number((alle.rechnungsdatum || heute()).slice(0, 4)) || undefined} /> : null}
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
                error={formState.errors.rechnungsdatum?.message}
                hint="Leer: der Tag des Ausstellens. Das Jahr bestimmt die Nummer; nicht in der Zukunft."
                {...register('rechnungsdatum')}
              />
              <DateField
                label="Zahlbar bis"
                min={alle.rechnungsdatum || undefined}
                error={formState.errors.faelligAm?.message}
                hint={
                  alle.faelligAm
                    ? 'Fest eingetragen.'
                    : anzeige?.faelligAmVorschlag
                      ? `Leer: ${formatDate(anzeige.faelligAmVorschlag)} (Zahlungsziel ${zielTage} Tage).`
                      : `Leer: ${zielTage} Tage nach dem Rechnungsdatum (Zahlungsziel der Einstellungen).`
                }
                {...register('faelligAm')}
              />
            </div>
          </section>

          <div className="grid gap-3 border-t border-line pt-6">
            {fehlschlag ? (
              <div className="grid gap-2">
                <Notice kind="error">{fehlschlag.text}</Notice>
                {fehlschlag.konflikt ? (
                  <div className="flex flex-wrap gap-2 max-sm:[&>button]:flex-1">
                    <Button onClick={() => void fremdenStandLaden()} disabled={laeuft}>
                      Gespeicherten Stand laden
                    </Button>
                    <Button onClick={() => void eigeneEingabenSpeichern()} disabled={laeuft}>
                      Meine Eingaben behalten und speichern
                    </Button>
                  </div>
                ) : null}
              </div>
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
            {/* One below the other: side by side the narrow panel breaks „Ausstellen …“ into two lines. */}
            <Button onClick={() => void gespeichertWeiter('vorschau')} disabled={laeuft || blockiert || !anzeige} className="w-full">
              <Eye aria-hidden="true" className="size-5" />
              Vorschau
            </Button>
            <Button variant="primary" onClick={() => void gespeichertWeiter('ausstellen')} disabled={laeuft || blockiert || !anzeige} className="w-full">
              Ausstellen …
            </Button>
            <p className="text-sm text-ink-muted">
              {blockiert
                ? 'Vorschau und Ausstellen gehen, sobald oben nichts mehr fehlt.'
                : `„Vorschau“ zeigt das fertige PDF, ohne etwas auszustellen. Ausstellen: mit Nummer, Buchung und PDF; danach unveränderlich. Rechnungsdatum ${alle.rechnungsdatum ? formatDate(alle.rechnungsdatum) : 'heute'}.`}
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

      {offen?.art === 'vorschau' ? (
        <VorschauDialog
          mandantId={mandantId}
          id={offen.id}
          version={offen.version}
          onClose={() => setOffen(null)}
          onAusstellen={() => setOffen({ art: 'ausstellen', id: offen.id, version: offen.version })}
        />
      ) : null}

      {offen?.art === 'ausstellen' ? (
        <AusstellenDialog
          mandantId={mandantId}
          id={offen.id}
          version={offen.version}
          onClose={() => setOffen(null)}
          onAusgestellt={(rechnung) => {
            setOffen(null)
            toast({
              text: `Rechnung ${rechnung.nummer} ausgestellt und gebucht.`,
            })
            void navigate({
              to: '/m/$mandantId/rechnungen/$rechnungId',
              params: { mandantId, rechnungId: rechnung.id },
              search: (vorher) => ({ jahr: vorher.jahr, ausgestellt: true, ausstellen: undefined }),
              replace: true,
            })
          }}
        />
      ) : null}
    </FormProvider>
  )
}
