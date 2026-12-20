import { zodResolver } from '@hookform/resolvers/zod'
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { Plus } from 'lucide-react'
import { useEffect, useEffectEvent, useId, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { Controller, FormProvider, useFieldArray, useForm, useWatch, type FieldErrors, type FieldPath } from 'react-hook-form'
import { duplicateHintsQuery } from '../../api/belege.ts'
import { doppelteAusFehler, einordnungQuery, istDoppelterBeleg, type BuchungEinordnung, type GeschaeftsfallTreffer } from '../../api/buchungen.ts'
import { ApiError } from '../../api/client.ts'
import { errorText } from '../../api/queries.ts'
import { betraegeQuery } from '../../api/regelwerke.ts'
import { useBereiche } from '../../app/bereiche.ts'
import { useMandantId } from '../../app/mandantContext.ts'
import { Button, TextButton } from '../../ui/Button.tsx'
import { Notice } from '../../ui/Feedback.tsx'
import { Disclosure } from '../../ui/Disclosure.tsx'
import { DateField, SelectField, SuggestField, TextAreaField, TextField, type Suggestion } from '../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { Kbd, keyShortcuts, useHotkey } from '../../ui/Keyboard.tsx'
import { Segmented } from '../../ui/Segmented.tsx'
import { useToast } from '../../ui/Toast.tsx'
import { inZeitraum, stichtag } from '../calc.ts'
import type { BuchungArt, BuchungEingabe, Meldezeitraum, PrototypStammdaten, Sicherheit, Zahlungsweg } from '../model.ts'
import { BuchungAnsicht } from './BuchungAnsicht.tsx'
import { DublettenListe, stopptBeimSpeichern } from './DublettenListe.tsx'
import { istStichtag } from './echteDaten.ts'
import { SchonGebucht, stopTitel, useFokusNachEntscheidung, zurBestehendenBuchung, type NeuEingegeben, type Zusammenlegen } from './SchonGebucht.tsx'
import { PositionFelder } from './PositionFelder.tsx'
import { Summen, mitMarke } from './Teile.tsx'
import { useFokusDanach } from './useFokusDanach.ts'
import { useVerzoegert } from './useVerzoegert.ts'
import {
  alsBetraege,
  betragsEingaben,
  buchungSchema,
  findePartner,
  formFeldVon,
  kategorieVon,
  leerePosition,
  passenderSchluessel,
  schluesselVon,
  zahlungswege,
  zuEingabe,
  zuWerte,
  type Betragsart,
  type BuchungEntwurf,
  type BuchungFeld,
  type BuchungWerte,
  type FeldSicherheit,
} from './werte.ts'

/** Which of the two save actions was chosen: save, or save and start the next one. */
export type SpeicherWeise = 'speichern' | 'weiter'

interface Gemeinsam {
  /**
   * The values the form starts with: empty, from a Vorlage, from a recognised Beleg, or an
   * existing Buchung. Read once; to start over with other values, give the form a new `key`.
   * Herkunft, Beleg and Storno reference are passed through unchanged.
   */
  initial: BuchungEingabe
  stammdaten: PrototypStammdaten
}

interface Bearbeiten extends Gemeinsam {
  readOnly?: false
  /** The year whose rule set the server splits the amounts by: the year the Steuerschlüssel of `stammdaten` belong to. */
  regelwerkJahr: number
  /**
   * The amounts of `initial` are those of the Beleg (a stored Buchung): its tax stays when an amount
   * changes. false for a proposal (from a Vorlage): the tax is calculated again from every new amount.
   * Default true.
   */
  betraegeLautBeleg?: boolean
  /**
   * Saves what was entered (already checked on this side). Resolve on success. Reject with the
   * server's ApiError: field errors (`positionen.0.brutto`) appear at their fields, those of fields
   * the form does not have (`belegIds`) and anything else above the actions. A refusal because the
   * same business case seems booked already (docs/DOPPELTE.md) opens the decision `SchonGebucht`:
   * „Gehört zusammen“ does `zusammen`, „Ist etwas anderes – trotzdem buchen“ calls this again with
   * `trotzdemSpeichern`. After success the form counts as unchanged.
   */
  onSubmit: (eingabe: BuchungEingabe, weise: SpeicherWeise, optionen: { trotzdemSpeichern: boolean }) => Promise<void>
  /**
   * Hints while typing, asked from the server once typing pauses, never a refusal: existing Buchungen
   * that may stand for the same business case (by the rule of docs/DOPPELTE.md, with its reasons), with a
   * link to each; where the Buchung goes in the UVA (a reported period, the open one an Ausgabe's
   * Vorsteuer is caught up in, or only a Nachtrag); a payment around the turn of the year that may be
   * assigned to the other year; positions that probably belong into the Anlagenverzeichnis. For a
   * change, the Buchung itself is left out. `hatBeleg`/`hatBankzeile`: what the Buchung brings along
   * (its Beleg, the bank line it is entered for), which the rule weighs; `herkunft` names it in the
   * decision after a stop („aus Beleg“).
   */
  dublettenHinweise?: { mandantId: string; ausserBuchungId?: string; hatBeleg?: boolean; hatBankzeile?: boolean; herkunft?: string }
  /**
   * What „Gehört zusammen“ does where the form stands, when saving stops because the business case seems booked already:
   * lay the Beleg to the existing Buchung, assign the bank line to it … Without it nothing is saved and the existing
   * Buchung opens.
   */
  zusammen?: Zusammenlegen
  /** The main action, with Mod+Enter: „Speichern“, „Buchen“, „Änderungen speichern“. */
  submitLabel: string
  /** A second save, with Mod+Shift+Enter, e.g. „Speichern und nächste erfassen“; `weise` is then 'weiter'. */
  weiterLabel?: string
  onCancel?: () => void
  /** Defaults to „Abbrechen“. */
  cancelLabel?: string
  /** Marks for values a recognition was unsure about (see `sicherheitAusErkannt`); a mark goes once the field is changed. */
  sicherheit?: FeldSicherheit
  /** The periods of the year(s) concerned, to warn as soon as a date falls into a reported one. */
  meldezeitraeume?: readonly Meldezeitraum[]
  /**
   * The books are ist-taxed (the server's rule): the payment decides the period, not the day of
   * the service. Changes the early warning and the hints of the date fields. Without it, the
   * prototype's provisional rule applies (Leistungsdatum, otherwise Belegdatum).
   */
  istbesteuerung?: boolean
  /** The main action only works once something was changed; for an existing Buchung. */
  nurWennGeaendert?: boolean
  /** Puts the focus into the partner field when the form appears; for a new Buchung. */
  autoFocus?: boolean
  /** false switches the keys off, when another part of the page owns them. Default true. */
  hotkeys?: boolean
  /**
   * What the form held when it was left, to go on from there instead of from `initial`; the page
   * keeps it from `onEntwurfChange`. So a page can move between several Belege without keeping
   * a hidden form for each.
   */
  entwurf?: BuchungEntwurf
  /** Called with every change, with what `entwurf` takes to bring the form back as it is now. */
  onEntwurfChange?: (entwurf: BuchungEntwurf) => void
  /** Raised by the page („Zahlungsdatum eintragen“): opens the dates and puts the focus into the Zahlungsdatum. */
  zahlungsdatumZeigen?: number
}

interface Lesen extends Gemeinsam {
  /** Shows the Buchung calmly, without fields, for one that can no longer be changed. */
  readOnly: true
}

export type BuchungFormProps = Bearbeiten | Lesen

/**
 * Entering or changing a Buchung: Art, partner, Beleg data, how it was paid, and one or several
 * positions with live sums. Amounts are typed as on the Beleg; the server splits them by the rule
 * set of the year (a moment after typing stops, and once more when saving). Built to stand alone,
 * so that the Belegprüfung can put it next to a document.
 *
 * Keys: Mod+Enter saves, Mod+Shift+Enter saves and starts the next one (with `weiterLabel`),
 * Alt+N adds a position. Enter alone never sends the form; in the partner field it takes a suggestion.
 */
export function BuchungForm(props: BuchungFormProps) {
  if (props.readOnly) return <BuchungAnsicht eingabe={props.initial} stammdaten={props.stammdaten} />
  return <Formular {...props} />
}

function Formular({
  initial,
  stammdaten,
  regelwerkJahr,
  betraegeLautBeleg = true,
  onSubmit,
  submitLabel,
  weiterLabel,
  onCancel,
  cancelLabel = 'Abbrechen',
  sicherheit,
  meldezeitraeume = [],
  istbesteuerung = false,
  nurWennGeaendert,
  autoFocus,
  hotkeys = true,
  entwurf,
  onEntwurfChange,
  dublettenHinweise,
  zusammen,
  zahlungsdatumZeigen = 0,
}: Bearbeiten) {
  const schluessel = stammdaten.steuerschluessel
  const schema = useMemo(() => buchungSchema(stammdaten.partner, stammdaten.steuerschluessel), [stammdaten.partner, stammdaten.steuerschluessel])
  // A stored Buchung (changed only when something changed) keeps its private shares; a new one may take the Kategorie's usual one.
  const [startwerte] = useState(() => entwurf?.werte ?? zuWerte(initial, stammdaten, betraegeLautBeleg, nurWennGeaendert === true))
  // The focus goes to the first error on the page (fokusAufErstenFehler), not in the order fields registered.
  const form = useForm<BuchungWerte>({ defaultValues: startwerte, resolver: zodResolver(schema), shouldFocusError: false })
  const formular = useRef<HTMLFormElement>(null)
  const { control, register, handleSubmit, setValue, getValues, setError, setFocus, reset, formState } = form
  const { isSubmitting, isDirty, errors } = formState
  const positionen = useFieldArray({ control, name: 'positionen' })
  const toast = useToast()
  const fokusDanach = useFokusDanach()
  const queryClient = useQueryClient()
  const id = useId()

  const [fehlschlag, setFehlschlag] = useState<string | null>(null)
  const [datenOffen, setDatenOffen] = useState(Boolean(startwerte.leistungsdatum || startwerte.zahlungsdatum))
  // „Zahlungsdatum eintragen“ of the page: the dates open while rendering, the focus follows once the field is there.
  const [zahlungsdatumGezeigt, setZahlungsdatumGezeigt] = useState(zahlungsdatumZeigen)
  if (zahlungsdatumZeigen !== zahlungsdatumGezeigt) {
    setZahlungsdatumGezeigt(zahlungsdatumZeigen)
    setDatenOffen(true)
  }
  const [begruendungOffen, setBegruendungOffen] = useState(Boolean(startwerte.begruendung))
  const [begruendungFokus, setBegruendungFokus] = useState(false)
  const [bearbeitet, setBearbeitet] = useState<ReadonlySet<string>>(() => new Set(entwurf?.bearbeitet))
  const [uebernommen, setUebernommen] = useState<string | null>(null)
  // The server stopped because the same business case seems booked already: the decision is shown for these values; „Ist
  // etwas anderes – trotzdem buchen“ saves them anyway.
  const [dublette, setDublette] = useState<{
    werte: BuchungWerte
    weise: SpeicherWeise
    titel: string
    text: string
    treffer: GeschaeftsfallTreffer[]
    neu: NeuEingegeben
  } | null>(null)
  const [entscheiden, setEntscheiden] = useState(false)
  const [trotzdemLaeuft, setTrotzdemLaeuft] = useState(false)
  // Back from the decision without one, the focus waits at the way into it; saving had disabled the button it came from.
  const vergleichenKnopf = useRef<HTMLButtonElement>(null)
  useFokusNachEntscheidung(entscheiden, () => vergleichenKnopf.current)
  const navigate = useNavigate()
  // What choosing a partner put into the first position, so that choosing another one may replace it.
  const vorbelegung = useRef<Pick<BuchungWerte['positionen'][number], 'kategorieId' | 'steuerschluessel'> | null>(null)

  const art = useWatch({ control, name: 'art' })
  const betragsart = useWatch({ control, name: 'betragsart' })
  const belegdatum = useWatch({ control, name: 'belegdatum' })
  const leistungsdatum = useWatch({ control, name: 'leistungsdatum' })
  const zahlungsdatum = useWatch({ control, name: 'zahlungsdatum' })
  const begruendung = useWatch({ control, name: 'begruendung' })
  const partnerName = useWatch({ control, name: 'partnerName' })
  const belegnummer = useWatch({ control, name: 'belegnummer' })
  const alleWerte = useWatch({ control, name: 'positionen' })

  // A private person without a business (only the Arbeitnehmerveranlagung): the same form, in words that fit.
  const mandantId = useMandantId()
  const bereiche = useBereiche(mandantId, regelwerkJahr)
  const ohneBetrieb = bereiche.veranlagung && !bereiche.betrieb
  // There the payment decides the year an Ausgabe counts in, and without one it does not count: a new
  // Buchung proposes the Belegdatum as Zahlungsdatum and follows it until the person types another one.
  useEffect(() => {
    if (zahlungsdatumZeigen > 0) setFocus('zahlungsdatum')
  }, [zahlungsdatumZeigen, setFocus])
  const zahlungFolgtBeleg = useRef(!nurWennGeaendert && !entwurf && startwerte.zahlungsdatum === '')
  useEffect(() => {
    if (!ohneBetrieb || !zahlungFolgtBeleg.current || !/^\d{4}-\d{2}-\d{2}$/.test(belegdatum)) return
    if (getValues('zahlungsdatum') !== belegdatum) setValue('zahlungsdatum', belegdatum)
  }, [ohneBetrieb, belegdatum, getValues, setValue])

  // The amounts from the server, asked once typing pauses; meanwhile the last answer stays.
  const anfrage = useVerzoegert(betragsEingaben(alleWerte, betragsart), 200)
  const betraege = useQuery({ ...betraegeQuery(regelwerkJahr, anfrage), placeholderData: keepPreviousData })
  // Per position only while the answer is for as many positions as there are now.
  const jePosition = betraege.data?.positionen.length === alleWerte.length ? betraege.data.positionen : undefined
  const summen = betraege.data ? alsBetraege(betraege.data.summe) : { netto: 0, ust: 0, brutto: 0 }

  // Hints at Buchungen that may be the same business case, asked once typing pauses – with what the Buchung brings along
  // (Beleg, bank line, payment), which the rule weighs as saving does.
  const hinweisFrage = useVerzoegert(
    {
      geschaeftspartnerId: findePartner(stammdaten.partner, partnerName)?.id ?? null,
      belegnummer: belegnummer.trim() || null,
      belegdatum: /^\d{4}-\d{2}-\d{2}$/.test(belegdatum) ? belegdatum : null,
      brutto: betraege.data && betraege.data.summe.brutto !== 0 ? betraege.data.summe.brutto : null,
      art,
      exceptBuchungId: dublettenHinweise?.ausserBuchungId ?? null,
      zahlungsdatum: /^\d{4}-\d{2}-\d{2}$/.test(zahlungsdatum) ? zahlungsdatum : null,
      hatBeleg: dublettenHinweise?.hatBeleg ?? false,
      hatBankzeile: dublettenHinweise?.hatBankzeile ?? false,
    },
    400,
  )
  const hinweisOptionen = duplicateHintsQuery(dublettenHinweise?.mandantId ?? '', hinweisFrage)
  const hinweiseFragen = dublettenHinweise !== undefined && hinweisOptionen.enabled === true
  const hinweise = useQuery({ ...hinweisOptionen, enabled: hinweiseFragen, placeholderData: keepPreviousData })
  const moeglicheDubletten = hinweiseFragen ? (hinweise.data ?? []) : []
  // A refusal belongs to the values it was given for; once partner or number change, it is gone.
  const verweigert = dublette && dublette.werte.partnerName === partnerName && dublette.werte.belegnummer === belegnummer ? dublette : null

  // Where the Buchung goes, as the server's rules say: period, catching up, year, GWG limit.
  const einordnungFrage = useVerzoegert(
    dublettenHinweise
      ? {
          art,
          belegdatum: /^\d{4}-\d{2}-\d{2}$/.test(belegdatum) ? belegdatum : null,
          leistungsdatum: /^\d{4}-\d{2}-\d{2}$/.test(leistungsdatum) ? leistungsdatum : null,
          zahlungsdatum: /^\d{4}-\d{2}-\d{2}$/.test(zahlungsdatum) ? zahlungsdatum : null,
          positionen: alleWerte.map((position, index) => ({
            kategorieId: position.kategorieId || null,
            netto: jePosition?.[index]?.netto ?? null,
            steuerschluessel: position.steuerschluessel || null,
            umsatzsteuer: jePosition?.[index]?.umsatzsteuer ?? null,
            privatanteilProzent: art === 'Ausgabe' ? position.privatanteilProzent : null,
          })),
          exceptBuchungId: dublettenHinweise.ausserBuchungId ?? null,
          geschaeftspartnerId: findePartner(stammdaten.partner, partnerName)?.id ?? null,
        }
      : null,
    400,
  )
  const einordnung = useQuery({ ...einordnungQuery(dublettenHinweise?.mandantId ?? '', einordnungFrage), placeholderData: keepPreviousData })
  const hinweis = dublettenHinweise ? einordnung.data : undefined

  // A Kleinunternehmer deducts no Vorsteuer: the positions say that the tax is part of the expense. The server decides it
  // by its one rule (the Steuerprofil of the day of payment, else performance, else the Beleg) and says it in the Einordnung.
  const ohneVorsteuerabzug = art === 'Ausgabe' && einordnung.data?.ohneVorsteuerabzug === true

  // The page keeps the draft, so that the form comes back as it was left.
  const alles = useWatch({ control })
  const meldeEntwurf = useEffectEvent(() => onEntwurfChange?.({ werte: getValues(), bearbeitet: [...bearbeitet] }))
  useEffect(() => meldeEntwurf(), [alles, bearbeitet])

  // --- Recognition marks ---

  const bearbeite = (key: string) => setBearbeitet((alt) => (alt.has(key) ? alt : new Set(alt).add(key)))
  const marke = (feld: BuchungFeld & string): Sicherheit | undefined => (bearbeitet.has(`k.${feld}`) ? undefined : sicherheit?.[feld])
  const bearbeiteKopf = (feld: BuchungFeld & string) => {
    if (sicherheit?.[feld]) bearbeite(`k.${feld}`)
  }

  // --- Partner ---

  const partnerVorschlaege = useMemo<Suggestion[]>(() => {
    const passend = (standard: string | undefined) => kategorieVon(stammdaten.kategorien, standard)?.art === art
    return [...stammdaten.partner]
      .sort((a, b) => Number(passend(b.standardKategorieId)) - Number(passend(a.standardKategorieId)) || a.name.localeCompare(b.name, 'de-AT'))
      .map((partner) => {
        const kategorie = kategorieVon(stammdaten.kategorien, partner.standardKategorieId)
        const label = schluesselVon(stammdaten.steuerschluessel, partner.standardSteuerschluessel)?.label
        return { id: partner.id, text: partner.name, detail: kategorie ? `Meist ${[kategorie.name, label].filter(Boolean).join(' · ')}` : undefined }
      })
  }, [stammdaten, art])

  /** A known partner proposes his usual Kategorie and Steuerschlüssel for the first position, unless the person chose them already. */
  function vorbelegen(partnerId: string) {
    const partner = stammdaten.partner.find((entry) => entry.id === partnerId)
    const kategorie = kategorieVon(stammdaten.kategorien, partner?.standardKategorieId)
    if (!partner || !kategorie || kategorie.art !== getValues('art')) return
    const erste = getValues('positionen.0')
    if (!erste) return
    const vorher = vorbelegung.current
    const unberuehrt = erste.kategorieId === '' || (vorher !== null && erste.kategorieId === vorher.kategorieId && erste.steuerschluessel === vorher.steuerschluessel)
    if (!unberuehrt) return
    setValue('positionen.0.kategorieId', kategorie.id, { shouldDirty: true })
    // A usual key the rule set of the year does not know is not proposed.
    const key = schluesselVon(schluessel, partner.standardSteuerschluessel)?.key ?? erste.steuerschluessel
    if (key !== erste.steuerschluessel) {
      setValue('positionen.0.steuerschluessel', key, { shouldDirty: true })
      setValue('positionen.0.ustManuell', false)
      setValue('positionen.0.ust', null)
    }
    vorbelegung.current = { kategorieId: kategorie.id, steuerschluessel: key }
    const label = schluesselVon(schluessel, key)?.label
    setUebernommen(`${kategorie.name}${label ? ` und ${label}` : ''}`)
  }

  // --- Art and amounts ---

  function wechsleArt(neu: BuchungArt) {
    getValues('positionen').forEach((position, index) => {
      if (kategorieVon(stammdaten.kategorien, position.kategorieId)?.art !== neu) setValue(`positionen.${index}.kategorieId`, '', { shouldDirty: true })
      const key = passenderSchluessel(position.steuerschluessel, neu, schluessel)
      if (key !== position.steuerschluessel) setValue(`positionen.${index}.steuerschluessel`, key, { shouldDirty: true })
    })
    vorbelegung.current = null
    setUebernommen(null)
  }

  /** Gross to net or back: every amount typed so far is converted by the server, so nothing has to be typed again. */
  async function wechsleBetragsart(neu: Betragsart) {
    const alt = getValues('betragsart')
    const jetzt = getValues('positionen')
    try {
      const antwort = await queryClient.fetchQuery(betraegeQuery(regelwerkJahr, betragsEingaben(jetzt, alt)))
      jetzt.forEach((_, index) => {
        const umgerechnet = antwort.positionen[index]
        if (umgerechnet) setValue(`positionen.${index}.betrag`, neu === 'netto' ? umgerechnet.netto : umgerechnet.brutto, { shouldDirty: true })
      })
    } catch (error) {
      // The amounts stay as typed and are read the new way; the person sees it at the fields.
      toast({ text: errorText(error, 'Die Beträge ließen sich gerade nicht umrechnen. Bitte prüfen.') })
    }
  }

  // --- Positions ---

  function neuePosition() {
    const anzahl = getValues('positionen').length
    const letzte = getValues(`positionen.${anzahl - 1}`)
    positionen.append(leerePosition(getValues('art'), schluessel, letzte), { shouldFocus: true, focusName: `positionen.${anzahl}.bezeichnung` })
  }

  function entfernePosition(index: number) {
    const werte = getValues(`positionen.${index}`)
    const anzahl = getValues('positionen').length
    if (!werte || anzahl <= 1) return
    positionen.remove(index)
    // The button that had the focus is gone: on to the position that took its place, or the one before.
    const ziel = index < anzahl - 1 ? index : index - 1
    fokusDanach(() => setFocus(`positionen.${ziel}.bezeichnung`))
    toast({
      text: werte.bezeichnung.trim() ? `Position „${werte.bezeichnung.trim()}“ entfernt.` : `Position ${index + 1} entfernt.`,
      undo: () => positionen.insert(index, werte, { shouldFocus: true, focusName: `positionen.${index}.bezeichnung` }),
    })
  }

  // --- Saving ---

  /** The day that decides the period for the early warning, or none while that is open (unpaid under Istbesteuerung). */
  const tagDerPeriode = (werte: Pick<BuchungWerte, 'art' | 'belegdatum' | 'leistungsdatum' | 'zahlungsdatum'>) =>
    istbesteuerung
      ? istStichtag(werte.art, werte.belegdatum, werte.zahlungsdatum || undefined)
      : stichtag({ belegdatum: werte.belegdatum, leistungsdatum: werte.leistungsdatum || undefined })

  /** The field of the date that puts the Buchung into its period, for the message of a refused save. */
  const feldDerPeriode = (werte: Pick<BuchungWerte, 'art' | 'belegdatum' | 'leistungsdatum' | 'zahlungsdatum'>): 'belegdatum' | 'leistungsdatum' | 'zahlungsdatum' =>
    istbesteuerung ? (werte.zahlungsdatum && tagDerPeriode(werte) === werte.zahlungsdatum ? 'zahlungsdatum' : 'belegdatum') : werte.leistungsdatum ? 'leistungsdatum' : 'belegdatum'

  const stichtagGemeldet = (werte: Pick<BuchungWerte, 'art' | 'belegdatum' | 'leistungsdatum' | 'zahlungsdatum'>) => {
    const tag = tagDerPeriode(werte)
    return tag === undefined ? undefined : meldezeitraeume.find((zeitraum) => zeitraum.status === 'Gemeldet' && inZeitraum(tag, zeitraum.von, zeitraum.bis))
  }

  function zeigeFehler(error: unknown, werte: BuchungWerte, weise: SpeicherWeise, neu: NeuEingegeben | undefined) {
    if (istDoppelterBeleg(error) && neu) {
      // Not an error at a field: the same business case seems booked already. The person decides in a dialog.
      setDublette({ werte, weise, titel: stopTitel(error), text: error.message, treffer: doppelteAusFehler(error), neu })
      setEntscheiden(true)
      return
    }
    if (error instanceof ApiError) {
      const felder = Object.entries(error.fieldErrors).flatMap(([key, messages]) => {
        const feld = formFeldVon(key)
        return feld ? [{ feld: feld as FieldPath<BuchungWerte>, message: messages.join(' ') }] : []
      })
      // Fields the form does not have, such as the Belege taken along: their sentences stand above the actions.
      const ohneFeld = Object.entries(error.fieldErrors).flatMap(([key, messages]) => (formFeldVon(key) ? [] : messages))
      if (ohneFeld.length > 0) setFehlschlag(ohneFeld.join(' '))
      if (felder.length > 0) {
        if (felder.some(({ feld }) => feld === 'leistungsdatum' || feld === 'zahlungsdatum')) setDatenOffen(true)
        if (felder.some(({ feld }) => feld === 'begruendung')) setBegruendungOffen(true)
        felder.forEach(({ feld, message }) => setError(feld, { message }))
        fokusAufErstenFehler()
        return
      }
      if (ohneFeld.length > 0) return
      // A reported period refuses the date: the message belongs to the field that decides the period.
      if (error.status === 409 && stichtagGemeldet(werte)) {
        const feld = feldDerPeriode(werte)
        if (feld !== 'belegdatum') setDatenOffen(true)
        setError(feld, { message: error.message })
        fokusAufErstenFehler()
        return
      }
    }
    setFehlschlag(errorText(error, 'Das konnte nicht gespeichert werden. Bitte noch einmal versuchen.'))
  }

  /** To the first field with an error as it stands on the page, once the errors are rendered. */
  function fokusAufErstenFehler() {
    window.setTimeout(() => formular.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), 0)
  }

  function beiFehlern(fehler: FieldErrors<BuchungWerte>) {
    // Fields in a closed part must be visible to be corrected.
    if (fehler.leistungsdatum || fehler.zahlungsdatum) setDatenOffen(true)
    fokusAufErstenFehler()
  }

  async function speichern(werte: BuchungWerte, weise: SpeicherWeise, trotzdemSpeichern: boolean) {
    let neu: NeuEingegeben | undefined
    try {
      // The amounts exactly as typed now, not those of the last pause.
      const antwort = await queryClient.fetchQuery(betraegeQuery(regelwerkJahr, betragsEingaben(werte.positionen, werte.betragsart)))
      neu = {
        partnerName: werte.partnerName.trim(),
        belegnummer: werte.belegnummer.trim(),
        belegdatum: werte.belegdatum,
        brutto: antwort.summe.brutto,
        zahlungsdatum: werte.zahlungsdatum || null,
        hatBeleg: dublettenHinweise?.hatBeleg ?? false,
        hatBankzeile: dublettenHinweise?.hatBankzeile ?? false,
        herkunft: dublettenHinweise?.herkunft ?? 'von Hand',
      }
      await onSubmit(zuEingabe(werte, initial, stammdaten, antwort), weise, { trotzdemSpeichern })
      setDublette(null)
      reset(werte)
    } catch (error) {
      zeigeFehler(error, werte, weise, neu)
    }
  }

  function senden(weise: SpeicherWeise) {
    if (isSubmitting || trotzdemLaeuft || (nurWennGeaendert && !isDirty && weise === 'speichern')) return
    setFehlschlag(null)
    void handleSubmit((werte) => speichern(werte, weise, false), beiFehlern)()
  }

  /** After the stop: the same values once more, confirmed by the person as another business case. */
  function trotzdemSpeichern() {
    if (!verweigert || trotzdemLaeuft) return
    setEntscheiden(false)
    setFehlschlag(null)
    setTrotzdemLaeuft(true)
    void speichern(verweigert.werte, verweigert.weise, true).finally(() => setTrotzdemLaeuft(false))
  }

  // „Gehört zusammen“ as the page says; without a word from the page nothing is saved and the existing Buchung opens.
  const basis = zusammen ?? zurBestehendenBuchung((buchungId) => navigate({ to: '/m/$mandantId/buchungen/$buchungId', params: { mandantId, buchungId } }))
  const zusammenHier: Zusammenlegen = {
    ...basis,
    ausfuehren: async (treffer, neu) => {
      await basis.ausfuehren(treffer, neu)
      setEntscheiden(false)
      setDublette(null)
    },
  }

  // From anywhere on the page, also from the fields and buttons of the form; not while the decision is open.
  useHotkey('Mod+Enter', () => senden('speichern'), { enabled: hotkeys && !entscheiden })
  useHotkey('Mod+Shift+Enter', () => senden('weiter'), { enabled: hotkeys && !entscheiden && weiterLabel !== undefined })
  useHotkey('Alt+n', neuePosition, { enabled: hotkeys && !entscheiden })

  /** Enter alone in a field does not send the form: saving half a Buchung by accident costs more than pressing Mod+Enter. */
  function tasten(event: KeyboardEvent<HTMLFormElement>) {
    if (event.key !== 'Enter' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey || event.nativeEvent.isComposing) return
    const ziel = event.target
    if (ziel instanceof HTMLInputElement && !['checkbox', 'radio', 'button', 'submit', 'file', 'reset'].includes(ziel.type)) event.preventDefault()
  }

  // With the server's answer the server decides; otherwise the provisional rule of the page warns.
  const gemeldet = dublettenHinweise ? undefined : stichtagGemeldet({ art, belegdatum, leistungsdatum, zahlungsdatum })
  const fehlerPositionen = errors.positionen?.root?.message ?? errors.positionen?.message

  return (
    <FormProvider {...form}>
      <form
        ref={formular}
        noValidate
        onKeyDown={tasten}
        onSubmit={(event) => {
          event.preventDefault()
          senden('speichern')
        }}
        className="grid gap-8"
      >
        <div className="grid gap-5">
          <Controller
            control={control}
            name="art"
            render={({ field }) => (
              <Segmented<BuchungArt>
                label="Art der Buchung"
                hideLabel
                value={field.value}
                onValueChange={(neu) => {
                  field.onChange(neu)
                  wechsleArt(neu)
                }}
                options={[
                  { value: 'Ausgabe', label: 'Ausgabe' },
                  { value: 'Einnahme', label: 'Einnahme' },
                ]}
              />
            )}
          />

          <Controller
            control={control}
            name="partnerName"
            render={({ field, fieldState }) => (
              <SuggestField
                label="Geschäftspartner"
                placeholder="Name eintippen"
                value={field.value}
                onValueChange={(text) => {
                  field.onChange(text)
                  setUebernommen(null)
                  bearbeiteKopf('partnerId')
                }}
                onPick={(suggestion) => vorbelegen(suggestion.id)}
                suggestions={partnerVorschlaege}
                onBlur={field.onBlur}
                ref={field.ref}
                name={field.name}
                autoFocus={autoFocus}
                error={fieldState.error?.message}
                hint={mitMarke(
                  marke('partnerId'),
                  uebernommen ? `Übernommen wie üblich bei diesem Partner: ${uebernommen}.` : 'Beim Tippen erscheinen Vorschläge; ↓ und Enter übernehmen einen.',
                )}
              />
            )}
          />

          <div className="grid items-start gap-5 sm:grid-cols-2">
            <TextField
              label="Belegnummer"
              autoComplete="off"
              error={errors.belegnummer?.message}
              hint={mitMarke(marke('belegnummer'), 'Wie auf dem Beleg, etwa Rechnungs- oder Bonnummer.')}
              {...register('belegnummer', { onChange: () => bearbeiteKopf('belegnummer') })}
            />
            <DateField
              label="Belegdatum"
              error={errors.belegdatum?.message}
              hint={mitMarke(marke('belegdatum'), undefined)}
              {...register('belegdatum', { onChange: () => bearbeiteKopf('belegdatum') })}
            />
          </div>

          {verweigert ? (
            // After the decision was closed without a choice: nothing saved, and the way back to it.
            <div className="grid gap-2 rounded-control bg-warning-soft px-3.5 py-3">
              <p>Nicht gespeichert: Diesen Geschäftsfall gibt es wahrscheinlich schon.</p>
              <div>
                <Button ref={vergleichenKnopf} size="sm" onClick={() => setEntscheiden(true)} disabled={trotzdemLaeuft || isSubmitting}>
                  {trotzdemLaeuft ? 'Wird gespeichert …' : 'Vergleichen und entscheiden'}
                </Button>
              </div>
            </div>
          ) : moeglicheDubletten.length > 0 && dublettenHinweise ? (
            <div className="grid gap-2 rounded-control bg-sunken px-3.5 py-3" role="status">
              <p>
                {moeglicheDubletten.length === 1 ? 'Vielleicht schon erfasst:' : 'Vielleicht schon erfasst, eine davon:'}
              </p>
              <DublettenListe mandantId={dublettenHinweise.mandantId} hinweise={moeglicheDubletten} stammdaten={stammdaten} />
              <p className="text-sm text-ink-muted">
                {dublettenHinweise.ausserBuchungId
                  ? 'Ist es derselbe Geschäftsfall, zählt er doppelt; dann die beiden zu einer Buchung zusammenführen.'
                  : moeglicheDubletten.some(stopptBeimSpeichern)
                    ? 'Ist es derselbe Geschäftsfall, bitte nicht noch einmal erfassen. Beim Speichern fragt die Anwendung nach.'
                    : 'Nur ein Hinweis: Ist es ein anderer Geschäftsfall, einfach weitermachen.'}
              </p>
            </div>
          ) : null}

          {verweigert && entscheiden ? (
            <SchonGebucht
              mandantId={mandantId}
              titel={verweigert.titel}
              satz={verweigert.text}
              neu={verweigert.neu}
              treffer={verweigert.treffer}
              zusammen={zusammenHier}
              onTrotzdem={trotzdemSpeichern}
              onClose={() => setEntscheiden(false)}
            />
          ) : null}

          {hinweis && !errors.belegdatum && !errors.leistungsdatum && !errors.zahlungsdatum ? (
            <ZeitraumHinweis mandantId={dublettenHinweise?.mandantId ?? ''} art={art} einordnung={hinweis} />
          ) : null}

          {/* Once the store refused the date, its message at the field says the same. */}
          {gemeldet && !errors.belegdatum && !errors.leistungsdatum ? (
            <Notice kind="warning">
              Das {gemeldet.bezeichnung} ist bereits gemeldet{gemeldet.gemeldetAm ? ` (am ${formatDate(gemeldet.gemeldetAm)})` : ''}; dorthin kommt nichts mehr dazu. Was
              diesen Zeitraum betrifft, wird als eigene Buchung im laufenden Quartal erfasst.
            </Notice>
          ) : null}

          <Disclosure
            label="Leistungs- und Zahlungsdatum"
            open={datenOffen}
            onOpenChange={setDatenOffen}
            summary={`Leistung: ${leistungsdatum ? formatDate(leistungsdatum) : 'wie Belegdatum'} · Zahlung: ${zahlungsdatum ? formatDate(zahlungsdatum) : 'nicht angegeben'}`}
          >
            <div className="grid items-start gap-5 sm:grid-cols-2">
              <DateField
                label="Leistungsdatum"
                error={errors.leistungsdatum?.message}
                hint={mitMarke(
                  marke('leistungsdatum'),
                  istbesteuerung
                    ? 'Wann geliefert oder gearbeitet wurde. Leer: Es gilt das Belegdatum.'
                    : 'Wann geliefert oder gearbeitet wurde. Leer: Es gilt das Belegdatum. Bestimmt das Quartal.',
                )}
                {...register('leistungsdatum', { onChange: () => bearbeiteKopf('leistungsdatum') })}
              />
              <DateField
                label="Zahlungsdatum"
                error={errors.zahlungsdatum?.message}
                hint={
                  ohneBetrieb
                    ? 'Wann bezahlt wurde. Bestimmt das Jahr, in dem die Ausgabe zählt; ohne Zahlungsdatum zählt sie in der Veranlagung nicht.'
                    : istbesteuerung
                      ? 'Wann das Geld geflossen ist; leer, solange offen. Bestimmt das Quartal, bei Ausgaben frühestens ab dem Belegdatum.'
                      : 'Wann das Geld geflossen ist; leer, solange offen.'
                }
                {...register('zahlungsdatum', {
                  onChange: () => {
                    zahlungFolgtBeleg.current = false
                  },
                })}
              />
            </div>
          </Disclosure>

          <Controller
            control={control}
            name="zahlungsweg"
            render={({ field }) => (
              <Segmented<Zahlungsweg>
                label="Bezahlt"
                hint={zahlungswege[field.value].erklaerung}
                value={field.value}
                onValueChange={field.onChange}
                options={(Object.keys(zahlungswege) as Zahlungsweg[])
                  // „Entnahme“ only comes from the Eigenverbrauch: shown, never offered. Without a business
                  // there is nobody who owes back what was paid with private money: not offered either.
                  .filter((weg) => (weg !== 'Entnahme' && !(ohneBetrieb && weg === 'PrivatAusgelegt')) || field.value === weg)
                  .map((weg) => ({ value: weg, label: zahlungswege[weg].label }))}
              />
            )}
          />

          {/* Only where the Mandant has technische Anlagen (a PV business); a Vermittlung has none to choose. */}
          {stammdaten.anlagen.length > 0 || startwerte.anlageId ? (
            <div className="grid items-start gap-5 sm:grid-cols-2">
              <SelectField label="Technische Anlage" hint="Optional, für die Auswertung je Anlage." {...register('anlageId')}>
                <option value="">Keine bestimmte Anlage</option>
                {stammdaten.anlagen.map((anlage) => (
                  <option key={anlage.id} value={anlage.id}>
                    {anlage.name} ({anlage.standort})
                  </option>
                ))}
              </SelectField>
            </div>
          ) : null}
        </div>

        <section aria-labelledby={`${id}-positionen`} className="grid gap-5">
          <div className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
            <div className="min-w-0">
              <h2 id={`${id}-positionen`}>Positionen</h2>
              <p className="mt-1 text-sm text-ink-muted">So, wie sie auf dem Beleg stehen: Kassenbons zeigen meist Brutto, Rechnungen oft Netto.</p>
            </div>
            <Controller
              control={control}
              name="betragsart"
              render={({ field }) => (
                <Segmented<Betragsart>
                  label="Beträge laut Beleg"
                  hideLabel
                  value={field.value}
                  onValueChange={(neu) => void wechsleBetragsart(neu).then(() => field.onChange(neu))}
                  options={[
                    { value: 'brutto', label: 'Brutto' },
                    { value: 'netto', label: 'Netto' },
                  ]}
                />
              )}
            />
          </div>

          {fehlerPositionen ? <Notice kind="error">{fehlerPositionen}</Notice> : null}

          <div className="grid gap-6">
            {positionen.fields.map((field, index) => (
              <PositionFelder
                key={field.id}
                index={index}
                anzahl={positionen.fields.length}
                stammdaten={stammdaten}
                betraege={jePosition?.[index]}
                ohneVorsteuerabzug={ohneVorsteuerabzug}
                ohneBetrieb={ohneBetrieb}
                sicherheit={sicherheit}
                bearbeitet={bearbeitet}
                onBearbeitet={bearbeite}
                onEntfernen={entfernePosition}
              />
            ))}
          </div>

          <div>
            <Button onClick={neuePosition} aria-keyshortcuts={keyShortcuts('Alt+n')}>
              <Plus aria-hidden="true" className="size-5" />
              Position hinzufügen
              <Kbd combo="Alt+n" className="text-ink-muted" />
            </Button>
          </div>

          {hinweis && hinweis.gwg.length > 0 ? <GwgHinweis mandantId={dublettenHinweise?.mandantId ?? ''} gwg={hinweis.gwg} /> : null}

          {betraege.isError ? (
            <Notice kind="error">{errorText(betraege.error, 'Die Beträge lassen sich gerade nicht berechnen. Bitte die Verbindung prüfen; gespeichert wird erst mit berechneten Beträgen.')}</Notice>
          ) : null}
          <Summen betraege={summen} />
        </section>

        <Disclosure
          label={begruendung.trim() ? 'Begründung' : 'Begründung hinzufügen'}
          open={begruendungOffen}
          onOpenChange={(offen) => {
            setBegruendungOffen(offen)
            setBegruendungFokus(offen)
          }}
          summary={begruendung.trim() ? begruendung.trim() : ohneBetrieb
                ? 'Für den Fall einer Nachfrage: warum die Ausgabe beruflich ist, Anlass, Zweck.'
                : 'Für den Fall einer Prüfung: warum die Ausgabe betrieblich ist, Anlass, Gäste.'}
        >
          <TextAreaField
            label="Begründung"
            autoFocus={begruendungFokus}
            error={errors.begruendung?.message}
            hint="Hilft, wenn das Finanzamt Jahre später nachfragt."
            {...register('begruendung')}
          />
        </Disclosure>

        <div className="grid gap-4 border-t border-line pt-6">
          {fehlschlag ? <Notice kind="error">{fehlschlag}</Notice> : null}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div>{onCancel ? <TextButton onClick={onCancel}>{cancelLabel}</TextButton> : null}</div>
            <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
              {weiterLabel ? (
                <Button onClick={() => senden('weiter')} disabled={isSubmitting} aria-keyshortcuts={keyShortcuts('Mod+Shift+Enter')}>
                  {weiterLabel}
                </Button>
              ) : null}
              <Button type="submit" variant="primary" disabled={isSubmitting || (nurWennGeaendert && !isDirty)} aria-keyshortcuts={keyShortcuts('Mod+Enter')}>
                {isSubmitting ? 'Wird gespeichert …' : submitLabel}
                <Kbd combo="Mod+Enter" />
              </Button>
            </div>
          </div>
          <p className="flex flex-wrap justify-end gap-x-5 gap-y-1 text-sm text-ink-muted pointer-coarse:hidden" aria-hidden="true">
            <span className="inline-flex items-center gap-1.5">
              <Kbd combo="Mod+Enter" /> {submitLabel}
            </span>
            {weiterLabel ? (
              <span className="inline-flex items-center gap-1.5">
                <Kbd combo="Mod+Shift+Enter" /> {weiterLabel}
              </span>
            ) : null}
            <span className="inline-flex items-center gap-1.5">
              <Kbd combo="Alt+n" /> neue Position
            </span>
          </p>
        </div>
      </form>
    </FormProvider>
  )
}

