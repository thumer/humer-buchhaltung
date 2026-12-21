// Types the work screens share with the forms. They began as the prototype's guess at the API;
// the pages convert the API's answers into them where needed (prototype/buchung/echteDaten.ts).
// Amounts are euros with two decimals, as the API sends decimal(18,2); sums go through calc.ts,
// which works in whole cents. Dates are ISO days ("2026-11-29").

/** An ISO day, "2026-11-29". */
export type IsoDate = string

export type BuchungArt = 'Einnahme' | 'Ausgabe'

/**
 * Vorschlag: prepared by an import, not yet confirmed by a person (only inside an Eingangsvorgang).
 * Geprueft: confirmed. Gemeldet: part of a reported UVA – information, still changed and deleted while its year is open
 * (docs/AENDERN-STATT-STORNO.md). Festgeschrieben: its year is closed; only a Storno in the open year corrects it.
 */
export type BuchungStatus = 'Vorschlag' | 'Geprueft' | 'Gemeldet' | 'Festgeschrieben'

/** PrivatAusgelegt: paid by a partner from private money, owed back by the business. Entnahme: no money flows (the Eigenverbrauch). */
export type Zahlungsweg = 'Bank' | 'Bar' | 'PrivatAusgelegt' | 'Entnahme'

/** Where a Buchung came from. */
export type Herkunft = 'Manuell' | 'Email' | 'Bank' | 'Upload' | 'Foto'

/** How sure the preparation is about what it read. */
export type Sicherheit = 'Hoch' | 'Mittel' | 'Niedrig'

// --- Stammdaten -------------------------------------------------------------------------------

/**
 * Provisional keys until the tax rule set of stage 1 (S1-1) replaces them. Income: USt20, USt10,
 * USt0 and RC (Übergang der Steuerschuld, for electricity sold to a reseller). Expenses: VSt20 and
 * VSt10 with Vorsteuer, VSt0 without (insurance, fees, fines).
 */
export type SteuerschluesselKey = 'USt20' | 'USt10' | 'USt0' | 'RC' | 'VSt20' | 'VSt10' | 'VSt0'

/** The UVA Kennzahlen (form U30) the prototype shows, in FinanzOnline order. */
export type KennzahlNummer = '000' | '021' | '022' | '029' | '060' | '095'

export interface Steuerschluessel {
  key: SteuerschluesselKey
  art: BuchungArt
  /** "20 % USt", shown in pickers and lists. */
  label: string
  /** One sentence for whoever is unsure which key to take. */
  erklaerung: string
  satzProzent: number
  /** The Kennzahl the Netto amount goes to, besides 000 which every income feeds. */
  kennzahl?: KennzahlNummer
  /** Set when the key belongs to one line only (the Eigenverbrauch): shown on a Buchung that has it, never offered. */
  nurFuerZeile?: string
}

export interface Partner {
  id: string
  name: string
  /** Street and town, one line each, as printed on a letter. */
  anschrift: string[]
  uid?: string
  /** Proposed when this partner is chosen in a Buchung. */
  standardKategorieId?: string
  standardSteuerschluessel?: SteuerschluesselKey
}

export interface Kategorie {
  id: string
  name: string
  art: BuchungArt
  /**
   * Such costs are not entered in these books at all, for example own work of the partners or
   * costs of the land that are not directly related to the PV plant. The Kategorie exists so
   * that whoever looks for it learns why (`hinweis`); a Buchung with it is refused. The list of
   * these kinds comes from the Mandant later (F-35).
   */
  nichtAnsetzbar: boolean
  hinweis?: string
  /** For an Ausgabe: the private share in percent a position with this Kategorie usually has; the form proposes it. */
  ueblicherPrivatanteilProzent?: number
}

export interface TechnischeAnlage {
  id: string
  name: string
  art: 'Photovoltaik' | 'Speicher'
  standort: string
  leistungKwp?: number
  kapazitaetKwh?: number
  inBetriebSeit: IsoDate
}

// --- Buchungen ----------------------------------------------------------------------------------

