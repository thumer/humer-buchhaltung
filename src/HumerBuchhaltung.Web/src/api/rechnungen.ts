import { queryOptions, useMutation, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { belegeKeys } from './belege.ts'
import { buchungenKeys } from './buchungen.ts'
import { ApiError, api, apiErrorFrom, sessionEndedEvent } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'
import { dateiname } from './export.ts'
import { stammdatenKey } from './stammdaten.ts'
import { uvaKeys } from './uva.ts'
import { vermittlungsfaelleKeys } from './vermittlungsfaelle.ts'

// The outgoing invoices of a Mandant as the server sends them. Every figure – net per line, tax per
// rate, gross, the number an invoice would get, what is still missing before it can be issued – is
// the server's; the pages only show it.

export type RechnungArt = 'Rechnung' | 'Stornorechnung'
export type RechnungStatus = 'Entwurf' | 'Ausgestellt' | 'Bezahlt' | 'Storniert'
export type UmsatzsteuerStatus = 'Regelbesteuerung' | 'Kleinunternehmer' | 'KeinUnternehmer'
/** How an invoice is paid: money only, never a withdrawal. */
export type RechnungZahlungsweg = 'Bank' | 'Bar'

export type PflichtangabeCode =
  | 'KeinRegelwerk'
  | 'KleinunternehmerOhneRegel'
  | 'KeinSteuerprofil'
  | 'KeinUnternehmer'
  | 'AusstellerName'
  | 'AusstellerAnschrift'
  | 'AusstellerUid'
  | 'Bankkonto'
  | 'Empfaenger'
  | 'EmpfaengerAnschrift'
  | 'EmpfaengerUid'
  | 'Leistungszeitraum'
  | 'KeinePosition'
  | 'PositionBezeichnung'
  | 'PositionKategorie'
  | 'PositionSteuerschluessel'
  | 'BetragNichtPositiv'
  | 'FallNichtAbrechenbar'
  | 'FallAndererAuftraggeber'

/** What is missing before an invoice can be issued, with the server's sentence that says where to enter it. */
export interface Pflichtangabe {
  code: PflichtangabeCode | (string & {})
  /** The field it belongs to: `leistungBis`, `positionen.0.kategorieId`, or a place outside the invoice. */
  field: string
  /** true keeps the invoice from being issued; false is a hint. */
  blockiert: boolean
  text: string
}

export interface RechnungPositionView {
  nr: number
  bezeichnung: string | null
  menge: number
  einheit: string | null
  einzelpreis: number
  steuerschluessel: string | null
  kategorieId: string | null
  kategorieName: string | null
  vermittlungsfallId: string | null
  vermittlungsfallBezeichnung: string | null
  auftragsnummer: string | null
  auftragssumme: number | null
  provisionssatzProzent: number | null
  /**
   * On a commission line: its amount is not order sum × rate (set by hand at the case, or a figure is missing). Then show
   * no equation; the PDF says „Provision laut Vereinbarung“. False on a free line.
   */
  provisionUeberschrieben: boolean
  netto: number
  /** null on a draft whose year has no rule set. */
  steuersatzProzent: number | null
  umsatzsteuer: number | null
  brutto: number | null
}

export interface RechnungSteuersatz {
  steuersatzProzent: number
  netto: number
  umsatzsteuer: number
  brutto: number
}

export interface RechnungEmpfaenger {
  geschaeftspartnerId: string | null
  name: string | null
  zusatz: string | null
  strasse: string | null
  plz: string | null
  ort: string | null
  land: string | null
  uid: string | null
}

export interface RechnungVerweis {
  id: string
  art: RechnungArt
  nummer: string | null
  rechnungsdatum: string | null
}

export interface RechnungView {
  id: string
  art: RechnungArt
  status: RechnungStatus
  nummer: string | null
  rechnungsdatum: string | null
  leistungVon: string | null
  leistungBis: string | null
  betreff: string | null
  text: string | null
  empfaenger: RechnungEmpfaenger
  umsatzsteuer: UmsatzsteuerStatus | null
  /** The Kleinunternehmer's note as printed; on a draft as it would be printed. */
  befreiungshinweis: string | null
  positionen: RechnungPositionView[]
  jeSteuersatz: RechnungSteuersatz[]
  summeNetto: number
  summeUmsatzsteuer: number | null
  summeBrutto: number | null
  faelligAm: string | null
  /** Days since `faelligAm` while open and overdue. */
  ueberfaelligTage: number | null
  bezahltAm: string | null
  zahlungsweg: RechnungZahlungsweg | null
  letzteErinnerungAm: string | null
  uebernommen: boolean
  buchungId: string | null
  belegId: string | null
  stornoVon: RechnungVerweis | null
  storniertDurch: RechnungVerweis | null
  korrekturVon: RechnungVerweis | null
  /** Only on a draft. */
  pflichtangaben: Pflichtangabe[]
  /** Only on a draft: the number it would get if issued on the date asked for (today by default). */
  naechsteNummer: string | null
  ausgestelltAm: string | null
  ausgestelltVon: string | null
  zahlungZuruecknehmbar: boolean
  version: number
  /** The reported period whose Berichtigung still waits for this invoice's Buchung („3. Quartal 2026“). */
  nachtragIn: string | null
  /** On the correction of a paid invoice: its payment can be carried over when issuing (`zahlungUebertragen`). */
  zahlungUebertragbar: boolean
  /** There is a PDF to show: the invoice's own, or for a taken-over one a PDF laid to its Buchung later. */
  hatPdf: boolean
  /** On a Stornorechnung: the original was paid and the refund is still to be confirmed with „bezahlt am“. */
  rueckzahlungMoeglich: boolean
  /** On a draft: the due date issuing would take (stored, else its day plus the payment term). */
  faelligAmVorschlag: string | null
  /** On a Stornorechnung settled by carrying the payment over: the correction that took it (no money went back). */
  zahlungUebertragenAuf: RechnungVerweis | null
  /** On such a correction: the cancelled invoice whose payment it took over. */
  zahlungUebertragenVon: RechnungVerweis | null
  /** On a paid invoice: whether and why its payment can be taken back; null while unpaid. */
  zahlungRuecknahme: ZahlungRuecknahme | null
  /** Whether the PDF prints the small line „Auftrag … · Auftragssumme … · Provision … %“ under each commission line. Fixed with issuing. */
  auftragsangabenDrucken: boolean
}

/**
 * Moeglich: its year is open – also when its period is reported (the UVA then shows the difference to the report).
 * Festgeschrieben: the year is closed. BisZurBerichtigung and Gemeldet are no longer sent (docs/AENDERN-STATT-STORNO.md);
 * kept so older screens keep compiling. @deprecated values BisZurBerichtigung, Gemeldet
 */
export type ZahlungRuecknahme = 'Moeglich' | 'BisZurBerichtigung' | 'Gemeldet' | 'Festgeschrieben'

export interface RechnungPositionEingabe {
  bezeichnung: string | null
  menge: number | null
  einheit: string | null
  einzelpreis: number | null
  /** null: the default of the Steuerprofil (KU, or 20 %). */
  steuerschluessel: string | null
  /** null: the default of the settings. */
  kategorieId: string | null
  /** A line of a case takes price and order details from the case. */
  vermittlungsfallId: string | null
}

export interface RechnungEingabe {
  geschaeftspartnerId: string | null
  leistungVon: string | null
  leistungBis: string | null
  betreff: string | null
  text: string | null
  positionen: RechnungPositionEingabe[]
  version?: number
  /** Kept with the draft; issuing takes them unless it is given others. */
  rechnungsdatum?: string | null
  faelligAm?: string | null
  /** Order sum and commission rate under each commission line of the PDF; missing or null: yes. */
  auftragsangabenDrucken?: boolean | null
}

export interface AusstellenEingabe {
  rechnungsdatum: string | null
  faelligAm: string | null
  version: number
  /** Issue without Umsatzsteuer although the Kleinunternehmer limit (with tolerance, or the year before) is exceeded. */
  grenzeBestaetigt?: boolean
  /** On the correction of a paid invoice: its payment counts for this one (same gross amount only). */
  zahlungUebertragen?: boolean
}

export interface ZahlungEingabe {
  bezahltAm: string
  zahlungsweg: RechnungZahlungsweg
  version: number
}

export interface StornoEingabe {
  datum: string | null
  text: string | null
  korrektur: boolean
  version: number
}

export interface StornoErgebnis {
  stornorechnung: RechnungView
  original: RechnungView
  korrektur: RechnungView | null
  /** The cancelled invoice was paid: the money goes back (confirm on the Stornorechnung) or over to the correction. */
  rueckzahlungOffen?: boolean
}

export interface UebernahmeEingabe {
  nummer: string
  rechnungsdatum: string | null
  faelligAm: string | null
  geschaeftspartnerId: string | null
  leistungVon: string | null
  leistungBis: string | null
  betreff: string | null
  text: string | null
  positionen: RechnungPositionEingabe[]
  bezahltAm: string | null
  zahlungsweg: RechnungZahlungsweg | null
  belegId: string | null
  /** The number is right although it is not the next of the year (asked once after `erwarteteNummer`). */
  nummerBestaetigt?: boolean
  /** An Einnahme booked already (e.g. from the take-over of the Quartalsmappen): it becomes the invoice's Buchung. */
  buchungId?: string | null
}

export interface OffeneRechnungen {
  rechnungen: RechnungView[]
  summe: number
  summeUeberfaellig: number
  /** How many of them are overdue, counted by the server. */
  anzahlUeberfaellig: number
}

export interface NummerVorschau {
  jahr: number
  nummer: string
  muster: string
  mindeststellen: number
}

export type KleinunternehmerStufe = 'ImRahmen' | 'NaehertSich' | 'Ueberschritten'
export type KleinunternehmerFolge = 'Keine' | 'EndetMitJahresende' | 'EndetSofort'

export interface KleinunternehmerStand {
  jahr: number
  umsatzgrenze: number
  toleranzgrenze: number
  warngrenze: number
  umsatz: number
  umsatzVorjahr: number
  stufe: KleinunternehmerStufe
  folge: KleinunternehmerFolge
  vorjahrUeberschritten: boolean
  bisZurGrenze: number
  grenzeUeberschrittenAm: string | null
  toleranzUeberschrittenAm: string | null
  /** The status of the Steuerprofil at the end of the year (or today in the current year). */
  umsatzsteuer: UmsatzsteuerStatus | null
  /** The drafts, which do not count yet. */
  imEntwurf: number
  anzahl: number
}

/** How the Mandant writes its invoices; the defaults until first saved. */
export interface Rechnungseinstellungen {
  nummernmuster: string | null
  mindeststellen: number | null
  zahlungszielTage: number | null
  kategorieId: string | null
  bankkontoId: string | null
  schlusstext: string | null
}

const base = (mandantId: string) => `/mandanten/${mandantId}/rechnungen`

export const rechnungenKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'rechnungen'] as const,
  jahr: (mandantId: string, jahr: number) => [...rechnungenKeys.all(mandantId), 'jahr', jahr] as const,
  rechnung: (mandantId: string, id: string, datum: string | null = null) => [...rechnungenKeys.all(mandantId), 'rechnung', id, datum] as const,
  offen: (mandantId: string) => [...rechnungenKeys.all(mandantId), 'offen'] as const,
  vorschau: (mandantId: string, eingabe: RechnungEingabe, datum: string | null) => [...rechnungenKeys.all(mandantId), 'vorschau', datum, eingabe] as const,
  naechsteNummer: (mandantId: string, jahr: number) => [...rechnungenKeys.all(mandantId), 'naechste-nummer', jahr] as const,
  kleinunternehmer: (mandantId: string, jahr: number) => [...rechnungenKeys.all(mandantId), 'kleinunternehmer', jahr] as const,
  einstellungen: (mandantId: string) => stammdatenKey(mandantId, 'rechnungseinstellungen'),
}

