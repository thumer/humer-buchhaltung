import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import type { BuchungArt, BuchungEingabe, BuchungStatus, Herkunft, Zahlungsweg } from './buchungen.ts'
import { buchungenKeys } from './buchungen.ts'
import { api, ApiError, sessionEndedEvent } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'
import { rechnungenKeys } from './rechnungen.ts'
import { uvaKeys } from './uva.ts'
import { vorschlaegeKeys } from './vorschlaege.ts'

// Bank statements of a Mandant (docs/BANKIMPORT.md): importing a statement of an account (preview, then exactly the file
// previewed), the worklist of its lines with proposals, and clearing each line by a person. Every proposal, count and
// sum comes from the server; nothing is matched or calculated here. Amounts carry the sign of the account (negative is
// money going out), dates are ISO days ("2026-11-30").

export type BankauszugArt = 'Csv' | 'Pdf'
export type Dublettenstand = 'Neu' | 'SchonVorhanden' | 'Fraglich'
export type BankbewegungStand = 'Offen' | 'Zugeordnet' | 'ImEingang' | 'KeinGeschaeftsfall'
export type KeinGeschaeftsfallGrund = 'Privat' | 'Umbuchung' | 'Rueckbuchung' | 'Sonstiges'
export type BankVorschlagArt = 'Zuordnung' | 'Sammelzahlung' | 'Teilzahlung' | 'Rueckbuchung' | 'NeueBuchung' | 'KeinGeschaeftsfall'
export type BankFilter = 'Offen' | 'Geklaert' | 'Alle'
export type BankregelMerkmal = 'GegenIban' | 'Gegenpartei' | 'Text'
export type BankregelErgebnis = 'Partner' | 'KeinGeschaeftsfall'

/** An account of the Mandant with where its lines stand. `iban` is compact, as in the master data. */
export interface BankkontoStand {
  id: string
  label: string
  iban: string
  isActive: boolean
  offen: number
  imEingang: number
  geklaert: number
  auszuegeAb: string | null
  auszuegeBis: string | null
  letzterImport: string | null
}

export interface BankUebersicht {
  konten: BankkontoStand[]
  offen: number
}

/** A stored line a line of a new file is, or may be. */
export interface BankVorhandeneZeile {
  id: string
  buchungsdatum: string
  betrag: number
  text: string
  stand: BankbewegungStand
}

export interface BankVorschauZeile {
  index: number
  /** Names a questionable line when it is taken anyway. */
  fingerabdruck: string
  buchungsdatum: string
  valuta: string | null
  betrag: number
  text: string
  gegenpartei: string | null
  stand: Dublettenstand
  vorhanden: BankVorhandeneZeile | null
}

/** What a PDF states about its lines; found to match the lines read. */
export interface BankauszugKontrolle {
  anfangssaldo: number | null
  endsaldo: number | null
  gutschriften: number | null
  lastschriften: number | null
}

/** What importing a file would do; nothing is stored. The import takes the file only with this `pruefsumme`. */
export interface BankauszugVorschau {
  art: BankauszugArt
  pruefsumme: string
  von: string
  bis: string
  anzahl: number
  neu: number
  schonVorhanden: number
  fraglich: number
  summeEingaenge: number
  summeAusgaenge: number
  kontrolle: BankauszugKontrolle | null
  ausPdf: boolean
  dateiSchonImportiert: boolean
  /** The file names no account (a CSV whose name was changed): the person checks it is the right one. */
  kontoNichtGenannt: boolean
  /** A PDF that states neither balances nor sums: its lines were not checked against anything. */
  nichtGegengeprueft: boolean
  zeilen: BankVorschauZeile[]
}

export interface BankimportErgebnis {
  importId: string
  neu: number
  schonVorhanden: number
  fraglich: number
  fraglichUebernommen: number
  von: string
  bis: string
}

/** The labelled parts of a line's text. */
export interface BankzeileTeile {
  gegenpartei: string | null
  gegenIban: string | null
  gegenBic: string | null
  zahlungsreferenz: string | null
  verwendungszweck: string | null
  auftraggeberreferenz: string | null
  mandat: string | null
  creditorId: string | null
  vorspann: string | null
}

/** A Buchung a line is assigned to. `fehlt`: the Buchung is gone, the line counts as open again. */
export interface BankZuordnung {
  buchungId: string
  betrag: number
  belegnummer: string | null
  partnerName: string | null
  belegdatum: string | null
  art: BuchungArt | null
  status: BuchungStatus | null
  fehlt: boolean
  rechnungId: string | null
  /** This assignment recorded the payment of the Buchung. */
  zahlungGesetzt: boolean
}

