import { ApiError } from '../api/client.ts'
import { formatDate } from '../ui/format.ts'
import {
  afaPlan,
  belegeZuPruefen,
  belegStatus,
  bestehendeBuchung,
  buchungenImJahr,
  fristen,
  meldezeitraumIdVon,
  offenePunkte,
  pruefeEingabe,
  stichtag,
  stornoEingabe,
  stornoZu,
  uvaAuswertung,
  verweisAuf,
} from './calc.ts'
import { ausgangsdaten, type Ausgangsdaten } from './fixtures.ts'
import { heute } from './heute.ts'
import type {
  Beleg,
  BelegDatei,
  Buchung,
  BuchungEingabe,
  Eingangsvorgang,
  EingangRueckgaengig,
  Frist,
  Meldezeitraum,
  OffenePunkte,
  PrototypStammdaten,
  Rueckgaengig,
  UvaAuswertung,
  Vorlage,
  WirtschaftsgutMitPlan,
} from './model.ts'

// An in-memory stand-in for the API of stage 1, for one browser session: a reload starts over.
// Every function looks like an API call (asynchronous, a short delay, a copy of the data, German
// errors as ApiError with a status), so that pages handle loading and errors as they will later.
// Each Mandant gets its own copy of the fictitious data, as the server keeps Mandanten apart.

const bestaende = new Map<string, Ausgangsdaten>()

/** Counts the starts over with the fictitious data; see getDatenstand. */
let generation = 0

function bestand(mandantId: string): Ausgangsdaten {
  let daten = bestaende.get(mandantId)
  if (!daten) {
    daten = ausgangsdaten()
    bestaende.set(mandantId, daten)
  }
  return daten
}

/** Long enough that loading states show, short enough not to annoy during a walk-through. */
const verzoegerung = { lesen: 250, schreiben: 400 }

async function antwort<T>(value: T, ms = verzoegerung.lesen): Promise<T> {
  await new Promise((resolve) => setTimeout(resolve, ms))
  // A copy, as from the network: nobody can change the store through what was handed out.
  return structuredClone(value)
}

/** Runs a change after the delay, so that a refused change fails as late as a real request would. */
async function aendern<T>(change: () => T): Promise<T> {
  await new Promise((resolve) => setTimeout(resolve, verzoegerung.schreiben))
  return structuredClone(change())
}

let laufendeNummer = 0
function neueId(prefix: string): string {
  laufendeNummer += 1
  return `${prefix}-n${laufendeNummer}`
}

function nichtGefunden(was: string): never {
  throw new ApiError(404, `${was} wurde nicht gefunden.`)
}

function konflikt(message: string): never {
  throw new ApiError(409, message)
}

/**
 * A refusal to confirm Vorgänge in the Eingang. It names the Vorgänge it is about and, for a
 * duplicate, the Buchung that exists already, as the API will in its problem details; so a page
 * needs to read nothing out of the message.
 */
export class EingangFehler extends ApiError {
  readonly vorgangIds: readonly string[]
  readonly buchungId: string | undefined

  constructor(error: ApiError, vorgangIds: readonly string[], buchungId?: string, message = error.message) {
    super(error.status, message, Object.fromEntries(Object.entries(error.fieldErrors).map(([key, messages]) => [key, [...messages]])))
    this.name = 'EingangFehler'
    this.vorgangIds = vorgangIds
    this.buchungId = buchungId
  }
}

// --- Reading ------------------------------------------------------------------------------------

/**
 * Which start with the fictitious data the store holds: it changes whenever „Daten zurücksetzen“
 * starts over, so that pages can drop what they keep about the data (drafts, ticks, selections).
 */
export function getDatenstand(): Promise<number> {
  return antwort(generation, 0)
}

export function getStammdaten(mandantId: string): Promise<PrototypStammdaten> {
  return antwort(bestand(mandantId).stammdaten)
}

/** A Buchung as the API hands it out: with its Storno or original named, also across years. */
function mitVerweisen(daten: Ausgangsdaten, buchung: Buchung): Buchung {
  const storno = stornoZu(buchung, daten.buchungen)
  const original = buchung.stornoVonId ? daten.buchungen.find((entry) => entry.id === buchung.stornoVonId) : undefined
  return { ...buchung, storniertDurch: storno ? verweisAuf(storno) : undefined, original: original ? verweisAuf(original) : undefined }
}