const mitDatum = (datum: string | null) => (datum ? `?datum=${datum}` : '')

/** The invoices of the year and every draft; drafts first, then the newest. */
export const rechnungenJahrQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: rechnungenKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<RechnungView[]>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
  })

/** One invoice; a draft as if issued on `datum` (today without it). */
export const rechnungQuery = (mandantId: string, id: string, datum: string | null = null) =>
  queryOptions({
    queryKey: rechnungenKeys.rechnung(mandantId, id, datum),
    queryFn: ({ signal }) =>
      api<RechnungView>(`${base(mandantId)}/${id}${mitDatum(datum)}`, {
        signal,
      }),
  })

export const offeneRechnungenQuery = (mandantId: string) =>
  queryOptions({
    queryKey: rechnungenKeys.offen(mandantId),
    queryFn: ({ signal }) => api<OffeneRechnungen>(`${base(mandantId)}/offen`, { signal }),
  })

/** A draft as it would be with what is typed now; stores nothing. */
export const vorschauQuery = (mandantId: string, eingabe: RechnungEingabe, datum: string | null = null) =>
  queryOptions({
    queryKey: rechnungenKeys.vorschau(mandantId, eingabe, datum),
    queryFn: ({ signal }) =>
      api<RechnungView>(`${base(mandantId)}/vorschau${mitDatum(datum)}`, {
        body: eingabe,
        signal,
      }),
    staleTime: 10_000,
    retry: false,
  })

