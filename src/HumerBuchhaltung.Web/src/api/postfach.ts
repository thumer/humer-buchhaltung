import { queryOptions, useMutation, useQueryClient, type Query } from '@tanstack/react-query'
import { belegeKeys, type Beleg } from './belege.ts'
import { api, ApiError } from './client.ts'
import { vorschlaegeKeys } from './vorschlaege.ts'

// The Postfachimport (docs/POSTFACH.md). The administration connects mailboxes and says which folder belongs to which
// Mandant; the Belege page of a Mandant shows what was fetched and what was not taken over. Every sentence about a state
// or an outcome (`standText`, `hinweis`, `text`) comes from the server; the pages only show it.

/** The two services the application reads mailboxes from. */
export type PostfachAnbieter = 'Microsoft' | 'Google'

/** Whether the application can read a connected mailbox right now. */
export type PostfachStand = 'Verbunden' | 'Gestoert' | 'Getrennt'

/** What became of one attachment of a fetched mail. */
export type PostfachAnhangErgebnis = 'Uebernommen' | 'SchonVorhanden' | 'KeinBeleg' | 'NichtUnterstuetzt' | 'ZuGross' | 'ZuViele' | 'NichtLesbar' | 'Verschoben'

// --- Administration ---------------------------------------------------------------------------------

/** A provider and whether it can be connected (its client is set up). */
export interface PostfachAnbieterView {
  anbieter: PostfachAnbieter
  name: string
  eingerichtet: boolean
}

/** A connected mailbox. `standText` and `hinweis` are sentences for the page; `ordner` counts the folders assigned from it. */
export interface PostfachVerbindungView {
  id: string
  anbieter: PostfachAnbieter
  anbieterName: string
  konto: string
  stand: PostfachStand
  standText: string
  hinweis: string | null
  verbundenAm: string
  getrenntAm: string | null
  letzterErfolgAm: string | null
  ordner: number
}

/** A folder assigned to a Mandant. `abholenAb` is an ISO day; `hinweis` a sentence when it could not be read last time. */
export interface PostfachOrdnerView {
  id: string
  verbindungId: string
  konto: string
  pfad: string
  abholenAb: string
  letzterAbrufAm: string | null
  hinweis: string | null
}

/** A Mandant with the folders its mails are fetched from; every Mandant is listed, also one without a folder. */
export interface PostfachMandantView {
  mandantId: string
  name: string
  ordner: PostfachOrdnerView[]
}

/**
 * The page „Postfach“ of the administration. `verfuegbar`: the Postfachimport is set up at all (otherwise `hinweis` says
 * what is missing); `gestoert`: a connection with folders has to be connected again; `abholenAlleMinuten`: how often the
 * background run fetches, 0 when it does not.
 */
export interface PostfachVerwaltungView {
  verfuegbar: boolean
  hinweis: string | null
  abholenAlleMinuten: number
  gestoert: boolean
  anbieter: PostfachAnbieterView[]
  verbindungen: PostfachVerbindungView[]
  mandanten: PostfachMandantView[]
  /** Folders shared by several Mandanten, where the language model says for each attachment whether and for whom it is a Beleg. */
  sammelordner: PostfachSammelordnerView[]
  /** Whether a shared folder can be set up at all; otherwise `sammelordnerHinweis` says why. */
  sammelordnerMoeglich: boolean
  sammelordnerHinweis: string | null
}

/** A Mandant by id and name, as lists of the Postfachimport name it. */
export interface PostfachMandantKurz {
  mandantId: string
  name: string
}

/**
 * A folder shared by several Mandanten. `mandanten` in their order (the first one bears the cost of the language model);
 * `wartend`: attachments waiting in the list „Zuordnen“; `letzterAbrufAm`: when it was looked at last.
 */
export interface PostfachSammelordnerView {
  id: string
  verbindungId: string
  konto: string
  pfad: string
  /** Not in the contract yet; used when the server sends it to find the folder when changing it. */
  ordnerKennung?: string
  abholenAb: string
  letzterAbrufAm: string | null
  hinweis: string | null
  mandanten: PostfachMandantKurz[]
  wartend: number
}

/** A folder of a mailbox to choose from, and the Mandant that has it already; `gemeinsam`: it is a shared folder. */
export interface PostfachOrdnerWahl {
  kennung: string
  pfad: string
  mandantId: string | null
  mandantName: string | null
  gemeinsam: boolean
}