/** A Buchung of a proposal. `betrag` is the part of the line it would get; `hinweis` what assigning would change. */
export interface BankVorschlagPosten {
  buchungId: string
  betrag: number
  belegnummer: string
  partnerName: string
  art: BuchungArt
  belegdatum: string
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg
  brutto: number
  offen: number
  rechnungId: string | null
  rechnungNummer: string | null
  hinweis: string | null
  /**
   * Paid already on another day than the line's, and that day may still change (not reported, not festgeschrieben, no
   * closed year, no invoice confirmed as paid): „Zahlungsdatum der Bank übernehmen“ (`zahlungsdatumUebernehmen`) takes the
   * line's day over. False otherwise; then the Buchung keeps its day and `hinweis` says why.
   */
  zahlungsdatumUebernehmbar: boolean
}

/**
 * A Buchung as the server prepared it for a line, in the shape of the Buchung input (every field may still be missing).
 * Converted for the form in src/bank/texte.ts.
 */
export interface BankBuchungEntwurf {
  art: BuchungArt | null
  geschaeftspartnerId: string | null
  belegnummer: string | null
  belegdatum: string | null
  leistungsdatum: string | null
  zahlungsdatum: string | null
  zahlungsweg: Zahlungsweg | null
  technischeAnlageId: string | null
  begruendung: string | null
  positionen:
    | {
        bezeichnung: string | null
        kategorieId: string | null
        steuerschluessel: string | null
        netto: number | null
        umsatzsteuer: number | null
        brutto: number | null
        privatanteilProzent: number | null
      }[]
    | null
  herkunft: Herkunft | null
}

/** A new Buchung prepared for a line. Without `vollstaendig`, `fehlt` says what is missing. */
export interface BankNeueBuchung {
  eingabe: BankBuchungEntwurf
  partnerName: string | null
  kategorieName: string | null
  vollstaendig: boolean
  fehlt: string[]
  herkunft: string[]
}

/** A proposal for a line; only a proposal, a person confirms it. */
export interface BankVorschlag {
  art: BankVorschlagArt
  quelle: string
  punkte: number
  eindeutig: boolean
  posten: BankVorschlagPosten[]
  begruendung: string[]
  rueckbuchungZuId: string | null
  rueckbuchung: BankVorhandeneZeile | null
  grund: KeinGeschaeftsfallGrund | null
  neueBuchung: BankNeueBuchung | null
}

/** A bank line of the worklist; `vorschlaege` best first for an open line. */
export interface Bankbewegung {
  id: string
  bankkontoId: string
  buchungsdatum: string
  valuta: string | null
  betrag: number
  text: string
  teile: BankzeileTeile
  stand: BankbewegungStand
  grund: KeinGeschaeftsfallGrund | null
  notiz: string | null
  zuordnungen: BankZuordnung[]
  vorschlagBuchungId: string | null
  rueckbuchungZuId: string | null
  vorschlaege: BankVorschlag[]
  zuruecknehmbar: boolean
  hinweis: string | null
  geklaertAm: string | null
  geklaertVon: string | null
  version: number
  /** A Vorschlag of the line was confirmed in the Eingang with another amount, day or way of payment; hinweis says what. */
  bitteAnsehen: boolean
}

export interface BankArbeitsliste {
  bankkontoId: string
  filter: BankFilter
  offen: number
  imEingang: number
  geklaert: number
  /** Open lines whose best proposal is clear. */
  eindeutig: number
  auszuegeAb: string | null
  auszuegeBis: string | null
  zeilen: Bankbewegung[]
  /** Cleared lines of the filter not shown yet (ask for more with a larger nzahl). */
  weitere: number
}

/** A Buchung found by „Andere Buchung …“. */
export interface BankBuchungTreffer {
  buchung: BankVorschlagPosten
  betragGleich: boolean
}

export interface BankZuordnungPosten {
  buchungId: string
  /** Without it: the line's amount (one Buchung) or the Buchung's open amount (several). */
  betrag?: number | null
}

/** Assigning one line to the Buchungen the person saw and confirmed. */
export interface BankZuordnungEingabe {
  bewegungId: string
  version: number
  posten: BankZuordnungPosten[]
  zahlungsdatumUebernehmen: boolean
  merken: boolean
}

export interface KeinGeschaeftsfallEingabe {
  version: number
  grund: KeinGeschaeftsfallGrund | null
  notiz?: string | null
  merken: boolean
}

export interface BankVorschlagEingabe {
  version: number
  geschaeftspartnerId?: string | null
  kategorieId?: string | null
  steuerschluessel?: string | null
  belegnummer?: string | null
  merken: boolean
}

export interface BankregelView {
  id: string
  merkmal: BankregelMerkmal
  wert: string
  ergebnis: BankregelErgebnis
  geschaeftspartnerId: string | null
  partnerName: string | null
  kategorieId: string | null
  kategorieName: string | null
  art: BuchungArt | null
  grund: KeinGeschaeftsfallGrund | null
  gelerntAm: string
  gelerntVon: string | null
  version: number
}

