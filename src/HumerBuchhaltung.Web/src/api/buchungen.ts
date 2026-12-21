import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { type Beleg, belegeKeys } from './belege.ts'
import { ApiError, api } from './client.ts'
import { stammdatenKey } from './stammdaten.ts'

// The Buchungen of a Mandant as the server sends them; the rule set the form picks from is in
// regelwerke.ts. Amounts are euros with two decimals (decimal(18,2)), dates ISO days ("2026-11-29").

export type BuchungArt = 'Einnahme' | 'Ausgabe'
export type BuchungStatus = 'Vorschlag' | 'Geprueft' | 'Gemeldet' | 'Festgeschrieben'
export type Zahlungsweg = 'Bank' | 'Bar' | 'PrivatAusgelegt' | 'Entnahme'

/** The yearly transfer a Buchung carries; such a Buchung is changed or taken back only there. */
export interface BuchungJahresuebernahme {
  art: 'Fahrtenliste' | 'Eigenverbrauch'
  jahr: number
}

/**
 * Whether and how a yearly transfer can be taken back: Zuruecknehmen on its page; Freigeben once its Buchung is cancelled
 * (the year opens again, Buchung and Storno stay); Gemeldet while its Buchung is part of a report; Festgeschrieben once
 * the year is.
 */
export type Ruecknahme = 'Zuruecknehmen' | 'Freigeben' | 'Gemeldet' | 'Festgeschrieben'

/**
 * Where a Buchung came from; Uebernahme: taken over from the records kept before; Erkennung: read off
 * a stored Beleg by the Belegerkennung; Assistent: a card of the Assistent a person laid into the Eingang. All three
 * are Vorschläge until a person confirms them.
 */
export type Herkunft = 'Manuell' | 'Email' | 'Bank' | 'Upload' | 'Foto' | 'Uebernahme' | 'Erzeugt' | 'Erkennung' | 'Assistent'

export interface BuchungPositionView {
  nr: number
  bezeichnung: string | null
  kategorieId: string
  kategorieName: string
  steuerschluessel: string
  netto: number
  umsatzsteuer: number
  brutto: number
  privatanteilProzent: number | null
}

/** Another Buchung named where it matters, with the day that decides its period. */
export interface BuchungVerweis {
  id: string
  belegnummer: string
  datum: string
}

/**
 * A Buchung as the server shows it. `stichtag` is the day that decides period and year by the rule
 * set; while unpaid (Istbesteuerung) it is the Belegdatum and `stichtagVorlaeufig` is true.
 * `gesperrt` means exactly „cannot be changed here“ (closed year, festgeschrieben, a Storno pair, an invoice or a transfer);
 * `sperrgrund` says why and what works instead. A reported Buchung is not gesperrt: it changes and is deleted while its
 * year is open, and the UVA shows the difference to the report (docs/AENDERN-STATT-STORNO.md).
 */
export interface BuchungView {
  id: string
  art: BuchungArt
  status: BuchungStatus
  geschaeftspartnerId: string
  partnerName: string
  belegnummer: string
  belegdatum: string
  leistungsdatum: string | null
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg
  technischeAnlageId: string | null
  begruendung: string | null
  herkunft: Herkunft
  stichtag: string
  stichtagVorlaeufig: boolean
  gesperrt: boolean
  /** Why `gesperrt`, as a sentence that says what works instead; null while it can be changed. */
  sperrgrund?: string | null
  /** The closed year that keeps it; null while its years are open (and for a Vorschlag). */
  abgeschlossenIn?: number | null
  /** Where it stands in the UVA; null for a Vorschlag. */
  uva?: BuchungUva | null
  /** The reported period it counts in by its dates, „3. Quartal 2026“ (information, not a lock); null while not reported. */
  gemeldetIn: string | null
  belegIds: string[]
  stornoVonId: string | null
  original: BuchungVerweis | null
  storniertDurch: BuchungVerweis | null
  confirmedAt: string | null
  version: number
  positionen: BuchungPositionView[]
  jahresuebernahme: BuchungJahresuebernahme | null
  /** The invoice the Buchung belongs to; it is changed or cancelled only there (Stornorechnung). */
  rechnung?: { id: string; nummer: string | null; stornorechnung: boolean } | null
  /**
   * Only for Buchungen stored under the earlier rule: the later period its Vorsteuer was caught up in, „4. Quartal 2026“.
   * New Buchungen count in the period of their dates; this stays null for them.
   */
  nachgeholtIn: string | null
  /** The reported period it belongs to by its own dates, when caught up. */
  nachgeholtAus: string | null
  /** The neighbouring year a person assigned it to in the Einnahmen-Ausgaben-Rechnung; null: the year of payment. */
  eaJahr: number | null
  /** The day whose period it counts in (the start of the catching-up period, else the Stichtag); null while it counts nowhere. */
  periodenTag: string | null
  /** That period, „2026-Q4“; lists filter and sum periods by it, never by the Stichtag. */
  zeitraum: string | null
  /** The lines of bank statements that belong to it (assigned on the bank page, or the line it was proposed from), oldest first; empty when none. */
  bankzeilen: BuchungBankzeile[]
  /** Where it counts (UVA period, year of the Einnahmen-Ausgaben-Rechnung), which day decided it, and the sentence; null for a Vorschlag. */
  zaehlt?: Zaehlauskunft | null
}