export const naechsteNummerQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: rechnungenKeys.naechsteNummer(mandantId, jahr),
    queryFn: ({ signal }) =>
      api<NummerVorschau>(`${base(mandantId)}/naechste-nummer?jahr=${jahr}`, {
        signal,
      }),
  })

/** 422 for a year without rule set: there is no limit for it yet. */
export const kleinunternehmerQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: rechnungenKeys.kleinunternehmer(mandantId, jahr),
    queryFn: ({ signal }) => api<KleinunternehmerStand>(`${base(mandantId)}/kleinunternehmer?jahr=${jahr}`, { signal }),
  })

export const rechnungseinstellungenQuery = (mandantId: string) =>
  queryOptions({
    queryKey: rechnungenKeys.einstellungen(mandantId),
    queryFn: ({ signal }) => api<Rechnungseinstellungen>(`/mandanten/${mandantId}/stammdaten/rechnungen`, { signal }),
  })

/** The address of the invoice's PDF, to show it in the page or (`download`) to save it. */
export function rechnungPdfUrl(mandantId: string, id: string, options: { download?: boolean } = {}): string {
  return `/api${base(mandantId)}/${id}/pdf${options.download ? '?download=true' : ''}`
}

/**
 * The address of a saved draft as the PDF it would become if issued, marked „Vorschau“; stores nothing. `datum`: issued
 * on that day (default: the draft's own date, else today). `version` only makes the address change after each save, so
 * that a frame or tab never shows an earlier state.
 */