/** Sets a shared folder up, or changes it: `mandantIds` in their order, the first bears the cost of the language model. */
export interface PostfachSammelordnerEinrichten {
  verbindungId: string
  ordnerKennung: string
  abholenAb: string
  mandantIds: string[]
}

/** Which folder a Mandant gets, and from which ISO day on its mails are fetched. */
export interface PostfachOrdnerZuordnen {
  verbindungId: string
  ordnerKennung: string
  abholenAb: string
}

const admin = '/admin/postfach'

export const postfachVerwaltungKeys = {
  /** Everything of the administration; invalidated after every change there. */
  all: ['admin', 'postfach'] as const,
  ordnerWahl: (verbindungId: string) => ['admin', 'postfach', 'ordner-wahl', verbindungId] as const,
}

export const postfachVerwaltungQuery = queryOptions({
  queryKey: postfachVerwaltungKeys.all,
  queryFn: ({ signal }) => api<PostfachVerwaltungView>(admin, { signal }),
})

/** The folders of a mailbox; read from the provider each time the dialog asks. */
export const postfachOrdnerWahlQuery = (verbindungId: string) =>
  queryOptions({
    queryKey: postfachVerwaltungKeys.ordnerWahl(verbindungId),
    queryFn: ({ signal }) => api<PostfachOrdnerWahl[]>(`${admin}/verbindungen/${verbindungId}/ordner`, { signal }),
    staleTime: 0,
  })

/** Starts connecting a mailbox: the address at the provider (in demo mode the return page itself). */
export const postfachVerbindenBeginnen = (anbieter: PostfachAnbieter) => api<{ adresse: string }>(`${admin}/verbindungen`, { body: { anbieter } })

/** Completes it with what the provider sent back to the return page. */
export const postfachVerbindenAbschliessen = (state: string, code: string) =>
  api<PostfachVerbindungView>(`${admin}/verbindungen/abschluss`, { body: { state, code } })

/** After a change in the administration: the page reloads, and so does „Aus dem Postfach“ of every Mandant cached here. */
function useVerwaltungsAenderung<TInput, TResult>(change: (input: TInput) => Promise<TResult>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: postfachVerwaltungKeys.all })
      void client.invalidateQueries({ predicate: istPostfachEinesMandanten })
    },
  })
}

export const useTrennePostfach = () =>
  useVerwaltungsAenderung((verbindungId: string) => api<PostfachVerbindungView>(`${admin}/verbindungen/${verbindungId}`, { method: 'DELETE' }))

export const useOrdnerZuordnen = (mandantId: string) =>
  useVerwaltungsAenderung((eingabe: PostfachOrdnerZuordnen) => api<PostfachOrdnerView>(`${admin}/mandanten/${mandantId}/ordner`, { method: 'PUT', body: eingabe }))

export const useOrdnerLoesen = (mandantId: string) =>
  useVerwaltungsAenderung((ordnerId: string) => api<PostfachOrdnerView>(`${admin}/mandanten/${mandantId}/ordner/${ordnerId}`, { method: 'DELETE' }))

export const useSammelordnerEinrichten = () =>
  useVerwaltungsAenderung((eingabe: PostfachSammelordnerEinrichten) => api<PostfachSammelordnerView>(`${admin}/sammelordner`, { method: 'PUT', body: eingabe }))

export const useSammelordnerLoesen = () =>
  useVerwaltungsAenderung((sammelordnerId: string) => api<PostfachSammelordnerView>(`${admin}/sammelordner/${sammelordnerId}`, { method: 'DELETE' }))

/** Starts the sign-in at the provider and sends the browser there. Only an address of the web is followed. */
export async function zumAnbieter(anbieter: PostfachAnbieter): Promise<void> {
  const { adresse } = await postfachVerbindenBeginnen(anbieter)
  // The provider's page (https), or in demo mode the return page of this application.
  const ziel = URL.canParse(adresse, window.location.origin) ? new URL(adresse, window.location.origin) : null
  if (!ziel || (ziel.protocol !== 'https:' && ziel.origin !== window.location.origin)) {
    throw new ApiError(0, 'Die Anmeldung beim Anbieter ließ sich nicht starten. Bitte später noch einmal versuchen.')
  }
  window.location.assign(ziel.href)
}

// --- Mandant ----------------------------------------------------------------------------------------

/** A folder the mails of the Mandant are fetched from. `hinweis`: a sentence when it cannot be read. */
export interface PostfachOrdnerStand {
  id: string
  konto: string
  pfad: string
  abholenAb: string
  letzterAbrufAm: string | null
  hinweis: string | null
  /** A folder shared with other Mandanten. */
  gemeinsam: boolean
}