/** Which day decides where a Buchung counts. `Frist`: a latest day the law sets; `Zuordnung`: a person assigned the year. */
export type Massgeblich = 'Zahlungsdatum' | 'Belegdatum' | 'Leistungsdatum' | 'Frist' | 'Zuordnung'

/** Why a Buchung counts nowhere yet in the UVA or the Einnahmen-Ausgaben-Rechnung. */
export type ZaehltNicht = 'Unbezahlt' | 'KeineKennzahl' | 'KeineUva' | 'KeineGewinnermittlung'

/**
 * Whether a person decided about a payment around the turn of the year: `Offen` (counts in the year of payment, may be
 * assigned), `Zugeordnet` (to the year it belongs to), `ImZahlungsjahr` (kept there „bewusst so“ in the Prüfung).
 */
export type JahreswechselEntscheidung = 'Offen' | 'Zugeordnet' | 'ImZahlungsjahr'

/**
 * Where a Buchung counts and why, decided by the server (docs/WELCHER-TAG-ZAEHLT.md); the screens show `satz` and never
 * work out a period themselves. `uvaZeitraum`/`uvaBezeichnung`: the period („2027-Q1“, „1. Quartal 2027“), else null and
 * `uvaNicht` says why; `uvaNach`/`uvaTag`: the day that decided it. `eaJahr`: the year of the Einnahmen-Ausgaben-Rechnung,
 * else null and `eaNicht` says why; `eaNach` is the payment or a person's assignment (`eaJahrZugeordnet`).
 * `belegdatumWoanders`: the Belegdatum lies in another period than the one it counts in – the sentence names both days.
 * `jahreswechsel`: the 15-day rule applies (§ 19 EStG), with its own sentence; the decision stays with a person
 * (`useSetEaJahr`). `satz` is null when neither UVA nor Einnahmen-Ausgaben-Rechnung read it (a Privatperson).
 */
export interface Zaehlauskunft {
  uvaZeitraum: string | null
  uvaBezeichnung: string | null
  uvaNicht: ZaehltNicht | null
  uvaNach: Massgeblich | null
  uvaTag: string | null
  eaJahr: number | null
  eaNicht: ZaehltNicht | null
  eaNach: Massgeblich | null
  eaJahrZugeordnet: boolean
  belegdatumWoanders: boolean
  jahreswechsel: {
    zahlungsjahr: number
    zieljahr: number
    entscheidung: JahreswechselEntscheidung
    satz: string
  } | null
  satz: string | null
}

/** The Buchungen of a year (paid in it or belonging to it) a person may assign to the neighbouring year and has not decided about. */
export interface JahreswechselOffen {
  jahr: number
  buchungen: BuchungView[]
}

/**
 * A bank line of a Buchung. `betrag` is the part that belongs to this Buchung, with the sign of the account (a
 * Sammelzahlung shows each Buchung its part, a Teilzahlung several lines). `bankkontoLabel` names the account as the bank
 * page does. `zuruecknehmbar`: the bank page offers „Zurücknehmen“ for the line right now (in lists as in the single read).
 */
export interface BuchungBankzeile {
  id: string
  bankkontoId: string
  bankkontoLabel: string
  buchungsdatum: string
  betrag: number
  text: string
  zuruecknehmbar: boolean
}

/**
 * Where a confirmed Buchung stands in the UVA. `zeitraum`/`bezeichnung`/`jahr`: the period it counts in now (null without a
 * Kennzahl or while unpaid under Istbesteuerung). `gemeldet`: it went into a report (`gemeldetAm`: of the report it is part
 * of, `enthaltenIn`/`enthaltenInBezeichnung` its period). `weichtAb`: it makes the books differ from the report of its period
 * (changed since, moved, or added after the report). `ohneKennzahl`: it feeds no Kennzahl.
 */