export interface Position {
  id: string
  bezeichnung: string
  kategorieId: string
  netto: number
  steuerschluessel: SteuerschluesselKey
  /** As printed on the Beleg; that amount counts, the calculated one is only a proposal. */
  ust: number
  brutto: number
  /** Share of private use in percent; reduces the Vorsteuer and the expense. */
  privatanteilProzent?: number
}

export interface Buchung {
  id: string
  art: BuchungArt
  status: BuchungStatus
  partnerId: string
  belegnummer: string
  belegdatum: IsoDate
  /** Day or last day of the period the service was rendered in. */
  leistungsdatum?: IsoDate
  zahlungsdatum?: IsoDate
  zahlungsweg: Zahlungsweg
  /** The technical installation the Buchung belongs to, for the evaluation per Anlage. */
  anlageId?: string
  /** Optional note why, for example for an unusual expense. */
  begruendung?: string
  belegId?: string
  /** Set on a Storno: the Buchung it cancels. Its amounts are the negated amounts of that one. */
  stornoVonId?: string
  herkunft: Herkunft
  positionen: Position[]
  /** Filled in on reading, also across years: the Storno that cancels this Buchung. */
  storniertDurch?: BuchungVerweis
  /** Filled in on reading for a Storno: the Buchung it cancels. */
  original?: BuchungVerweis
}

/** Another Buchung named where it matters, with what is needed to say which one it is. */
export interface BuchungVerweis {
  id: string
  belegnummer: string
  /** The day that decides its period (calc.stichtag). */
  datum: IsoDate
}

/** A Position as entered: the server assigns the ID. */
export type PositionEingabe = Omit<Position, 'id'>

/**
 * A Buchung as entered in the form or proposed by an import: the server assigns ID and status
 * and fills in the references. The same shape is what create and update take.
 */
export interface BuchungEingabe extends Omit<Buchung, 'id' | 'status' | 'positionen' | 'storniertDurch' | 'original'> {
  positionen: PositionEingabe[]
}

// --- Belege ----------------------------------------------------------------------------------

export type ErkanntesFeldKey =
  | 'aussteller'
  | 'uid'
  | 'belegnummer'
  | 'belegdatum'
  | 'leistungsdatum'
  | 'netto'
  | 'ust'
  | 'brutto'
  | 'steuersatz'

/** A field the recognition read from the document, as text, with how sure it is. */
export interface ErkanntesFeld {
  feld: ErkanntesFeldKey
  label: string
  wert: string
  sicherheit: Sicherheit
}

/**
 * A file taken or chosen in this browser, held under a blob: address. In stage 1 it is a stored
 * file the API hands out (IDocumentStore); its name there is an ID, the name here is only shown.
 */
export interface BelegDatei {
  url: string
  /** As chosen, for example "IMG_2041.jpg"; never used to decide anything. */
  name: string
  /** "image/jpeg", "application/pdf": decides how the file is shown. */
  medientyp: string
  groesse: number
}

// --- UVA ----------------------------------------------------------------------------------------

export type MeldezeitraumStatus = 'Offen' | 'Gemeldet'

export interface Meldezeitraum {
  /** "2026-Q4". */
  id: string
  jahr: number
  quartal: 1 | 2 | 3 | 4
  /** "4. Quartal 2026". */
  bezeichnung: string
  von: IsoDate
  bis: IsoDate
  status: MeldezeitraumStatus
  gemeldetAm?: IsoDate
  /** 15th of the second month after the period. */
  faelligAm: IsoDate
}

/**
 * One item behind a sum, with what it adds to that sum. Every sum on every screen can show
 * its Einzelposten; their sum is the sum shown (calc.summeEinzelposten).
 */
export interface Einzelposten {
  buchungId: string
  positionId: string
  datum: IsoDate
  belegnummer: string
  partnerName: string
  bezeichnung: string
  betrag: number
}

/** Partner, Kategorien, Steuerschlüssel and Anlagen: what the forms pick from. */
export interface PrototypStammdaten {
  partner: Partner[]
  kategorien: Kategorie[]
  steuerschluessel: Steuerschluessel[]
  anlagen: TechnischeAnlage[]
}
