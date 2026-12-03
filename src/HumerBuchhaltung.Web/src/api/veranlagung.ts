import { queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { api } from './client.ts'
import { herunterladen } from './export.ts'
import { stammdatenKey } from './stammdaten.ts'

// The Arbeitnehmerveranlagung (L 1) of a Mandant and year as the server calculates it
// (/api/mandanten/<id>/veranlagung). It is an Ausfüllhilfe for FinanzOnline: the server sums, cuts and
// carries forward, and says every step; the page only shows it. Nothing here calculates an amount.
// The contract is docs/VERANLAGUNG.md, section „Schnittstelle“.

/** The lines of the L 1 the application knows; the names in German are in veranlagung/texte.ts. */
export type VeranlagungZeile =
  | 'DigitaleArbeitsmittel'
  | 'ErgonomischesMobiliar'
  | 'Arbeitsmittel'
  | 'Fachliteratur'
  | 'Reisekosten'
  | 'Fortbildung'
  | 'Familienheimfahrten'
  | 'DoppelteHaushaltsfuehrung'
  | 'Arbeitszimmer'
  | 'SonstigeWerbungskosten'
  | 'Berufsverbaende'
  | 'Pflichtbeitraege'
  | 'Kirchenbeitrag'
  | 'Spenden'
  | 'FreiwilligeWeiterversicherung'
  | 'Steuerberatungskosten'
  | 'RentenDauerndeLasten'
  | 'Krankheitskosten'
  | 'Begraebniskosten'
  | 'Kurkosten'
  | 'SonstigeAussergewoehnlicheBelastungen'
  | 'Katastrophenschaeden'
  | 'Nebeneinkuenfte'

export type VeranlagungGruppe = 'Werbungskosten' | 'Sonderausgaben' | 'AussergewoehnlicheBelastungen' | 'Einkuenfte'

/** How a line gets to the tax office: entered, transmitted by the recipient, entered only when not on the Lohnzettel, or in another declaration. */
export type VeranlagungErfassung = 'Eintragen' | 'AutomatischUebermittelt' | 'EintragenWennNichtImLohnzettel' | 'AndereErklaerung'

export type VeranlagungSchrittArt =
  | 'Position'
  | 'Abschreibung'
  | 'Sofortabzug'
  | 'Mobiliar'
  | 'Summe'
  | 'KuerzungTelearbeit'
  | 'Hoechstbetrag'
  | 'MobiliarVortrag'
  | 'MobiliarOhneVoraussetzung'
  | 'NichtUnterNull'
  | 'Anzusetzen'

export type VeranlagungHinweisSchwere = 'Fehler' | 'BitteAnsehen' | 'Hinweis'

export type VeranlagungHinweisCode =
  | 'RegelwerkVorlaeufig'
  | 'KeinLohnzettel'
  | 'LohnzettelUeberschneiden'
  | 'OhneBeleg'
  | 'AutomatischUebermittelt'
  | 'NurWennNichtImLohnzettel'
  | 'HoechstbetragUeberschritten'
  | 'SpendenHoechstbetragNichtGeprueft'
  | 'Selbstbehalt'
  | 'DigitaleArbeitsmittelGekuerzt'
  | 'TelearbeitDifferenzAutomatisch'
  | 'TelearbeitspauschaleEntfallen'
  | 'ArbeitszimmerUndTelearbeit'
  | 'MobiliarZuWenigTelearbeitstage'
  | 'MobiliarOhneVereinbarung'
  | 'MobiliarVortragNichtEintragen'
  | 'MobiliarVortragBleibt'
  | 'WerbungskostenUnterPauschale'
  | 'PositionUeberGwgGrenze'
  | 'RestbuchwertBeiAbgang'
  | 'UebernahmeBuchwertWeichtAb'
  | 'ZeileNegativ'
  | 'NebeneinkuenfteSteuerfrei'
  | 'NebeneinkuenfteMitE1'
  | 'HochrechnungMoeglich'
  | 'VeranlagungVonAmtsWegen'
  | 'ErklaerungspflichtUeberGrenze'

export type PflichtveranlagungGrund = 'Nebeneinkuenfte' | 'MehrereBezuegeGleichzeitig' | 'BezuegeNach69' | 'TelearbeitspauschaleZuHoch'

/** Where the carry-forward of the Mobiliar into a year comes from. */
export type MobiliarVortragQuelle = 'Eingegeben' | 'AusVorjahr' | 'Keiner'

export type VeranlagungAbweichungArt = 'Zeile' | 'LohnzettelAnzahl' | 'SteuerpflichtigeBezuege' | 'AnrechenbareLohnsteuer' | 'MobiliarVortrag'

export type VeranlagungOffenArt = 'Offen' | 'LohnzettelFehlt'

/** What a step or a note points to: a Buchung or a Wirtschaftsgut of the Arbeitsmittel. */
export interface VeranlagungReferenz {
  art: 'Buchung' | 'Wirtschaftsgut'
  id: string
  bezeichnung: string
}

export interface VeranlagungAbschreibung {
  anschaffungskosten: number
  nutzungsdauerJahre: number
  jahresbetrag: number
  halbesJahr: boolean
  abschreibungImJahr: number
  buchwertEnde: number
}

/** One step from the Belege to the amount of a line, in the order the server calculated them. */
export interface VeranlagungSchritt {
  art: VeranlagungSchrittArt
  /** What the step adds (negative: takes away). For Summe and Anzusetzen the amount reached. */
  betrag: number
  /** Position: the gross amount; Hoechstbetrag: the maximum; MobiliarVortrag: the carry-forward; KuerzungTelearbeit: the cut. */
  ausgangsbetrag: number | null
  privatanteilProzent: number | null
  /** The rounding difference of the business share, if any. */
  rundung: number
  tage: number | null
  abschreibung: VeranlagungAbschreibung | null
  referenz: VeranlagungReferenz | null
  datum: string | null
  mitBeleg: boolean | null
}

export interface VeranlagungZeileView {
  code: VeranlagungZeile
  kennzahl: string | null
  /** The name on the form of the year, as the server knows it. */
  name: string
  gruppe: VeranlagungGruppe
  erfassung: VeranlagungErfassung
  summe: number
  /** What counts for the tax. */
  anzusetzen: number
  /** What goes into the Kennzahl. */
  einzutragen: number
  herleitung: VeranlagungSchritt[]
}

export interface VeranlagungGruppeView {
  gruppe: VeranlagungGruppe
  betrag: number
  einzutragen: number
}

export interface VeranlagungWerbungskosten {
  mitAnrechnung: number
  ohneAnrechnung: number
  telearbeitDifferenz: number
  pauschaleAnwendbar: boolean
  pauschale: number
  ueberDerPauschale: number
  insgesamt: number
}

export interface VeranlagungTelearbeit {
  telearbeitstage: number
  anrechenbareTage: number
  pauschale: number
  vomArbeitgeberSteuerfrei: number
  differenz: number
  zuVielSteuerfrei: number
  kuerzungDigitaleArbeitsmittel: number
}

export interface VeranlagungMobiliar {
  aufwandDesJahres: number
  vortragAusVorjahren: number
  voraussetzung: boolean
  vortragVerwendet: number
  aufwandVerwendet: number
  anzusetzen: number
  vortragInsFolgejahr: number
  vortragQuelle: MobiliarVortragQuelle
  vortragAusJahr: number | null
  vortragAusEinreichung: boolean
}

export interface VeranlagungNebeneinkuenfte {
  summe: number
  freibetrag: number
  steuerpflichtig: number
  erklaerungE1: boolean
}

export interface PflichtveranlagungGrundView {
  grund: PflichtveranlagungGrund
  fundstelle: string
  erklaerungspflichtUeberGrenze: boolean
  text: string
}

export interface Pflichtveranlagung {
  pflicht: boolean
  gruende: PflichtveranlagungGrundView[]
  erklaerungsgrenze: number
  abgabePapier: string
  abgabeElektronisch: string
  antragBis: string
  /** The deadline that matters. */
  frist: string
  text: string
}

export interface VeranlagungLohnzettel {
  anzahl: number
  steuerpflichtigeBezuege: number
  anrechenbareLohnsteuer: number
  pendlerpauschale: number
  pendlereuro: number
}

export interface VeranlagungHinweis {
  code: VeranlagungHinweisCode
  schwere: VeranlagungHinweisSchwere
  /** The sentence, ready to show. */
  text: string
  zeile: VeranlagungZeile | null
  verweis: VeranlagungReferenz | null
  betrag: number | null
}

export interface VeranlagungEinreichungZeile {
  code: VeranlagungZeile
  kennzahl: string | null
  name: string
  einzutragen: number
  anzusetzen: number
}

/** A year marked as filed in FinanzOnline, with the figures of that moment. Never changed; taken back once at most. */
export interface VeranlagungEinreichung {
  id: string
  jahr: number
  eingereichtAm: string
  eingetragenVon: string
  eingetragenAm: string
  zeilen: VeranlagungEinreichungZeile[]
  lohnzettelAnzahl: number
  steuerpflichtigeBezuege: number
  anrechenbareLohnsteuer: number
  mobiliarVortragInsFolgejahr: number
  berichtigtEinreichungId: string | null
  zurueckgenommenAm: string | null
  zurueckgenommenVon: string | null
  zuruecknahmeGrund: string | null
  gueltig: boolean
}

export interface VeranlagungAbweichung {
  art: VeranlagungAbweichungArt
  zeile: VeranlagungZeile | null
  kennzahl: string | null
  bezeichnung: string
  eingereicht: number
  jetzt: number
}

export interface VeranlagungEingereicht {
  einreichung: VeranlagungEinreichung
  /** What changed since; empty when the figures are still those filed. */
  abweichungen: VeranlagungAbweichung[]
}

export interface VeranlagungVorjahrZeile {
  code: VeranlagungZeile
  kennzahl: string | null
  name: string
  vorjahr: number
  jahr: number
}

export interface VeranlagungEinstellungen {
  jahr: number
  /** The carry-forward from years before the application; null takes it from the year before. */
  mobiliarVortragStart: number | null
  telearbeitVereinbart: boolean
  notiz: string | null
  /** 0 while none are stored. */
  version: number
}

/** A year without rules has `regelnVorhanden: false` and only jahr, jahreMitRegeln, einstellungen, einreichungen and ohneZeile. */
export interface VeranlagungView {
  jahr: number
  regelnVorhanden: boolean
  jahreMitRegeln: number[]
  einstellungen: VeranlagungEinstellungen
  zeilen: VeranlagungZeileView[]
  gruppen: VeranlagungGruppeView[]
  werbungskosten: VeranlagungWerbungskosten | null
  telearbeit: VeranlagungTelearbeit | null
  mobiliar: VeranlagungMobiliar | null
  nebeneinkuenfte: VeranlagungNebeneinkuenfte | null
  pflichtveranlagung: Pflichtveranlagung | null
  lohnzettel: VeranlagungLohnzettel | null
  hinweise: VeranlagungHinweis[]
  eingereicht: VeranlagungEingereicht | null
  /** Newest first. */
  einreichungen: VeranlagungEinreichung[]
  vorjahr: { jahr: number; zeilen: VeranlagungVorjahrZeile[] } | null
  /** Buchungen of the year with a position whose Kategorie has no line: they do not count. */
  ohneZeile: { anzahl: number; summe: number }
  /**
   * Confirmed Buchungen dated in the year with a line, but without a Zahlungsdatum: they do not count.
   * Missing from a server that does not send it yet.
   */
  nichtBezahlt?: { anzahl: number; summe: number } | null
  vorlaeufig: string[]
}

export interface VeranlagungEinstellungenEingabe {
  mobiliarVortragStart: number | null
  telearbeitVereinbart: boolean
  notiz: string | null
  version: number
}

export interface VeranlagungEinreichungEingabe {
  jahr: number
  /** ISO day, after the year and not in the future. */
  datum: string
  /** A Berichtigung names the Einreichung that is valid now. */
  berichtigtEinreichungId: string | null
}

export interface Standardkategorie {
  id: string
  name: string
  kind: 'Einnahme' | 'Ausgabe'
  veranlagungZeile: VeranlagungZeile | null
}

export interface StandardkategorienErgebnis {
  angelegt: Standardkategorie[]
  vorhanden: Standardkategorie[]
}

/** Shown on the start page: the Veranlagung of the year before is open, or its Lohnzettel are missing. */
export interface VeranlagungOffen {
  art: VeranlagungOffenArt
  jahr: number
  titel: string
  faelligAm: string | null
  tageBis: number | null
}

const base = (mandantId: string) => `/mandanten/${mandantId}/veranlagung`

export const veranlagungKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'veranlagung'] as const,
  jahr: (mandantId: string, jahr: number) => [...veranlagungKeys.all(mandantId), jahr] as const,
}