export interface BuchungUva {
  zeitraum: string | null
  bezeichnung: string | null
  jahr: number | null
  gemeldet: boolean
  gemeldetAm: string | null
  enthaltenIn: string | null
  enthaltenInBezeichnung: string | null
  weichtAb: boolean
  ohneKennzahl: boolean
}

export interface GemeldeterZeitraum {
  bezeichnung: string
  von: string
  bis: string
  gemeldetAm: string
}

export interface BuchungenJahr {
  jahr: number
  versteuerungsart: 'Istbesteuerung' | 'Sollbesteuerung'
  buchungen: BuchungView[]
  gemeldeteZeitraeume: GemeldeterZeitraum[]
}

export interface BuchungPositionEingabe {
  bezeichnung?: string
  kategorieId: string
  steuerschluessel: string
  netto: number
  umsatzsteuer: number
  brutto: number
  privatanteilProzent?: number
}

/** What create and change take. `version` is required for a change: the version that was read. */
export interface BuchungEingabe {
  art: BuchungArt
  geschaeftspartnerId: string
  belegnummer: string
  belegdatum: string
  leistungsdatum?: string
  zahlungsdatum?: string
  zahlungsweg: Zahlungsweg
  technischeAnlageId?: string
  begruendung?: string
  positionen: BuchungPositionEingabe[]
  herkunft?: Herkunft
  /** Saves although the same business case seems booked already (docs/DOPPELTE.md). */
  trotzdemSpeichern?: boolean
  version?: number
  /**
   * Only when creating: stored Belege that wait for the Belegprüfung and become the Belege of the
   * new Buchung in the same step. Refused (400 at `belegIds`) when one is unknown in this Mandant,
   * discarded or proves another Buchung; then nothing is saved.
   */
  belegIds?: string[]
}

const base = (mandantId: string) => `/mandanten/${mandantId}/buchungen`

export const buchungenKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'buchungen'] as const,
  jahr: (mandantId: string, jahr: number) => [...buchungenKeys.all(mandantId), 'jahr', jahr] as const,
  buchung: (mandantId: string, id: string) => [...buchungenKeys.all(mandantId), 'buchung', id] as const,
}

/** The Buchungen whose Stichtag falls into the year, oldest first, and the reported periods of that year. */
export const buchungenJahrQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: buchungenKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<BuchungenJahr>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

export const buchungQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: buchungenKeys.buchung(mandantId, id),
    queryFn: ({ signal }) => api<BuchungView>(`${base(mandantId)}/${id}`, { signal }),
  })

export const createBuchung = (mandantId: string, eingabe: BuchungEingabe) => api<BuchungView>(base(mandantId), { body: eingabe })

export const updateBuchung = (mandantId: string, id: string, eingabe: BuchungEingabe) =>
  api<BuchungView>(`${base(mandantId)}/${id}`, { method: 'PUT', body: eingabe })

/**
 * Only for a Buchung of a closed year (or a festgeschriebene): while its year is open the server refuses with 409 „Ändern
 * statt stornieren“ – such a Buchung is changed or deleted instead. Without `datum` the server dates the Storno today.
 */
export const stornoBuchung = (mandantId: string, id: string, storno: { datum?: string; zahlungsdatum?: string; begruendung?: string }) =>
  api<BuchungView>(`${base(mandantId)}/${id}/storno`, { body: storno })

export const deleteBuchung = (mandantId: string, id: string, version?: number) =>
  api<BuchungView>(`${base(mandantId)}/${id}${version === undefined ? '' : `?version=${version}`}`, { method: 'DELETE' })

/** One position as far as the hints while typing need it. */
export interface EinordnungPosition {
  kategorieId: string | null
  netto: number | null
  steuerschluessel: string | null
  umsatzsteuer: number | null
  privatanteilProzent: number | null
}

/** The fields of a Buchung being typed; every one may still be missing. */
export interface EinordnungFrage {
  art: BuchungArt
  belegdatum: string | null
  leistungsdatum: string | null
  zahlungsdatum: string | null
  positionen: EinordnungPosition[]
  exceptBuchungId: string | null
  geschaeftspartnerId: string | null
}

/**
 * What the form says while typing, decided by the server: the reported period the Buchung would fall into (it counts there
 * and shows as a difference to the report); a possible assignment to the neighbouring year of the Einnahmen-Ausgaben-Rechnung;
 * positions that probably belong into the Anlagenverzeichnis.
 */