/** The Buchungen of a year in date order, as the list shows them. */
export function listBuchungen(mandantId: string, jahr: number): Promise<Buchung[]> {
  const daten = bestand(mandantId)
  const sorted = buchungenImJahr(daten.buchungen, jahr).sort(
    (a, b) => stichtag(a).localeCompare(stichtag(b)) || a.belegnummer.localeCompare(b.belegnummer),
  )
  return antwort(sorted.map((buchung) => mitVerweisen(daten, buchung)))
}

export function getBuchung(mandantId: string, buchungId: string): Promise<Buchung> {
  const daten = bestand(mandantId)
  return antwort(mitVerweisen(daten, findeBuchung(daten, buchungId)))
}

/** An open Vorgang as the API hands it out: with the Buchung it duplicates, if there is one. */
function mitDublette(daten: Ausgangsdaten, vorgang: Eingangsvorgang): Eingangsvorgang {
  const vorhanden = vorgang.status === 'Offen' ? bestehendeBuchung(vorgang.vorschlag, daten.buchungen) : undefined
  return { ...vorgang, dublette: vorhanden ? verweisAuf(vorhanden) : undefined }
}

/** Every Eingangsvorgang, newest first; the open ones are calc.offeneVorgaenge of this list. */
export function listEingang(mandantId: string): Promise<Eingangsvorgang[]> {
  const daten = bestand(mandantId)
  return antwort([...daten.eingang].sort((a, b) => b.eingegangenAm.localeCompare(a.eingegangenAm)).map((vorgang) => mitDublette(daten, vorgang)))
}

export function listBelege(mandantId: string): Promise<Beleg[]> {
  return antwort(bestand(mandantId).belege)
}

/** The Belege waiting for the Belegprüfung, oldest first. */
export function listBelegeZuPruefen(mandantId: string): Promise<Beleg[]> {
  const daten = bestand(mandantId)
  return antwort(belegeZuPruefen(daten.belege, daten.eingang))
}

export function getBeleg(mandantId: string, belegId: string): Promise<Beleg> {
  return antwort(bestand(mandantId).belege.find((beleg) => beleg.id === belegId) ?? nichtGefunden('Der Beleg'))
}

export function listWirtschaftsgueter(mandantId: string): Promise<WirtschaftsgutMitPlan[]> {
  return antwort(bestand(mandantId).wirtschaftsgueter.map((wirtschaftsgut) => ({ ...wirtschaftsgut, plan: afaPlan(wirtschaftsgut) })))
}

export function listMeldezeitraeume(mandantId: string, jahr: number): Promise<Meldezeitraum[]> {
  return antwort(bestand(mandantId).meldezeitraeume.filter((zeitraum) => zeitraum.jahr === jahr))
}

export function getUva(mandantId: string, meldezeitraumId: string): Promise<UvaAuswertung> {
  const daten = bestand(mandantId)
  const zeitraum = daten.meldezeitraeume.find((entry) => entry.id === meldezeitraumId) ?? nichtGefunden('Der Meldezeitraum')
  return antwort(uvaAuswertung(zeitraum, daten.buchungen, daten.stammdaten.partner))
}

export function listVorlagen(mandantId: string): Promise<Vorlage[]> {
  return antwort(bestand(mandantId).vorlagen)
}

export function listFristen(mandantId: string): Promise<Frist[]> {
  const daten = bestand(mandantId)
  return antwort(fristen(daten.meldezeitraeume, daten.weitereFristen))
}

export function getOffenePunkte(mandantId: string, jahr: number): Promise<OffenePunkte> {
  return antwort(offenePunkte(bestand(mandantId), jahr, heute))
}

// --- Rules every change obeys -------------------------------------------------------------------

function findeBuchung(daten: Ausgangsdaten, buchungId: string): Buchung {
  return daten.buchungen.find((buchung) => buchung.id === buchungId) ?? nichtGefunden('Die Buchung')
}