/**
 * Whether a cached query is the Veranlagung of some Mandant. It adds up Buchungen, Wirtschaftsgüter, Kategorien and
 * Lohnzettel, so the query client marks it stale after every successful change (src/api/queries.ts), as it does
 * „Was ist zu tun?“, instead of each of those changes naming it.
 */
export function istVeranlagung(queryKey: readonly unknown[]): boolean {
  return queryKey[0] === 'mandanten' && queryKey[2] === 'veranlagung'
}

/**
 * Asked anew on every visit of the page: Kategorien are changed outside of mutations (the Stammdaten), and the
 * answer moves with nearly every change elsewhere.
 */
export const veranlagungQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: veranlagungKeys.jahr(mandantId, jahr),
    queryFn: ({ signal }) => api<VeranlagungView>(`${base(mandantId)}?jahr=${jahr}`, { signal }),
    staleTime: 0,
  })

export const setVeranlagungEinstellungen = (mandantId: string, jahr: number, eingabe: VeranlagungEinstellungenEingabe) =>
  api<VeranlagungEinstellungen>(`${base(mandantId)}/einstellungen?jahr=${jahr}`, { method: 'PUT', body: eingabe })

export const createVeranlagungEinreichung = (mandantId: string, eingabe: VeranlagungEinreichungEingabe) =>
  api<VeranlagungEinreichung>(`${base(mandantId)}/einreichungen`, { body: eingabe })