/** Open items of an account for the days its statements cover. */
export interface BankOffenePosten {
  bankkontoId: string
  von: string | null
  bis: string | null
  bankzeilen: Bankbewegung[]
  buchungenOhneBankzeile: BankVorschlagPosten[]
  /** The days the statements actually cover; a gap between two statements is no day without bank line. */
  abschnitte: { von: string; bis: string }[] | null
}

/** A statement has at most 5 MB; checked here too, so that nobody waits for a refusal. */
export const maxAuszugBytes = 5 * 1024 * 1024

const base = (mandantId: string) => `/mandanten/${mandantId}/bank`

export const bankKeys = {
  /** Everything about the bank lines of a Mandant; invalidated after every change. */
  all: (mandantId: string) => ['mandanten', mandantId, 'bank'] as const,
  uebersicht: (mandantId: string) => [...bankKeys.all(mandantId), 'uebersicht'] as const,
  zeilen: (mandantId: string, kontoId: string, filter: BankFilter, anzahl = 100) => [...bankKeys.all(mandantId), 'zeilen', kontoId, filter, anzahl] as const,
  zeile: (mandantId: string, id: string) => [...bankKeys.all(mandantId), 'zeile', id] as const,
  offenePosten: (mandantId: string, kontoId: string) => [...bankKeys.all(mandantId), 'offene-posten', kontoId] as const,
  regeln: (mandantId: string) => [...bankKeys.all(mandantId), 'regeln'] as const,
  suche: (mandantId: string, id: string, suche: string) => [...bankKeys.all(mandantId), 'suche', id, suche] as const,
}

export const bankUebersichtQuery = (mandantId: string) =>
  queryOptions({
    queryKey: bankKeys.uebersicht(mandantId),
    queryFn: ({ signal }) => api<BankUebersicht>(base(mandantId), { signal }),
  })

export const bankzeilenQuery = (mandantId: string, kontoId: string, filter: BankFilter, anzahl = 100) =>
  queryOptions({
    queryKey: bankKeys.zeilen(mandantId, kontoId, filter, anzahl),
    queryFn: ({ signal }) => api<BankArbeitsliste>(`${base(mandantId)}/konten/${kontoId}/zeilen?filter=${filter}&anzahl=${anzahl}`, { signal }),
  })

export const bankzeileQuery = (mandantId: string, id: string) =>
  queryOptions({
    queryKey: bankKeys.zeile(mandantId, id),
    queryFn: ({ signal }) => api<Bankbewegung>(`${base(mandantId)}/zeilen/${id}`, { signal }),
  })

export const bankOffenePostenQuery = (mandantId: string, kontoId: string) =>
  queryOptions({
    queryKey: bankKeys.offenePosten(mandantId, kontoId),
    queryFn: ({ signal }) => api<BankOffenePosten>(`${base(mandantId)}/konten/${kontoId}/offene-posten`, { signal }),
  })

export const bankregelnQuery = (mandantId: string) =>
  queryOptions({
    queryKey: bankKeys.regeln(mandantId),
    queryFn: ({ signal }) => api<BankregelView[]>(`${base(mandantId)}/regeln`, { signal }),
  })

/** „Andere Buchung …“. A POST, because a name typed there never belongs in an address. Stores nothing. */
export const bankSucheQuery = (mandantId: string, bewegungId: string, suche: string) =>
  queryOptions({
    queryKey: bankKeys.suche(mandantId, bewegungId, suche),
    queryFn: ({ signal }) => api<BankBuchungTreffer[]>(`${base(mandantId)}/zeilen/${bewegungId}/suche`, { body: { suche }, signal }),
    staleTime: 10_000,
  })

// --- Upload ---------------------------------------------------------------------------------------

/**
 * Sends a statement as multipart/form-data: first the small fields (the confirmation of an import), then the file – the
 * server reads them in this order. The client header goes along as with every changing request.
 */
async function sendeAuszug<T>(path: string, file: File, felder: Record<string, string> = {}): Promise<T> {
  if (file.size > maxAuszugBytes) {
    throw new ApiError(413, 'Die Datei ist größer als 5 MB. Bitte in Mein ELBA einen kürzeren Zeitraum exportieren.')
  }

  const form = new FormData()
  for (const [name, value] of Object.entries(felder)) form.append(name, value)
  form.append('file', file, file.name)

  let response: Response
  try {
    response = await fetch(`/api${path}`, {
      method: 'POST',
      headers: { Accept: 'application/json', 'X-HB-Client': 'web' },
      body: form,
      credentials: 'same-origin',
    })
  } catch {
    throw new ApiError(0, 'Die Verbindung ist abgebrochen. Bitte die Verbindung prüfen und noch einmal versuchen.')
  }

  const body = await lesen(response)
  if (response.ok) return body as T
  if (response.status === 401) window.dispatchEvent(new Event(sessionEndedEvent))

  const problem = (body ?? {}) as { title?: string; detail?: string; errors?: Record<string, string[]> }
  const message =
    problem.detail ?? problem.title ?? (response.status === 413 ? 'Die Datei ist zu groß.' : `Unerwarteter Fehler (Status ${response.status}).`)
  throw new ApiError(response.status, message, problem.errors, problem.title)
}