function findeBeleg(daten: Ausgangsdaten, belegId: string): Beleg {
  return daten.belege.find((beleg) => beleg.id === belegId) ?? nichtGefunden('Der Beleg')
}

/** Refuses input with field errors, the way the API answers with a validation problem. */
function pruefe(daten: Ausgangsdaten, eingabe: BuchungEingabe): void {
  const errors = pruefeEingabe(eingabe, daten.stammdaten.partner, daten.stammdaten.kategorien)
  if (Object.keys(errors).length > 0) throw new ApiError(400, 'Bitte die markierten Angaben prüfen.', errors)
}

/** Nothing may land in a reported period: corrections are Buchungen of their own in the open period. */
function pruefeOffenenZeitraum(daten: Ausgangsdaten, eingabe: Pick<Buchung, 'leistungsdatum' | 'belegdatum'>): void {
  const zeitraum = daten.meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(eingabe)))
  if (zeitraum?.status === 'Gemeldet') {
    konflikt(
      `Das ${zeitraum.bezeichnung} ist bereits gemeldet. Was diesen Zeitraum betrifft, wird als eigene Buchung im laufenden Zeitraum erfasst, etwa als Storno mit neuer Buchung.`,
    )
  }
}

function pruefeAenderbar(daten: Ausgangsdaten, buchung: Buchung): void {
  if (buchung.status === 'Gemeldet' || buchung.status === 'Festgeschrieben') {
    const zeitraum = daten.meldezeitraeume.find((entry) => entry.id === meldezeitraumIdVon(stichtag(buchung)))
    konflikt(
      `Diese Buchung ist mit der UVA für das ${zeitraum?.bezeichnung ?? 'Quartal'} gemeldet und lässt sich nicht mehr ändern. Für eine Korrektur die Buchung stornieren und neu erfassen.`,
    )
  }
}

/** A Buchung created moments ago can be taken back, unless it is reported or cancelled meanwhile. */
function pruefeZuruecknehmbar(daten: Ausgangsdaten, buchung: Buchung): void {
  pruefeAenderbar(daten, buchung)
  if (stornoZu(buchung, daten.buchungen)) konflikt('Die Buchung wurde inzwischen storniert; das lässt sich nicht mehr rückgängig machen.')
}

/** The same document must not be booked twice: refuses when `vorhanden` books it already. */
function pruefeKeineDublette(daten: Ausgangsdaten, eingabe: BuchungEingabe, vorhanden: Buchung | undefined): void {
  if (!vorhanden) return
  const partner = daten.stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)?.name ?? 'diesem Partner'
  konflikt(
    `Die Belegnummer ${vorhanden.belegnummer} von ${partner} ist schon gebucht (Buchung vom ${formatDate(stichtag(vorhanden))}). Derselbe Beleg wird nicht noch einmal gebucht.`,
  )
}

function mitPositionsIds(id: string, eingabe: BuchungEingabe): Buchung['positionen'] {
  return eingabe.positionen.map((position, index) => ({ ...position, id: `${id}-${index + 1}` }))
}

function neueBuchung(daten: Ausgangsdaten, eingabe: BuchungEingabe): Buchung {
  const id = neueId('b')
  const buchung: Buchung = { ...eingabe, id, status: 'Geprueft', positionen: mitPositionsIds(id, eingabe) }
  daten.buchungen.push(buchung)
  return buchung
}

/** A Beleg can belong to one Buchung only, and not while a Vorgang in the Eingang carries it. */
function freierBeleg(daten: Ausgangsdaten, belegId: string): Beleg {
  const beleg = findeBeleg(daten, belegId)
  if (belegStatus(beleg, daten.eingang) !== 'ZuPruefen') konflikt('Dieser Beleg gehört schon zu einem Vorgang oder einer Buchung.')
  return beleg
}

function verknuepfe(daten: Ausgangsdaten, belegId: string | undefined, buchungId: string | undefined): void {
  const beleg = daten.belege.find((entry) => entry.id === belegId)
  if (beleg) beleg.buchungId = buchungId
}