export interface BuchungEinordnung {
  gemeldet: { bezeichnung: string; gemeldetAm: string } | null
  /** Only for a Buchung changed that was caught up under the earlier rule and still counts there; else null. */
  nachgeholtIn: string | null
  /** No longer given: always false. Kept so older screens keep working. @deprecated */
  nurNachtrag: boolean
  jahreswechsel: { zahlungsjahr: number; zieljahr: number; zugeordnet: boolean } | null
  gwg: { index: number; kategorieName: string; grenze: number }[]
  /** The country code of a supplier in another EU state while no position is booked as innergemeinschaftlicher Erwerb. */
  erwerbAus: string | null
  /** An Erwerb shares the Buchung with a position whose key feeds other Kennzahlen: saving refuses it. */
  erwerbGemischt: boolean
  /**
   * By these dates no Vorsteuer is deducted (Kleinunternehmer or no Unternehmer on the day of payment, before payment the
   * Leistungsdatum, else the Belegdatum): an Ausgabe counts with its Umsatzsteuer. The one rule of the server.
   */
  ohneVorsteuerabzug: boolean
  /**
   * Where the Buchung would count by the dates typed so far and which day decides, with the finished sentence – as
   * `BuchungView.zaehlt` says it once saved; null without Art or Belegdatum.
   */
  zaehlt?: Zaehlauskunft | null
}

/** Asked once typing pauses; nothing is saved. Without Art or Belegdatum there is nothing to say. */
export const einordnungQuery = (mandantId: string, frage: EinordnungFrage | null) =>
  queryOptions({
    queryKey: [...buchungenKeys.all(mandantId), 'einordnung', frage] as const,
    enabled: frage !== null && /^\d{4}-\d{2}-\d{2}$/.test(frage.belegdatum ?? ''),
    staleTime: 10_000,
    queryFn: ({ signal }) => api<BuchungEinordnung>(`${base(mandantId)}/einordnung`, { body: frage, signal }),
  })

/**
 * The server refused because the same business case seems booked already (docs/DOPPELTE.md: likely or sure, among them the
 * same Belegnummer of the same partner); saving again with `trotzdemSpeichern` books it anyway. The answer names the best
 * counterpart as `bestehendeBuchung` and all of them as `doppelte` (see `doppelteAusFehler`).
 */
export function istDoppelterBeleg(error: unknown): error is ApiError {
  return error instanceof ApiError && error.status === 409 && 'trotzdemSpeichern' in error.fieldErrors
}

/** The counterparts of a refusal `istDoppelterBeleg`, best first; empty for any other error. */
export function doppelteAusFehler(error: unknown): GeschaeftsfallTreffer[] {
  return istDoppelterBeleg(error) && Array.isArray(error.extensions.doppelte) ? (error.extensions.doppelte as GeschaeftsfallTreffer[]) : []
}

// The same business case booked twice (docs/DOPPELTE.md).

/** How sure the rule is: Moeglich only hints, Wahrscheinlich and Sicher stop a second Buchung and are listed. */
export type GeschaeftsfallStaerke = 'Moeglich' | 'Wahrscheinlich' | 'Sicher'

export type GeschaeftsfallGrund =
  | 'GleicherBetrag'
  | 'GleicheBelegnummer'
  | 'BelegnummerInBankzeile'
  | 'GleicherPartner'
  | 'GleichesBelegdatum'
  | 'NahesBelegdatum'
  | 'ZahlungKurzDanach'
  | 'ZahlungSpaeter'
  | 'ErgaenzenSich'

/** A reason of the rule with its words for the screen („gleiche Belegnummer“). */
export interface DoppeltGrund {
  grund: GeschaeftsfallGrund
  text: string
}

/**
 * A Buchung in short form: `brutto` is the total of its positions with their sign; `stichtag` and `zeitraum` as the
 * Buchungsliste says; `gesperrt`: it cannot be changed (as `BuchungView.gesperrt`). `hatBeleg`/`hatBankzeile` follow from the lists.
 */
export interface BuchungKurzform {
  id: string
  art: BuchungArt
  status: BuchungStatus
  herkunft: Herkunft
  geschaeftspartnerId: string
  partnerName: string
  belegnummer: string
  belegdatum: string
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg
  brutto: number
  stichtag: string
  zeitraum: string | null
  gesperrt: boolean
  belegIds: string[]
  bankzeilen: BuchungBankzeile[]
  /** The invoice of the application the Buchung belongs to. */
  rechnung: { id: string; nummer: string | null; stornorechnung: boolean } | null
  version: number
  /** A Beleg, or the Buchung of an invoice. */
  hatBeleg: boolean
  hatBankzeile: boolean
}

