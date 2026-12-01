import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'

// The Einnahmen-Ausgaben-Rechnung of a Mandant (/api/mandanten/<id>/einnahmen-ausgaben?jahr=). Read
// only: every amount comes from the server, where the domain calculates it with the rules of the year.
// Nothing here computes money.

export type Seite = 'Einnahme' | 'Ausgabe'

/** Where an item comes from: a Position of a Buchung, or a Wirtschaftsgut of the asset register. */
export type PostenQuelle = 'Buchung' | 'Abschreibung' | 'Restbuchwert'

/** Something about an item a person should look at; the item counts as shown all the same. */
export type PostenHinweis =
  | 'FuenfzehnTageRegel'
  | 'AnschaffungAlsAusgabe'
  | 'UeberGwgGrenze'
  | 'AnschaffungskostenWeichenAb'
  | 'ErloesNichtGebucht'
  /** A Kleinunternehmer's Ausgabe: no Vorsteuer, it counts with its Umsatzsteuer (gross). */
  | 'OhneVorsteuerabzug'

/**
 * How the Ausgaben of the year count: net while the Vorsteuer is deducted (Ja), gross for a Kleinunternehmer
 * (Nein), or each by the Steuerprofil on its day of payment when it changes in the year (Teilweise).
 */
export type Vorsteuerabzug = 'Ja' | 'Nein' | 'Teilweise'

/** Why a Position counts in no line of the year. */
export type NichtZugeordnetGrund = 'KeineZeile' | 'ZeileNichtImRegelwerk' | 'ZeilePasstNichtZurArt' | 'NichtAnsetzbar'

export interface EaPosten {
  quelle: PostenQuelle
  seite: Seite
  buchungId: string | null
  nr: number | null
  wirtschaftsgutId: string | null
  /** The day of payment; null for depreciation and while unpaid. */
  datum: string | null
  belegdatum: string | null
  belegnummer: string | null
  partner: string | null
  /** The text of the Position, else its Kategorie; for depreciation the Wirtschaftsgut. */
  text: string
  kategorie: string | null
  technischeAnlageId: string | null
  /** The plant with its site: "PV Tracker, Musterwiese". */
  anlage: string | null
  netto: number
  privatanteilProzent: number | null
  /** What the item counts with: net (gross for a Kleinunternehmer's Ausgabe), less the private share. */
  betrag: number
  storno: boolean
  hinweise: PostenHinweis[]
}

export interface AnlageBetrag {
  technischeAnlageId: string | null
  anlage: string | null
  betrag: number
}

export interface EaZeile {
  code: string
  art: Seite
  bezeichnung: string
  erklaerung: string
  summe: number
  posten: EaPosten[]
  /** Empty when no item of the line names a plant. */
  nachAnlage: AnlageBetrag[]
}

export interface AnlagenErgebnis {
  technischeAnlageId: string | null
  anlage: string | null
  einnahmen: number
  ausgaben: number
  abschreibung: number
  ergebnis: number
}

export interface NichtZugeordnet {
  posten: EaPosten
  grund: NichtZugeordnetGrund
}

/** A position deliberately not entered (its Kategorie is marked so), with its kind of cost: settled, not missing. */
export interface NichtAngesetzt {
  posten: EaPosten
  kostenart: string
}

export interface VerteilungsAbschnitt {
  von: string
  bis: string
  tage: number
  anteile: { personId: string; name: string; prozent: number }[]
}

export interface Gewinnanteil {
  personId: string
  name: string
  /** The share of the result before the Grundfreibetrag. */
  betrag: number
  /** This person's part of the Grundfreibetrag of the business, by the shares of the profit. */
  grundfreibetrag: number
  nachGrundfreibetrag: number
}

export interface Gewinnverteilung {
  tageImJahr: number
  tageVerteilt: number
  /** The shares changed during the year: the result is divided by days. */
  unterjaehrig: boolean
  abschnitte: VerteilungsAbschnitt[]
  anteile: Gewinnanteil[]
  grundfreibetrag: { prozent: number; hoechstBemessungsgrundlage: number } | null
}

/** The Grundfreibetrag deducted for the whole business: share, highest base, the base used and the amount. */
export interface Grundfreibetrag {
  prozent: number
  hoechstBemessungsgrundlage: number
  bemessungsgrundlage: number
  betrag: number
}

/**
 * A Buchung paid within 15 days of a turn of the year for a Leistung of the other year, its Kategorien regelmäßig
 * wiederkehrend: it counts in `zahlungsjahr` unless assigned to `zieljahr`.
 */
export interface JahreswechselPosten {
  buchungId: string
  seite: Seite
  zahlungsdatum: string
  leistungsdatum: string
  zahlungsjahr: number
  zieljahr: number
  zugeordnet: boolean
  betrag: number
  belegnummer: string
  partner: string | null
  text: string
  /** False once festgeschrieben. */
  aenderbar: boolean
  version: number
}

export interface EinnahmenAusgabenRechnung {
  jahr: number
  /** False while a Position of the year counts in no line. */
  vollstaendig: boolean
  summeEinnahmen: number
  /** Without the depreciation. */
  summeAusgaben: number
  summeAbschreibung: number
  ergebnis: number
  zeilen: EaZeile[]
  nachAnlage: AnlagenErgebnis[]
  nichtZugeordnet: NichtZugeordnet[]
  anlagenzugaenge: EaPosten[]
  nichtBezahlt: EaPosten[]
  vorschlaege: EaPosten[]
  verteilung: Gewinnverteilung
  grundfreibetrag: Grundfreibetrag
  /** The result less the Grundfreibetrag; for a loss the result itself. */
  ergebnisNachGrundfreibetrag: number
  jahreswechsel: JahreswechselPosten[]
  /** Deliberately not entered: listed for information; the statement is complete with them. */
  nichtAngesetzt: NichtAngesetzt[]
  vorsteuerabzug: Vorsteuerabzug
}

export const einnahmenAusgabenKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'einnahmen-ausgaben'] as const,
  jahr: (mandantId: string, jahr: number) => [...einnahmenAusgabenKeys.all(mandantId), jahr] as const,
}

/**
 * The statement of a year. A year without a rule set answers 422 with a sentence that says so.
 * Fetched anew whenever the page is opened: it evaluates Buchungen, Wirtschaftsgüter and
 * Beteiligungen, whose changes elsewhere do not know this key.
 */
export const einnahmenAusgabenQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: einnahmenAusgabenKeys.jahr(mandantId, jahr),
    staleTime: 0,
    queryFn: ({ signal }) => api<EinnahmenAusgabenRechnung>(`/mandanten/${mandantId}/einnahmen-ausgaben?jahr=${jahr}`, { signal }),
  })