/** A Beleg from a file taken or chosen in the browser, not yet recognised: a person fills in the fields. */
function belegAusDatei(daten: Ausgangsdaten, datei: BelegDatei, quelle: 'Foto' | 'Upload'): Beleg {
  const beleg: Beleg = {
    id: neueId('bl'),
    art: datei.medientyp.startsWith('image/') ? 'Foto' : 'Rechnung',
    quelle,
    eingegangenAm: heute,
    aussteller: { name: 'Noch nicht erkannt', zeilen: [] },
    empfaenger: { name: '', zeilen: [] },
    nummer: '',
    datum: heute,
    zeilen: [],
    summen: [],
    datei,
    erkannteFelder: [],
  }
  daten.belege.push(beleg)
  return beleg
}

// --- Buchungen ----------------------------------------------------------------------------------

/**
 * Creates a Buchung typed in by a person; with `belegId` the Beleg is linked to it, with `datei`
 * a file chosen in the form becomes its Beleg. Nothing is stored when the input is refused.
 */
export function createBuchung(mandantId: string, eingabe: BuchungEingabe, datei?: BelegDatei): Promise<Buchung> {
  return aendern(() => {
    const daten = bestand(mandantId)
    pruefe(daten, eingabe)
    pruefeOffenenZeitraum(daten, eingabe)
    if (eingabe.belegId) freierBeleg(daten, eingabe.belegId)
    const belegId = datei ? belegAusDatei(daten, datei, 'Upload').id : eingabe.belegId
    const buchung = neueBuchung(daten, { ...eingabe, belegId })
    verknuepfe(daten, buchung.belegId, buchung.id)
    return buchung
  })
}

/** Changes what was entered; a reported Buchung refuses, and Beleg and Storno reference stay. */
export function updateBuchung(mandantId: string, buchungId: string, eingabe: BuchungEingabe): Promise<Buchung> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const buchung = findeBuchung(daten, buchungId)
    pruefeAenderbar(daten, buchung)
    pruefe(daten, eingabe)
    pruefeOffenenZeitraum(daten, eingabe)
    Object.assign(buchung, {
      ...eingabe,
      belegId: buchung.belegId,
      stornoVonId: buchung.stornoVonId,
      positionen: mitPositionsIds(buchung.id, eingabe),
    })
    return buchung
  })
}

/** Cancels a Buchung, also a reported one, with a Storno dated today in the open period. */
export function stornoBuchung(mandantId: string, buchungId: string, begruendung?: string): Promise<Buchung> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const original = findeBuchung(daten, buchungId)
    if (original.stornoVonId) konflikt('Ein Storno lässt sich nicht stornieren. Die Buchung bei Bedarf neu erfassen.')
    if (stornoZu(original, daten.buchungen)) konflikt('Diese Buchung ist bereits storniert.')
    const storno = stornoEingabe(original, heute, begruendung)
    pruefeOffenenZeitraum(daten, storno)
    return neueBuchung(daten, storno)
  })
}

// --- Eingang ------------------------------------------------------------------------------------

function offeneVorgaengeMitIds(daten: Ausgangsdaten, vorgangIds: readonly string[]): Eingangsvorgang[] {
  if (vorgangIds.length === 0) throw new ApiError(400, 'Bitte mindestens einen Vorgang auswählen.')
  return vorgangIds.map((id) => {
    const vorgang = daten.eingang.find((entry) => entry.id === id) ?? nichtGefunden('Der Vorgang')
    if (vorgang.status !== 'Offen') throw new EingangFehler(new ApiError(409, `„${vorgang.titel}“ ist schon erledigt.`), [id])
    return vorgang
  })
}

/**
 * Confirms Vorgänge as they were proposed or, per ID in `geaendert`, as a person corrected them
 * (also in the full form, which then confirms its Vorgang this way). All or nothing: if one is
 * refused, none is booked, and the refusal (an EingangFehler) names it. A Vorgang whose document
 * is booked already is refused as a duplicate. Returns what `undoEingang` needs.
 */