/**
 * Where the Buchung goes, in the server's words: an Ausgabe of a reported period catches its Vorsteuer up
 * in the open one; an Einnahme, or an Ausgabe of a year without an open period, goes there only as a
 * Nachtrag. Below it a payment around the turn of the year that may count in the other year.
 */
function ZeitraumHinweis({ mandantId, art, einordnung }: { mandantId: string; art: BuchungArt; einordnung: BuchungEinordnung }) {
  const { gemeldet, nachgeholtIn, nurNachtrag, jahreswechsel, erwerbAus, erwerbGemischt } = einordnung
  return (
    <>
      {gemeldet && nachgeholtIn ? (
        <Notice>
          Das {gemeldet.bezeichnung} ist gemeldet. Die Vorsteuer zählt im {nachgeholtIn}, dem nächsten noch nicht gemeldeten Zeitraum; die gemeldeten Werte bleiben,
          die Daten der Buchung auch.
        </Notice>
      ) : null}
      {gemeldet && !nachgeholtIn && !nurNachtrag ? (
        <Notice>
          Das {gemeldet.bezeichnung} ist bereits gemeldet (am {formatDate(gemeldet.gemeldetAm)}). Wohin die Buchung kommt, steht fest, sobald ein Steuerschlüssel gewählt ist.
        </Notice>
      ) : null}
      {gemeldet && nurNachtrag ? (
        <Notice kind="warning">
          Das {gemeldet.bezeichnung} ist bereits gemeldet (am {formatDate(gemeldet.gemeldetAm)}).{' '}
          {art === 'Einnahme'
            ? 'Eine Einnahme kommt dort nur als Nachtrag hinein, gemeldet mit einer Berichtigung: '
            : 'Diese Ausgabe lässt sich nicht in einem späteren Zeitraum nachholen – sie verringert die Vorsteuer, schafft Steuer (innergemeinschaftlicher Erwerb), oder im Jahr ist kein Zeitraum mehr offen. Sie kommt dort nur als Nachtrag hinein, gemeldet mit einer Berichtigung: '}
          <Link to="/m/$mandantId/uva" params={{ mandantId }}>
            zur UVA
          </Link>
          .
        </Notice>
      ) : null}
      {jahreswechsel ? (
        <Notice>
          {jahreswechsel.zugeordnet
            ? `In der Einnahmen-Ausgaben-Rechnung ist diese Zahlung dem Jahr ${jahreswechsel.zieljahr} zugeordnet. `
            : `Regelmäßig wiederkehrend und innerhalb von 15 Tagen um den Jahreswechsel bezahlt: Sie zählt im Jahr der Zahlung (${jahreswechsel.zahlungsjahr}). Gehört sie wirtschaftlich zu ${jahreswechsel.zieljahr}, lässt sie sich dort bewusst diesem Jahr zuordnen. `}
          <Link to="/m/$mandantId/einnahmen-ausgaben" params={{ mandantId }} search={{ jahr: jahreswechsel.zahlungsjahr }}>
            Zur Einnahmen-Ausgaben-Rechnung {jahreswechsel.zahlungsjahr}
          </Link>
        </Notice>
      ) : null}
      {erwerbGemischt ? (
        <Notice kind="warning">
          Ein innergemeinschaftlicher Erwerb zählt mit der Rechnung, Positionen mit anderer Vorsteuer je nach Besteuerung mit Zahlung oder Leistung – eine Buchung zählt aber nur
          in einem Zeitraum. Bitte die Positionen mit Vorsteuer als eigene Buchung erfassen; „Ohne Vorsteuer“ darf beim Erwerb bleiben.
        </Notice>
      ) : null}
      {erwerbAus ? (
        <Notice>
          Lieferant aus einem anderen EU-Land ({erwerbAus}): Steht auf der Rechnung keine Umsatzsteuer, aber eure UID, ist es ein innergemeinschaftlicher Erwerb.
          Dann als Steuerschlüssel „Innergemeinschaftlicher Erwerb 20 %“ wählen; die Erwerbsteuer rechnet die Anwendung.
        </Notice>
      ) : null}
    </>
  )
}

/** Positions above the limit for geringwertige Wirtschaftsgüter in a Kategorie that takes purchases: a calm hint, never a refusal. */
function GwgHinweis({ mandantId, gwg }: { mandantId: string; gwg: BuchungEinordnung['gwg'] }) {
  const grenze = gwg[0]?.grenze ?? 0
  const welche = gwg.map((entry) => `Position ${entry.index + 1} (${entry.kategorieName})`).join(', ')
  return (
    <Notice>
      {welche} {gwg.length === 1 ? 'liegt' : 'liegen'} über {formatEuro(grenze)} netto. Ist es ein Gerät oder eine Anschaffung, die länger als ein Jahr genutzt wird,
      gehört sie wahrscheinlich ins Anlagenverzeichnis und wird abgeschrieben.{' '}
      <Link to="/m/$mandantId/anlagen" params={{ mandantId }}>
        Zum Anlagenverzeichnis
      </Link>
    </Notice>
  )
}