async function lesen(response: Response): Promise<unknown> {
  if (!(response.headers.get('Content-Type') ?? '').includes('json')) return undefined
  try {
    return (await response.json()) as unknown
  } catch {
    return undefined
  }
}

/** Reads a statement and says what importing it would do; stores nothing. */
export const vorschauAuszug = (mandantId: string, kontoId: string, file: File) =>
  sendeAuszug<BankauszugVorschau>(`${base(mandantId)}/konten/${kontoId}/vorschau`, file)

/** Imports exactly the file of the preview; questionable lines only where named by fingerprint. */
export const importiereAuszug = (mandantId: string, kontoId: string, file: File, pruefsumme: string, fraglichUebernehmen: string[]) =>
  sendeAuszug<BankimportErgebnis>(`${base(mandantId)}/konten/${kontoId}/importe`, file, {
    bestaetigung: JSON.stringify({ pruefsumme, fraglichUebernehmen }),
  })

// --- Changes --------------------------------------------------------------------------------------

/**
 * After every step the bank pages reload, and so does everything the step may have touched in the books: a payment
 * recorded or taken back (Buchungen, invoices, UVA, Einnahmen-Ausgaben-Rechnung), a Vorschlag laid into the Eingang.
 */
function useBankMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: bankKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: vorschlaegeKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: rechnungenKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: uvaKeys.all(mandantId) }),
        queryClient.invalidateQueries({ queryKey: einnahmenAusgabenKeys.all(mandantId) }),
      ]),
  })
}

export function useVorschauAuszug(mandantId: string) {
  return useMutation({
    mutationFn: ({ kontoId, file }: { kontoId: string; file: File }) => vorschauAuszug(mandantId, kontoId, file),
  })
}

export function useImportiereAuszug(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ kontoId, file, pruefsumme, fraglichUebernehmen }: { kontoId: string; file: File; pruefsumme: string; fraglichUebernehmen: string[] }) =>
      importiereAuszug(mandantId, kontoId, file, pruefsumme, fraglichUebernehmen),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: bankKeys.all(mandantId) }),
  })
}

/** All or none. */
export const useZuordnen = (mandantId: string) =>
  useBankMutation(mandantId, (zuordnungen: BankZuordnungEingabe[]) =>
    api<Bankbewegung[]>(`${base(mandantId)}/zuordnungen`, { body: { zuordnungen } }),
  )

/** Lays the prepared Buchung into the Eingang; refused with field errors when it is not complete. */
export const useVorschlagAusZeile = (mandantId: string) =>
  useBankMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: BankVorschlagEingabe }) =>
    api<Bankbewegung>(`${base(mandantId)}/zeilen/${id}/vorschlag`, { body: eingabe }),
  )

/** Enters a confirmed Buchung paid on the line's day through the bank and assigns the line to it. */
export const useBuchungAusZeile = (mandantId: string) =>
  useBankMutation(mandantId, ({ id, version, buchung, merken }: { id: string; version: number; buchung: BuchungEingabe; merken: boolean }) =>
    api<Bankbewegung>(`${base(mandantId)}/zeilen/${id}/buchung`, { body: { version, buchung, merken } }),
  )

export const useKeinGeschaeftsfall = (mandantId: string) =>
  useBankMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: KeinGeschaeftsfallEingabe }) =>
    api<Bankbewegung>(`${base(mandantId)}/zeilen/${id}/kein-geschaeftsfall`, { body: eingabe }),
  )

export const useRueckbuchung = (mandantId: string) =>
  useBankMutation(mandantId, ({ id, version, gegenzeileId }: { id: string; version: number; gegenzeileId: string }) =>
    api<Bankbewegung>(`${base(mandantId)}/zeilen/${id}/rueckbuchung`, { body: { version, gegenzeileId } }),
  )

/** Takes back what cleared the line; the line is open again. */
export const useZuruecknehmen = (mandantId: string) =>
  useBankMutation(mandantId, ({ id, version }: { id: string; version: number }) =>
    api<Bankbewegung>(`${base(mandantId)}/zeilen/${id}/klaerung?version=${version}`, { method: 'DELETE' }),
  )

export function useRegelLoeschen(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version: number }) =>
      api<BankregelView>(`${base(mandantId)}/regeln/${id}?version=${version}`, { method: 'DELETE' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: bankKeys.all(mandantId) }),
  })
}