export function confirmEingang(mandantId: string, vorgangIds: readonly string[], geaendert: Readonly<Record<string, BuchungEingabe>> = {}): Promise<EingangRueckgaengig> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const vorgaenge = offeneVorgaengeMitIds(daten, vorgangIds).map((vorgang) => ({
      vorgang,
      eingabe: { ...(geaendert[vorgang.id] ?? vorgang.vorschlag), belegId: geaendert[vorgang.id]?.belegId ?? vorgang.belegId },
    }))
    for (const { vorgang, eingabe } of vorgaenge) {
      const vorhanden = bestehendeBuchung(eingabe, daten.buchungen)
      try {
        pruefe(daten, eingabe)
        pruefeOffenenZeitraum(daten, eingabe)
        pruefeKeineDublette(daten, eingabe, vorhanden)
      } catch (error) {
        if (!(error instanceof ApiError)) throw error
        // With several at once, field errors cannot be shown on one form: say which Vorgang it is.
        const message =
          vorgaenge.length === 1
            ? error.message
            : error.status === 400
              ? `„${vorgang.titel}“ ist unvollständig. Bitte diesen Vorgang einzeln öffnen und ergänzen.`
              : `„${vorgang.titel}“: ${error.message}`
        throw new EingangFehler(error, [vorgang.id], vorhanden?.id, message)
      }
    }

    const buchungIds = vorgaenge.map(({ vorgang, eingabe }) => {
      const buchung = neueBuchung(daten, eingabe)
      verknuepfe(daten, eingabe.belegId, buchung.id)
      vorgang.status = 'Bestaetigt'
      vorgang.buchungId = buchung.id
      return buchung.id
    })
    return { aktion: 'Bestaetigt', vorgangIds: [...vorgangIds], buchungIds }
  })
}

export function rejectEingang(mandantId: string, vorgangIds: readonly string[]): Promise<EingangRueckgaengig> {
  return aendern(() => {
    for (const vorgang of offeneVorgaengeMitIds(bestand(mandantId), vorgangIds)) vorgang.status = 'Abgelehnt'
    return { aktion: 'Abgelehnt', vorgangIds: [...vorgangIds], buchungIds: [] }
  })
}

/** Takes back a confirmation or rejection: the Vorgänge are open again, Buchungen made from them are gone. */
export function undoEingang(mandantId: string, rueckgaengig: EingangRueckgaengig): Promise<void> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const buchungen = rueckgaengig.buchungIds.map((id) => findeBuchung(daten, id))
    for (const buchung of buchungen) pruefeZuruecknehmbar(daten, buchung)
    daten.buchungen = daten.buchungen.filter((buchung) => !rueckgaengig.buchungIds.includes(buchung.id))
    for (const buchung of buchungen) verknuepfe(daten, buchung.belegId, undefined)
    for (const vorgang of daten.eingang.filter((entry) => rueckgaengig.vorgangIds.includes(entry.id))) {
      vorgang.status = 'Offen'
      vorgang.buchungId = undefined
    }
  })
}

// --- Belege -------------------------------------------------------------------------------------

/**
 * Adds a photo taken with the phone, or a PDF chosen there, to the Eingang. It is not recognised:
 * a person fills in the fields. Several on one day are told apart by a number in the title.
 */
export function addFotoBeleg(mandantId: string, datei: BelegDatei): Promise<Eingangsvorgang> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const foto = datei.medientyp.startsWith('image/')
    const beleg = belegAusDatei(daten, datei, foto ? 'Foto' : 'Upload')
    const art = foto ? 'Foto' : 'PDF'
    const titel = `${art} vom ${formatDate(heute)}`
    const gleicheTitel = daten.eingang.filter((vorgang) => vorgang.titel === titel || vorgang.titel.startsWith(`${titel} (`)).length
    const vorgang: Eingangsvorgang = {
      id: neueId('e'),
      eingegangenAm: heute,
      quelle: beleg.quelle === 'Foto' ? 'Foto' : 'Upload',
      titel: gleicheTitel === 0 ? titel : `${titel} (${gleicheTitel + 1})`,
      belegId: beleg.id,
      vorschlag: { art: 'Ausgabe', partnerId: '', belegnummer: '', belegdatum: heute, zahlungsweg: foto ? 'Bar' : 'Bank', herkunft: beleg.quelle, positionen: [] },
      sicherheit: 'Niedrig',
      hinweise: ['Noch nicht erkannt – bitte Partner, Belegnummer und Betrag ergänzen.'],
      status: 'Offen',
    }
    daten.eingang.push(vorgang)
    return vorgang
  })
}