export function rechnungVorschauPdfUrl(mandantId: string, id: string, options: { datum?: string | null; version?: number } = {}): string {
  const suche = new URLSearchParams()
  if (options.datum) suche.set('datum', options.datum)
  if (options.version !== undefined) suche.set('version', String(options.version))
  const text = suche.toString()
  return `/api${base(mandantId)}/${id}/vorschau-pdf${text ? `?${text}` : ''}`
}

/**
 * Asks for the preview PDF once, before it is shown in a frame: a frame cannot tell a refusal (400 with what is
 * missing, 404 once it is no draft) from a PDF. Resolves when the PDF is there; throws the server's ApiError otherwise.
 */
export const rechnungVorschauPdfQuery = (mandantId: string, id: string, options: { datum?: string | null; version?: number } = {}) =>
  queryOptions({
    queryKey: [...rechnungenKeys.all(mandantId), 'vorschau-pdf', id, options.datum ?? null, options.version ?? null] as const,
    queryFn: async ({ signal }) => {
      const url = rechnungVorschauPdfUrl(mandantId, id, options)
      let response: Response
      try {
        response = await fetch(url, { headers: { Accept: 'application/pdf' }, credentials: 'same-origin', signal })
      } catch (error) {
        if (error instanceof DOMException && error.name === 'AbortError') throw error
        throw new ApiError(0, 'Die Anwendung ist nicht erreichbar. Bitte die Verbindung prüfen.')
      }
      if (!response.ok) throw await apiErrorFrom(response, url.slice('/api'.length))
      // Only the answer counts here; the frame and the tab load the PDF themselves.
      await response.body?.cancel()
      return true
    },
    staleTime: 0,
    gcTime: 0,
    retry: false,
  })

/**
 * Everything an invoice touches reloads after a change: the invoices, the cases on them, and – once
 * it is issued – the books (Buchungen, Belege, Einnahmen-Ausgaben-Rechnung, UVA). „Was ist zu tun?“
 * reloads by itself after every change (queries.ts).
 */
export async function nachAenderung(queryClient: QueryClient, mandantId: string, buecher = true) {
  const keys: (readonly unknown[])[] = [rechnungenKeys.all(mandantId), vermittlungsfaelleKeys.all(mandantId)]
  if (buecher) keys.push(buchungenKeys.all(mandantId), belegeKeys.all(mandantId), einnahmenAusgabenKeys.all(mandantId), uvaKeys.all(mandantId))
  await Promise.all(keys.map((queryKey) => queryClient.invalidateQueries({ queryKey })))
}

function useRechnungMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>, buecher = true) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () => nachAenderung(queryClient, mandantId, buecher),
  })
}

/** A draft is not in the books yet; only invoices and cases reload. */
export function useSaveEntwurf(mandantId: string) {
  return useRechnungMutation(
    mandantId,
    ({ id, eingabe }: { id?: string; eingabe: RechnungEingabe }) =>
      id
        ? api<RechnungView>(`${base(mandantId)}/${id}`, {
            method: 'PUT',
            body: eingabe,
          })
        : api<RechnungView>(base(mandantId), { body: eingabe }),
    false,
  )
}

export function useDeleteEntwurf(mandantId: string) {
  return useRechnungMutation(
    mandantId,
    ({ id, version }: { id: string; version: number }) =>
      api<RechnungView>(`${base(mandantId)}/${id}?version=${version}`, {
        method: 'DELETE',
      }),
    false,
  )
}