export const zuruecknehmenVeranlagungEinreichung = (mandantId: string, id: string, grund: string) =>
  api<VeranlagungEinreichung>(`${base(mandantId)}/einreichungen/${id}/zuruecknahme`, { body: { grund } })

export const createVeranlagungStandardkategorien = (mandantId: string) => api<StandardkategorienErgebnis>(`${base(mandantId)}/standardkategorien`, { method: 'POST' })

/** Fetches the PDF of the Ausfüllhilfe and offers it for saving; 422 for a year without rules. */
export const veranlagungPdfHerunterladen = (mandantId: string, jahr: number) => herunterladen(`/mandanten/${mandantId}/export/pdf/veranlagung?jahr=${jahr}`)

/** Every year of the Mandant may change with one of these (the next year reads the carry-forward), so all of them reload. */
function useVeranlagungMutation<Variables, Result>(mandantId: string, change: (variables: Variables) => Promise<Result>, weitere: (readonly unknown[])[] = []) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: () => Promise.all([veranlagungKeys.all(mandantId), ...weitere].map((queryKey) => queryClient.invalidateQueries({ queryKey }))),
  })
}

/** Refused (409) when the settings were changed elsewhere since `version`. */
export function useSetVeranlagungEinstellungen(mandantId: string) {
  return useVeranlagungMutation(mandantId, ({ jahr, eingabe }: { jahr: number; eingabe: VeranlagungEinstellungenEingabe }) => setVeranlagungEinstellungen(mandantId, jahr, eingabe))
}

/** Marks a year as filed, or files a Berichtigung of the valid Einreichung. 409 when one is valid already, or no longer. */
export function useCreateVeranlagungEinreichung(mandantId: string) {
  return useVeranlagungMutation(mandantId, (eingabe: VeranlagungEinreichungEingabe) => createVeranlagungEinreichung(mandantId, eingabe))
}

export function useZuruecknehmenVeranlagungEinreichung(mandantId: string) {
  return useVeranlagungMutation(mandantId, ({ id, grund }: { id: string; grund: string }) => zuruecknehmenVeranlagungEinreichung(mandantId, id, grund))
}

/** Creates what is missing of the usual Kategorien; the Kategorien in the Stammdaten reload as well. */
export function useCreateVeranlagungStandardkategorien(mandantId: string) {
  return useVeranlagungMutation(mandantId, () => createVeranlagungStandardkategorien(mandantId), [stammdatenKey(mandantId, 'kategorien')])
}
