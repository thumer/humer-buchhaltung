// Types of the prototype, shaped like the answers the API will give once stage 1 builds the
// real logic: the pages written against them should not have to change then. Amounts are euros
// with two decimals, as the API sends decimal(18,2); all arithmetic on them goes through calc.ts,
// which works in whole cents. Dates are ISO days ("2026-11-29").

/** An ISO day, "2026-11-29". */
export type IsoDate = string

export type BuchungArt = 'Einnahme' | 'Ausgabe'

/**
 * Vorschlag: prepared by an import, not yet confirmed by a person (only inside an Eingangsvorgang).
 * Geprueft: confirmed. Gemeldet: part of a reported UVA and locked.
 * Festgeschrieben: part of a filed annual declaration (none yet in 2026).
 */
export type BuchungStatus = 'Vorschlag' | 'Geprueft' | 'Gemeldet' | 'Festgeschrieben'

/** PrivatAusgelegt: paid by a partner from private money, owed back by the business. */
export type Zahlungsweg = 'Bank' | 'Bar' | 'PrivatAusgelegt'

/** Where a Buchung came from. */
export type Herkunft = 'Manuell' | 'Email' | 'Bank' | 'Upload' | 'Foto'

/** Where a prepared Eingangsvorgang came from: every Herkunft except typing it in. */
export type Quelle = Exclude<Herkunft, 'Manuell'>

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
   * The cost is recorded but does not reduce the profit (for example fines). Choosing such a
   * Kategorie shows `hinweis`; the list of these kinds comes from the Mandant later (F-35).
   */
  nichtAnsetzbar: boolean
  hinweis?: string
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
}

/** A Position as entered: the server assigns the ID. */
export type PositionEingabe = Omit<Position, 'id'>

/**
 * A Buchung as entered in the form or proposed by an import: the server assigns ID and status.
 * The same shape is what create and update take.
 */
export interface BuchungEingabe extends Omit<Buchung, 'id' | 'status' | 'positionen'> {
  positionen: PositionEingabe[]
}

// --- Eingang and Belege -------------------------------------------------------------------------

export type EingangStatus = 'Offen' | 'Bestaetigt' | 'Abgelehnt'

/** Something that arrived and was prepared as a Buchung; a person confirms or rejects it. */
export interface Eingangsvorgang {
  id: string
  eingegangenAm: IsoDate
  quelle: Quelle
  /** "Gutschrift Einspeisung Oktober 2026 – Musterwiese". */
  titel: string
  belegId?: string
  vorschlag: BuchungEingabe
  sicherheit: Sicherheit
  /** What a person should look at: "Mögliche Dublette …", "Betrag schlecht lesbar". */
  hinweise: string[]
  /** Vorgänge with the same key are alike and can be confirmed together. */
  gruppe?: string
  status: EingangStatus
  /** Set once confirmed: the Buchung it became. */
  buchungId?: string
}

/** What to undo after confirming or rejecting Vorgänge; the store hands it out with the action. */
export interface EingangRueckgaengig {
  aktion: 'Bestaetigt' | 'Abgelehnt'
  vorgangIds: string[]
  /** The Buchungen created by confirming; removed again on undo. */
  buchungIds: string[]
}

export type BelegArt = 'Rechnung' | 'Gutschrift' | 'Foto'

/** Name and address block as printed on a document. */
export interface Anschrift {
  name: string
  zeilen: string[]
  uid?: string
}

export interface BelegZeile {
  bezeichnung: string
  menge?: number
  einheit?: string
  einzelpreis?: number
  netto: number
  satzProzent: number
  /** Printed per line on receipts. */
  brutto: number
}

/** One line of the tax summary at the foot of a document. */
export interface BelegSumme {
  satzProzent: number
  netto: number
  ust: number
  brutto: number
}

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

/** A fictitious document to display. In stage 1 it becomes a stored file (PDF or photo). */
export interface Beleg {
  id: string
  art: BelegArt
  quelle: Herkunft
  eingegangenAm: IsoDate
  aussteller: Anschrift
  empfaenger: Anschrift
  nummer: string
  datum: IsoDate
  leistungsdatum?: IsoDate
  zeilen: BelegZeile[]
  /** Per tax rate, as printed; the amounts printed count. */
  summen: BelegSumme[]
  /** For example the sentence about the Übergang der Steuerschuld. */
  hinweis?: string
  /** Only for a photo taken in this browser session (blob: address); fixtures have none. */
  bildUrl?: string
  erkannteFelder: ErkanntesFeld[]
  /** What the recognition proposes to book; the Belegprüfung starts from it. */
  vorschlag?: BuchungEingabe
  /** Set once the Beleg belongs to a Buchung. */
  buchungId?: string
}