/**
 * An attachment from a shared folder whose Mandant is not certain: it waits until a person chooses the Mandant or says it
 * is no Beleg. `text` is the server's sentence; `vorschlagMandantId` the Mandant the language model leans to, if any;
 * `mandanten` the Mandanten of the folder, to choose from.
 */
export interface PostfachZuordnungView {
  id: string
  empfangenAm: string
  absender: string | null
  betreff: string | null
  dateiname: string | null
  groesse: number
  text: string
  vorschlagMandantId: string | null
  mandanten: PostfachMandantKurz[]
}

/**
 * One attachment of a fetched mail. `text` is the server's sentence for it („Als Beleg übernommen.“); `belegId` only while
 * that Beleg exists; `kannUebernommenWerden`: a person can take it over anyway.
 */
export interface PostfachAnhangView {
  id: string
  nr: number
  dateiname: string | null
  groesse: number
  ergebnis: PostfachAnhangErgebnis
  text: string
  belegId: string | null
  kannUebernommenWerden: boolean
}

/** A fetched mail. `hinweis`: a sentence about the mail as a whole; `zuKlaeren`: something of it was not taken over. */
export interface PostfachNachrichtView {
  id: string
  empfangenAm: string
  absender: string | null
  betreff: string | null
  abgeholtAm: string
  erledigt: boolean
  zuKlaeren: boolean
  hinweis: string | null
  anhaenge: PostfachAnhangView[]
}

/**
 * „Aus dem Postfach“ of a Mandant. `eingerichtet`: a folder is assigned (without one the section is not shown);
 * `zuKlaeren` the oldest first, `zuletztAbgeholt` the newest first; `hinweis` a sentence when something needs attention.
 */
export interface PostfachUebersicht {
  eingerichtet: boolean
  ordner: PostfachOrdnerStand[]
  zuKlaeren: PostfachNachrichtView[]
  zuletztAbgeholt: PostfachNachrichtView[]
  erkennungAusstehend: number
  hinweis: string | null
  /** The list „Zuordnen“, only for a person who works in every Mandant of the shared folder. */
  zuordnen: PostfachZuordnungView[]
  /** How many wait there that this person may not see. */
  zuordnenVerborgen: number
}

/** What one fetch did, with the sentence for the page („2 Belege aus 3 E-Mails übernommen.“). */
export interface PostfachAbholErgebnis {
  nachrichten: number
  belege: number
  nichtUebernommen: number
  weitere: boolean
  text: string
  hinweis: string | null
  /** Attachments of a shared folder that wait in „Zuordnen“ now; `text` mentions them. */
  zuzuordnen: number
}

/** The Beleg as it lies in the other Mandant now. */
export interface PostfachVerschoben {
  zielMandantId: string
  belegId: string
}

const base = (mandantId: string) => `/mandanten/${mandantId}/postfach`

export const postfachKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'postfach'] as const,
}

/** Whether a cached query is „Aus dem Postfach“ of some Mandant. */
function istPostfachEinesMandanten(query: Query): boolean {
  return query.queryKey[0] === 'mandanten' && query.queryKey[2] === 'postfach'
}

/** Whether a cached query is about the Belege of some Mandant. */
function sindBelegeEinesMandanten(query: Query): boolean {
  return query.queryKey[0] === 'mandanten' && query.queryKey[2] === 'belege'
}

/** Where the browser opens the file of an attachment waiting in „Zuordnen“, for a look; served like the file of a Beleg. */
export function zuordnungDateiUrl(mandantId: string, zuordnungId: string): string {
  return `/api${base(mandantId)}/zuordnungen/${zuordnungId}/datei`
}

export const postfachUebersichtQuery = (mandantId: string) =>
  queryOptions({
    queryKey: postfachKeys.all(mandantId),
    queryFn: ({ signal }) => api<PostfachUebersicht>(base(mandantId), { signal }),
  })

/**
 * After something new may have arrived: the overview, the Belege, and – since the recognition reads fetched Belege by
 * itself and hands in Vorschläge – the Eingang and what the recognition knows.
 */
function neuAngekommen(client: ReturnType<typeof useQueryClient>, mandantId: string) {
  // A shared folder lays Belege into other Mandanten of the person too, and its list „Zuordnen“ is theirs as well.
  void client.invalidateQueries({ predicate: istPostfachEinesMandanten })
  void client.invalidateQueries({ predicate: sindBelegeEinesMandanten })
  void client.invalidateQueries({ queryKey: vorschlaegeKeys.all(mandantId) })
  void client.invalidateQueries({ queryKey: ['mandanten', mandantId, 'belegerkennung'] })
}