/** Number, Buchung and PDF in one step. */
export function useAusstellen(mandantId: string) {
  return useRechnungMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: AusstellenEingabe }) =>
    api<RechnungView>(`${base(mandantId)}/${id}/ausstellen`, {
      body: eingabe,
    }),
  )
}

export function useZahlung(mandantId: string) {
  return useRechnungMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: ZahlungEingabe }) =>
    api<RechnungView>(`${base(mandantId)}/${id}/zahlung`, {
      method: 'PUT',
      body: eingabe,
    }),
  )
}

export function useZahlungZuruecknehmen(mandantId: string) {
  return useRechnungMutation(mandantId, ({ id, version }: { id: string; version: number }) =>
    api<RechnungView>(`${base(mandantId)}/${id}/zahlung?version=${version}`, {
      method: 'DELETE',
    }),
  )
}

export function useStorno(mandantId: string) {
  return useRechnungMutation(mandantId, ({ id, eingabe }: { id: string; eingabe: StornoEingabe }) =>
    api<StornoErgebnis>(`${base(mandantId)}/${id}/storno`, { body: eingabe }),
  )
}

export function useUebernehmen(mandantId: string) {
  return useRechnungMutation(mandantId, (eingabe: UebernahmeEingabe) => api<RechnungView>(`${base(mandantId)}/uebernahme`, { body: eingabe }))
}

/**
 * Takes a mistaken take-over back: its own Buchung goes with it, an adopted Buchung stays, its PDF waits in the
 * Belegprüfung again. Refused (409) once an invoice was issued after it or its Buchung is reported.
 */
export function useUebernahmeZuruecknehmen(mandantId: string) {
  return useRechnungMutation(mandantId, ({ id, version }: { id: string; version: number }) =>
    api<RechnungView>(`${base(mandantId)}/${id}/uebernahme?version=${version}`, { method: 'DELETE' }),
  )
}

/** Writes the reminder as a PDF and saves it; the day is noted on the invoices, so they reload. */
export function useZahlungserinnerung(mandantId: string) {
  return useRechnungMutation(
    mandantId,
    ({ geschaeftspartnerId, rechnungIds }: { geschaeftspartnerId: string; rechnungIds: string[] }) =>
      dateiHolen(`${base(mandantId)}/zahlungserinnerung`, {
        geschaeftspartnerId,
        rechnungIds,
      }),
    false,
  )
}

/** Changes the fields named; the others keep their values. The number preview depends on it. */
export function useSaveRechnungseinstellungen(mandantId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (aenderung: Partial<Rechnungseinstellungen>) =>
      api<{ id: string; data: Rechnungseinstellungen }>(`/mandanten/${mandantId}/stammdaten/rechnungen`, { method: 'PUT', body: aenderung }),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({
          queryKey: rechnungenKeys.einstellungen(mandantId),
        }),
        queryClient.invalidateQueries({
          queryKey: rechnungenKeys.all(mandantId),
        }),
      ]),
  })
}

/** POSTs and hands the file of the answer to the browser to save, under the name the server gave. */
async function dateiHolen(path: string, body: unknown): Promise<string> {
  let response: Response
  try {
    response = await fetch(`/api${path}`, {
      method: 'POST',
      headers: {
        Accept: '*/*',
        'Content-Type': 'application/json',
        'X-HB-Client': 'web',
      },
      body: JSON.stringify(body),
      credentials: 'same-origin',
    })
  } catch {
    throw new ApiError(0, 'Die Anwendung ist nicht erreichbar. Bitte die Verbindung prüfen.')
  }

  if (!response.ok) {
    if (response.status === 401) window.dispatchEvent(new Event(sessionEndedEvent))
    let problem: {
      title?: string
      detail?: string
      errors?: Record<string, string[]>
    } = {}
    try {
      problem = (await response.json()) as typeof problem
    } catch {
      // No JSON: the general sentence below.
    }
    const feld = problem.errors ? Object.values(problem.errors)[0]?.[0] : undefined
    throw new ApiError(
      response.status,
      problem.detail ?? feld ?? problem.title ?? `Unerwarteter Fehler (Status ${response.status}).`,
      problem.errors,
      problem.title,
    )
  }

  const name = dateiname(response.headers.get('Content-Disposition')) ?? 'Zahlungserinnerung.pdf'
  const url = URL.createObjectURL(await response.blob())
  const link = document.createElement('a')
  link.href = url
  link.download = name
  link.rel = 'noopener'
  document.body.append(link)
  link.click()
  link.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000)
  return name
}