/** A Buchung the rule takes for the same business case, with how sure and why. */
export interface GeschaeftsfallTreffer {
  buchung: BuchungKurzform
  staerke: GeschaeftsfallStaerke
  gruende: DoppeltGrund[]
}

/** A waiting Beleg that could be the document of a Buchung, by what its recognition read. */
export interface BelegTreffer {
  beleg: Beleg
  staerke: GeschaeftsfallStaerke
  gruende: DoppeltGrund[]
}

/** Eigene: the staying Buchung keeps its payment (or stays unpaid); Uebernommen: it gets the other one's. */
export type ZahlungNachZusammenfuehren = 'Eigene' | 'Uebernommen'

/** What merging does: Belege and bank lines the staying Buchung receives, its payment afterwards, and the sentence about it. */
export interface ZusammenfuehrungFolgen {
  belegeDazu: string[]
  bankzeilenDazu: BuchungBankzeile[]
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg
  zahlung: ZahlungNachZusammenfuehren
  satz: string
}

export type ZusammenfuehrungHindernis =
  | 'Selbe'
  | 'ArtVerschieden'
  | 'BetragVerschieden'
  | 'Vorschlag'
  | 'Storno'
  /** Since docs/AENDERN-STATT-STORNO.md only for a festgeschriebene Buchung; a reported one is merged like any. */
  | 'Gemeldet'
  | 'JahrAbgeschlossen'
  | 'AusRechnung'
  | 'RechnungUnbezahlt'
  | 'AusJahresuebernahme'
  | 'Wirtschaftsgut'
  | 'BeideBankzeilen'
  | 'InVerwendung'
  | 'Zahlung'

/** Why merging is not possible; `satz` says what works instead. */
export interface ZusammenfuehrungAblehnung {
  grund: ZusammenfuehrungHindernis
  satz: string
}

/** A decision „ist nicht doppelt“: who took it (null when the person is unknown) and when. */
export interface NichtDoppeltView {
  id: string
  buchungId: string
  andereBuchungId: string
  entschiedenVon: string | null
  entschiedenAm: string
}

/**
 * Two Buchungen likely or surely the same business case: `bleibt` is the one recommended to stay, `entfaellt` the one merging
 * deletes. Either `folgen` (what merging would do) or `nichtMoeglich` (why not) is set. `nichtDoppelt` for a dismissed pair.
 */
export interface DoppeltesPaar {
  bleibt: BuchungKurzform
  entfaellt: BuchungKurzform
  staerke: GeschaeftsfallStaerke
  gruende: DoppeltGrund[]
  folgen: ZusammenfuehrungFolgen | null
  nichtMoeglich: ZusammenfuehrungAblehnung | null
  nichtDoppelt: NichtDoppeltView | null
}

/** The pairs of a year, most certain first, each Buchung in one pair at most; `nichtDoppelt` the dismissed pairs. */
export interface MoeglicheDoppelte {
  jahr: number
  paare: DoppeltesPaar[]
  nichtDoppelt: DoppeltesPaar[]
}

/** Merging the Buchung of the address with `andereBuchungId`, each in the version that was read (required to merge). */
export interface ZusammenfuehrungEingabe {
  andereBuchungId: string
  version?: number
  andereVersion?: number
}

/** Both sides as they are and the staying one as it would be, or the refusal (then `ergebnis` and `folgen` are null). */
export interface ZusammenfuehrungVorschau {
  bleibt: BuchungView
  entfaellt: BuchungView
  ergebnis: BuchungView | null
  folgen: ZusammenfuehrungFolgen | null
  ablehnung: ZusammenfuehrungAblehnung | null
}

/** The staying Buchung after merging, the deleted one, and what moved. */
export interface Zusammengefuehrt {
  buchung: BuchungView
  entfallen: BuchungVerweis
  folgen: ZusammenfuehrungFolgen
}

/** The pairs of the year; under the key of the Buchungen, so that every change reloads them. */
export const moeglicheDoppelteQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: [...buchungenKeys.all(mandantId), 'moegliche-doppelte', jahr] as const,
    queryFn: ({ signal }) => api<MoeglicheDoppelte>(`${base(mandantId)}/moegliche-doppelte?jahr=${jahr}`, { signal }),
  })