/** „Jetzt abholen“. */
export function usePostfachAbholen(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => api<PostfachAbholErgebnis>(`${base(mandantId)}/abholen`, { method: 'POST' }),
    onSuccess: () => neuAngekommen(client, mandantId),
  })
}

/** Ticks a mail off: what was not taken over needs no further look. */
export function usePostfachErledigt(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (nachrichtId: string) => api<PostfachNachrichtView>(`${base(mandantId)}/nachrichten/${nachrichtId}/erledigt`, { method: 'POST' }),
    onSuccess: () => void client.invalidateQueries({ queryKey: postfachKeys.all(mandantId) }),
  })
}

/** „Doch übernehmen“: fetches the attachment again and stores it as a Beleg. */
export function usePostfachUebernehmen(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (anhangId: string) => api<Beleg>(`${base(mandantId)}/anhaenge/${anhangId}/uebernehmen`, { method: 'POST' }),
    onSuccess: (beleg) => {
      client.setQueryData(belegeKeys.detail(mandantId, beleg.id), beleg)
      neuAngekommen(client, mandantId)
    },
  })
}

/**
 * Moves a Beleg from the mailbox to another Mandant of the same person. Refused like deleting a Beleg; when the
 * recognition made a Vorschlag of it, the first answer asks (409 with `vorschlag`), and `mitVorschlag` rejects it along.
 */
export function usePostfachBelegVerschieben(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ belegId, ...eingabe }: { belegId: string; zielMandantId: string; version: number; mitVorschlag: boolean }) =>
      api<PostfachVerschoben>(`${base(mandantId)}/belege/${belegId}/verschieben`, { body: eingabe }),
    onSuccess: (verschoben, { belegId }) => {
      // Here the Beleg is gone, as after deleting it; there it waits in the Belegprüfung.
      client.removeQueries({ queryKey: belegeKeys.detail(mandantId, belegId) })
      client.removeQueries({ queryKey: ['mandanten', mandantId, 'belegerkennung', 'ergebnis', belegId] })
      void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
      void client.invalidateQueries({ queryKey: vorschlaegeKeys.all(mandantId) })
      void client.invalidateQueries({ queryKey: postfachKeys.all(mandantId) })
      void client.invalidateQueries({ queryKey: belegeKeys.all(verschoben.zielMandantId) })
      void client.invalidateQueries({ queryKey: postfachKeys.all(verschoben.zielMandantId) })
    },
  })
}

/** Where an attachment from „Zuordnen“ went: the Beleg as it lies in the chosen Mandant now. */
export interface PostfachZugeordnet {
  mandantId: string
  belegId: string
}

/**
 * Chooses the Mandant of an attachment waiting in „Zuordnen“: it becomes a Beleg there. The list is shared by every
 * Mandant of the folder, so the overview of each reloads, and so do the Belege of this one and the chosen one.
 */
export function usePostfachZuordnen(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ zuordnungId, zielMandantId }: { zuordnungId: string; zielMandantId: string }) =>
      api<PostfachZugeordnet>(`${base(mandantId)}/zuordnungen/${zuordnungId}/zuordnen`, { body: { mandantId: zielMandantId } }),
    onSuccess: (zugeordnet) => {
      void client.invalidateQueries({ predicate: istPostfachEinesMandanten })
      void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
      void client.invalidateQueries({ queryKey: belegeKeys.all(zugeordnet.mandantId) })
    },
  })
}

/** „Kein Beleg“ for an attachment waiting in „Zuordnen“: it is not stored and leaves the list of every Mandant of the folder. */
export function usePostfachZuordnungVerwerfen(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (zuordnungId: string) => api(`${base(mandantId)}/zuordnungen/${zuordnungId}/verwerfen`, { method: 'POST' }),
    onSuccess: () => void client.invalidateQueries({ predicate: istPostfachEinesMandanten }),
  })
}

/** „Passt hier“: the hint that the Beleg may belong to another Mandant needs no further look. */
export function usePostfachHinweisErledigt(mandantId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (belegId: string) => api<Beleg>(`${base(mandantId)}/belege/${belegId}/hinweis-erledigt`, { method: 'POST' }),
    onSuccess: (beleg) => {
      client.setQueryData(belegeKeys.detail(mandantId, beleg.id), beleg)
      // The lists carry the hint too; the action stays busy until they have read it anew, so it does not linger there.
      return client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
    },
  })
}