/**
 * Where a Beleg stands, derived (calc.belegStatus): ImEingang while an open Eingangsvorgang
 * carries it, ZuPruefen when nothing does yet (Belegprüfung), Verworfen after its Vorgang was rejected.
 */
export type BelegStatus = 'ZuPruefen' | 'ImEingang' | 'Gebucht' | 'Verworfen'

// --- Anlagen ------------------------------------------------------------------------------------

export interface Wirtschaftsgut {
  id: string
  bezeichnung: string
  anlageId: string
  lieferantId: string
  inbetriebnahme: IsoDate
  anschaffungskosten: number
  nutzungsdauerJahre: number
  /** The Buchung of the purchase, when it was booked in this system. */
  buchungId?: string
}

/** One year of the depreciation plan. */
export interface AfaJahr {
  jahr: number
  afa: number
  /** Depreciation of all years up to and including this one. */
  kumuliert: number
  buchwertEnde: number
}

/** A Wirtschaftsgut with its plan over all years, as the asset register shows it. */
export interface WirtschaftsgutMitPlan extends Wirtschaftsgut {
  plan: AfaJahr[]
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
 * its Einzelposten; they are built by calc.einzelposten so that they always add up.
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

export interface UvaKennzahl {
  nummer: KennzahlNummer
  /** Provisional wording until the rule set (S1-1). */
  label: string
  erklaerung: string
  /** What is typed into FinanzOnline. For 095 negative means Überschuss (Guthaben). */
  betrag: number
  /** For 022 and 029: the tax on the amount, as FinanzOnline shows it next to it. */
  steuer?: number
  posten: Einzelposten[]
}

export interface UvaErgebnis {
  art: 'Zahllast' | 'Guthaben'
  /** Always positive; `art` says the direction. */
  betrag: number
}

export interface UvaAuswertung {
  meldezeitraum: Meldezeitraum
  kennzahlen: UvaKennzahl[]
  ergebnis: UvaErgebnis
}

// --- Vorlagen and Fristen -----------------------------------------------------------------------

export type Rhythmus = 'Monatlich' | 'Quartal' | 'Jaehrlich'

/** A recurring Buchung that is expected, so that a missing one is noticed. */
export interface Vorlage {
  id: string
  bezeichnung: string
  art: BuchungArt
  partnerId: string
  kategorieId: string
  steuerschluessel: SteuerschluesselKey
  rhythmus: Rhythmus
  /** Expected gross amount; a Buchung from the Vorlage starts with it. */
  erwartetBrutto: number
  zahlungsweg: Zahlungsweg
  anlageId?: string
  privatanteilProzent?: number
}

/** A period of a Vorlage for which neither a Buchung nor an open Eingangsvorgang exists. */
export interface FehlendeBuchung {
  vorlageId: string
  bezeichnung: string
  /** "Oktober 2026", "3. Quartal 2026". */
  zeitraum: string
  von: IsoDate
  bis: IsoDate
  erwartetBrutto: number
}

export interface Frist {
  id: string
  titel: string
  art: 'UVA' | 'Erklaerung'
  faelligAm: IsoDate
  erledigt: boolean
  meldezeitraumId?: string
}

/** Everything the start page asks "what is to do?" about, for one year. */
export interface OffenePunkte {
  /** Open Eingangsvorgänge (not bound to the year: everything waiting counts). */
  eingang: number
  /** Belege nobody has looked at yet (Belegprüfung). */
  belegeZuPruefen: number
  /** Buchungen of the year without a Beleg. */
  ohneBeleg: Einzelposten[]
  fehlend: FehlendeBuchung[]
  naechsteFrist?: Frist
  /** The period today falls into, if it belongs to the year. */
  laufenderMeldezeitraum?: Meldezeitraum
}

/** Partner, Kategorien, Steuerschlüssel and Anlagen: what the forms pick from. */
export interface PrototypStammdaten {
  partner: Partner[]
  kategorien: Kategorie[]
  steuerschluessel: Steuerschluessel[]
  anlagen: TechnischeAnlage[]
}