/**
 * Attaches a Beleg to an existing Buchung, for example one booked without. Allowed also for a
 * reported Buchung: the document proves it, but changes none of its amounts.
 */
export function attachBeleg(mandantId: string, buchungId: string, belegId: string): Promise<Buchung> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const buchung = findeBuchung(daten, buchungId)
    if (buchung.belegId) konflikt('Diese Buchung hat schon einen Beleg.')
    const beleg = freierBeleg(daten, belegId)
    buchung.belegId = beleg.id
    beleg.buchungId = buchung.id
    return buchung
  })
}

/** Completes the Belegprüfung: books what the person checked and links the Beleg to it. */
export function bookBeleg(mandantId: string, belegId: string, eingabe: BuchungEingabe): Promise<Buchung> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const beleg = freierBeleg(daten, belegId)
    const mitBeleg = { ...eingabe, belegId }
    pruefe(daten, mitBeleg)
    pruefeOffenenZeitraum(daten, mitBeleg)
    const buchung = neueBuchung(daten, mitBeleg)
    beleg.buchungId = buchung.id
    return buchung
  })
}

/** Discards a Beleg in the Belegprüfung: private, a duplicate, or not of this business. It is kept, but not booked. */
export function rejectBeleg(mandantId: string, belegId: string): Promise<Rueckgaengig> {
  return aendern(() => {
    const beleg = freierBeleg(bestand(mandantId), belegId)
    beleg.verworfenAm = heute
    return { aktion: 'Verworfen', belegId }
  })
}

/**
 * Takes back what was just done: a saved or booked Buchung goes again (its Beleg waits in the
 * Belegprüfung again), a Beleg laid to a Buchung comes off it, a discarded Beleg waits again.
 * A Buchung that is reported or cancelled meanwhile refuses.
 */
export function undo(mandantId: string, rueckgaengig: Rueckgaengig): Promise<void> {
  return aendern(() => {
    const daten = bestand(mandantId)
    switch (rueckgaengig.aktion) {
      case 'Gebucht': {
        const buchung = findeBuchung(daten, rueckgaengig.buchungId)
        pruefeZuruecknehmbar(daten, buchung)
        daten.buchungen = daten.buchungen.filter((entry) => entry.id !== buchung.id)
        verknuepfe(daten, buchung.belegId, undefined)
        return
      }
      case 'Zugeordnet': {
        // Laying a Beleg to a Buchung changed none of its amounts, so taking it off is allowed also once reported.
        const buchung = findeBuchung(daten, rueckgaengig.buchungId)
        if (buchung.belegId === rueckgaengig.belegId) buchung.belegId = undefined
        verknuepfe(daten, rueckgaengig.belegId, undefined)
        return
      }
      case 'Verworfen':
        findeBeleg(daten, rueckgaengig.belegId).verworfenAm = undefined
        return
    }
  })
}

// --- UVA ----------------------------------------------------------------------------------------

/** Marks a period as reported. Its Buchungen become Gemeldet and refuse every later change. */
export function markGemeldet(mandantId: string, meldezeitraumId: string): Promise<Meldezeitraum> {
  return aendern(() => {
    const daten = bestand(mandantId)
    const zeitraum = daten.meldezeitraeume.find((entry) => entry.id === meldezeitraumId) ?? nichtGefunden('Der Meldezeitraum')
    if (zeitraum.status === 'Gemeldet') konflikt(`Das ${zeitraum.bezeichnung} ist schon gemeldet.`)
    zeitraum.status = 'Gemeldet'
    zeitraum.gemeldetAm = heute
    for (const buchung of daten.buchungen) {
      if (buchung.status === 'Geprueft' && meldezeitraumIdVon(stichtag(buchung)) === zeitraum.id) buchung.status = 'Gemeldet'
    }
    return zeitraum
  })
}

// --- Demo ---------------------------------------------------------------------------------------

/** Starts over with the fictitious data, for all Mandanten; getDatenstand tells the pages. */
export function resetDemoData(): Promise<void> {
  return aendern(() => {
    bestaende.clear()
    generation += 1
  })
}