/**
 * The payments around the turn of the year a person may still assign to the neighbouring year of the
 * Einnahmen-Ausgaben-Rechnung (`zaehlt.jahreswechsel.entscheidung` is `Offen`), in the order of payment. Under the key of the
 * Buchungen, so that an assignment (`useSetEaJahr`) or any change reloads it; assigning stays a person's step.
 */
export const jahreswechselOffenQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: [...buchungenKeys.all(mandantId), 'jahreswechsel', jahr] as const,
    queryFn: ({ signal }) => api<JahreswechselOffen>(`${base(mandantId)}/jahreswechsel?jahr=${jahr}`, { signal }),
  })

/** The waiting Belege that could be the document of a Buchung, most certain first. */
export const passendeBelegeQuery = (mandantId: string, buchungId: string) =>
  queryOptions({
    queryKey: [...buchungenKeys.all(mandantId), 'passende-belege', buchungId] as const,
    queryFn: ({ signal }) => api<BelegTreffer[]>(`${base(mandantId)}/${buchungId}/passende-belege`, { signal }),
  })

/** What merging `id` with the other one would do, or why not. Changes nothing (a POST because it names two Buchungen). */
export const zusammenfuehrenVorschauQuery = (mandantId: string, id: string, andereBuchungId: string) =>
  queryOptions({
    queryKey: [...buchungenKeys.all(mandantId), 'zusammenfuehren-vorschau', id, andereBuchungId] as const,
    queryFn: ({ signal }) => api<ZusammenfuehrungVorschau>(`${base(mandantId)}/${id}/zusammenfuehren/vorschau`, { body: { andereBuchungId }, signal }),
  })

/**
 * Makes one Buchung of two; refused (409) with `ablehnung` in the extensions and the sentence as detail, or as changed
 * meanwhile. The bank lines reload too: their assignments moved.
 */
export function useZusammenfuehren(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, eingabe }: { id: string; eingabe: ZusammenfuehrungEingabe }) =>
      api<Zusammengefuehrt>(`${base(mandantId)}/${id}/zusammenfuehren`, { body: eingabe }),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: belegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: ['mandanten', mandantId, 'bank'] }),
      ]),
  })
}

/** Records „ist nicht doppelt“ for two Buchungen. */
export function useNichtDoppelt(mandantId: string) {
  return useBuchungMutation(mandantId, (paar: { buchungId: string; andereBuchungId: string }) =>
    api<NichtDoppeltView>(`${base(mandantId)}/nicht-doppelt`, { body: paar }),
  )
}

/** Takes „ist nicht doppelt“ back; the pair is listed again. */
export function useNichtDoppeltZuruecknehmen(mandantId: string) {
  return useBuchungMutation(mandantId, (id: string) => api<NichtDoppeltView>(`${base(mandantId)}/nicht-doppelt/${id}`, { method: 'DELETE' }))
}

/**
 * After any change every list and Buchung of the Mandant reloads: a Storno changes the original too.
 * So do the Belege (a new Buchung takes some along) and the list „Fehlt noch“ of the Vorlagen,
 * which compares Vorlagen with the Buchungen.
 */
function useBuchungMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: belegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: [...stammdatenKey(mandantId, 'vorlagen'), 'fehlend'] }),
      ]),
  })
}

export function useCreateBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, (eingabe: BuchungEingabe) => createBuchung(mandantId, eingabe))
}

/** Refused (409) when someone changed the Buchung since `eingabe.version`, or when it is locked. */
export function useUpdateBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: BuchungEingabe }) => updateBuchung(mandantId, id, eingabe))
}

export function useStornoBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, ({ id, begruendung }: { id: string; begruendung?: string }) => stornoBuchung(mandantId, id, { begruendung }))
}

/**
 * Assigns a Buchung to the neighbouring year of the Einnahmen-Ausgaben-Rechnung, or back to the year of payment
 * (`jahr` null). The statements of the years concerned reload.
 */
export function useSetEaJahr(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, jahr, version }: { id: string; jahr: number | null; version: number }) =>
      api<BuchungView>(`${base(mandantId)}/${id}/ea-jahr`, { method: 'PUT', body: { jahr, version } }),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ['mandanten', mandantId, 'einnahmen-ausgaben'] }),
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
      ]),
  })
}

/** Takes back a fresh entry („Rückgängig“). */
export function useDeleteBuchung(mandantId: string) {
  return useBuchungMutation(mandantId, ({ id, version }: { id: string; version?: number }) => deleteBuchung(mandantId, id, version))
}
