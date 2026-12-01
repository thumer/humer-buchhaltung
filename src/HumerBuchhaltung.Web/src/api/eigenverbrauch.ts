import { keepPreviousData, queryOptions, useMutation, useQueryClient } from '@tanstack/react-query'
import { belegeKeys } from './belege.ts'
import { buchungenKeys, type Ruecknahme } from './buchungen.ts'
import { api } from './client.ts'
import { einnahmenAusgabenKeys } from './einnahmenAusgaben.ts'
import { uvaKeys } from './uva.ts'

// The Eigenverbrauch of a Mandant per year and site as the server sends it. Every figure – the
// quantities, the average price, the amount, the findings – is calculated by the server; nothing
// is calculated here. Every change answers with the whole year as it is then.

export type Menge = 'Zukauf' | 'Erzeugung' | 'Verkauf'
export type QuellenArt = 'Zaehlerstand' | 'Lieferantenrechnungen' | 'Netzbetreiber' | 'Wechselrichterportal' | 'Sonstige'
export type Umsatzsteuer = 'KeineUmsatzsteuer' | 'Umsatzsteuerpflichtig'
export type Bereich = 'Zukauf' | 'Erzeugung' | 'Verkauf' | 'Rechnungen' | 'Ergebnis'
export type BefundStufe = 'Information' | 'Pruefen' | 'Fehlt'
export type Fehlt =
  | 'Zukauf'
  | 'Erzeugung'
  | 'Verkauf'
  | 'Rechnungen'
  | 'VerkaufUeberErzeugung'
  | 'KeinEigenverbrauch'
  | 'JahrLaeuftNoch'
  | 'Steuerschluessel'
  | 'EigenerWert'
  | 'EigenerWertPruefen'

/** EigenerWert: „Eigener Wert je kWh“ with its source (the family's way). Durchschnittspreis: „Zukaufspreis aus den Lieferantenrechnungen“. */
export type Bewertungsmethode = 'EigenerWert' | 'Durchschnittspreis'

/** The own value per kWh in Cent; `zuPruefen` while it is last year's, proposed and not yet confirmed for this year. */
export interface EigenerWert {
  cent: number
  quelle: string
  zuPruefen: boolean
}
/** The price parts, as the server writes the flags: "Energiepreis" or "Energiepreis, Grundpreis". */
export type Preisbestandteil = 'Energiepreis' | 'Grundpreis' | 'Netzentgelte' | 'AbgabenUndSteuern'

export interface Einstellungen {
  methode: Bewertungsmethode
  eigenerWertCent: number | null
  eigenerWertQuelle: string | null
  eigenerWertZuPruefen: boolean
  preisbestandteile: string
  preisbestandteileBegruendung: string
  umsatzsteuer: Umsatzsteuer
  steuerschluessel: string | null
  umsatzsteuerBegruendung: string
  note: string | null
}

/** A source next to the chosen one of its quantity: the difference is this one minus the chosen one. */
export interface Quelle {
  id: string
  art: QuellenArt
  kwh: number
  zaehlerstandBeginn: number | null
  zaehlerstandEnde: number | null
  von: string | null
  bis: string | null
  gewaehlt: boolean
  differenzKwh: number | null
  differenzProzent: number | null
  note: string | null
}

export interface MengeStand {
  menge: Menge
  /** The chosen source's kWh; null while none is chosen. */
  kwh: number | null
  quellen: Quelle[]
}

/** An invoice line and the part of it that counts in the year (by days). */
export interface Rechnung {
  id: string
  von: string
  bis: string
  lieferantId: string
  lieferantName: string | null
  kwh: number
  energiekostenNetto: number
  tage: number
  tageImJahr: number
  kwhAngesetzt: number
  kostenAngesetzt: number
  preis: number
  buchungId: string | null
  belegId: string | null
  note: string | null
}

export interface Preis {
  kwhSumme: number
  kostenSumme: number
  exakt: number | null
  gerundet: number | null
}

export interface Ergebnis {
  kwh: number
  durchschnittspreis: number
  betragNetto: number
  umsatzsteuer: number
  betragBrutto: number
}

export interface Befund {
  code: string
  stufe: BefundStufe
  bereich: Bereich
  text: string
}

export interface Berechnung {
  jahr: number
  mengen: MengeStand[]
  standortverbrauchKwh: number | null
  eigenverbrauchKwh: number | null
  eigenverbrauchsanteilProzent: number | null
  leistungKwp: number | null
  ertragJeKwp: number | null
  rechnungen: Rechnung[]
  preis: Preis
  umsatzsteuer: Umsatzsteuer
  umsatzsteuerSatzProzent: number
  ergebnis: Ergebnis | null
  betragMitExaktemPreis: number | null
  fehlt: Fehlt[]
  befunde: Befund[]
  methode: Bewertungsmethode
  eigenerWert: EigenerWert | null
  /** With an own value: what the purchase price of the invoices entered would give, net, for comparison. */
  betragMitZukaufspreis: number | null
  /** The valuation in one sentence: kind, value, source and „gewählte Bewertung, mit dem Steuerberater klären“. */
  bewertung: string | null
}

/** The transfer into the books. `zuruecknehmbar`: it can be taken back or released now (see `ruecknahme`). */
export interface Uebernahme {
  uebernommenAm: string
  uebernommenVon: string | null
  buchungId: string
  belegnummer: string
  buchungsdatum: string | null
  anhangBelegId: string | null
  zuruecknehmbar: boolean
  ruecknahme: Ruecknahme
  /** The period whose report contains the Buchung, as a person says it: „4. Quartal 2026“. */
  gemeldetIn: string | null
}

export interface Auswahl {
  id: string
  name: string
}

export interface EigenverbrauchJahr {
  jahr: number
  standortId: string
  standortName: string
  /** False while nothing is stored yet; the settings are then those the year would start with. */
  angelegt: boolean
  version: number
  einstellungen: Einstellungen
  berechnung: Berechnung
  rundungsregel: string
  uebernahme: Uebernahme | null
  standorte: { id: string; name: string; hauszaehler: boolean }[]
  geschaeftspartner: Auswahl[]
  /** The Kategorien that feed the line „Eigenverbrauch“ in this year. */
  kategorien: Auswahl[]
  /** Income keys of the year with a rate, for a taxable Eigenverbrauch. */
  steuerschluessel: { code: string; label: string; satzProzent: number }[]
  vorgeschlagenerPartnerId: string | null
}

export interface QuelleEingabe {
  menge: Menge
  art: QuellenArt
  kwh: number | null
  zaehlerstandBeginn: number | null
  zaehlerstandEnde: number | null
  von: string | null
  bis: string | null
  note: string | null
}

export interface RechnungEingabe {
  von: string
  bis: string
  lieferantId: string
  kwh: number | null
  energiekostenNetto: number | null
  note: string | null
}

export interface EinstellungenEingabe {
  methode: Bewertungsmethode
  eigenerWertCent: number | null
  eigenerWertQuelle: string | null
  preisbestandteile: string
  preisbestandteileBegruendung: string
  umsatzsteuer: Umsatzsteuer
  steuerschluessel: string | null
  umsatzsteuerBegruendung: string
  note: string | null
}

export const eigenverbrauchKeys = {
  all: (mandantId: string) => ['mandanten', mandantId, 'eigenverbrauch'] as const,
  jahr: (mandantId: string, jahr: number, standortId: string | undefined) => [...eigenverbrauchKeys.all(mandantId), jahr, standortId ?? 'hauszaehler'] as const,
}

const base = (mandantId: string) => `/mandanten/${mandantId}/eigenverbrauch`

/** Without a site the server takes the one with the house meter. 422 for a year without a rule set. */
export const eigenverbrauchQuery = (mandantId: string, jahr: number, standortId: string | undefined) =>
  queryOptions({
    queryKey: eigenverbrauchKeys.jahr(mandantId, jahr, standortId),
    queryFn: ({ signal }) => api<EigenverbrauchJahr>(`${base(mandantId)}?jahr=${jahr}${standortId ? `&standortId=${standortId}` : ''}`, { signal }),
    // Switching the site keeps the page standing until the other site is there.
    placeholderData: keepPreviousData,
  })

/** The address of one year of one site, for the changes. */
const jahrPfad = (mandantId: string, daten: { jahr: number; standortId: string }) => `${base(mandantId)}/${daten.jahr}/${daten.standortId}`

/**
 * Every change answers with the whole year: it replaces what is cached for this year and site.
 * A transfer and taking it back change the books too: Buchungen, Belege, the Einnahmen-Ausgaben-Rechnung and the UVA reload.
 */
function useJahrMutation<Variables>(mandantId: string, standortId: string | undefined, change: (variables: Variables) => Promise<EigenverbrauchJahr>, alsoBuchungen = false) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: change,
    onSuccess: async (jahr) => {
      queryClient.setQueryData(eigenverbrauchKeys.jahr(mandantId, jahr.jahr, standortId), jahr)
      if (alsoBuchungen) {
        await Promise.all(
          [buchungenKeys.all(mandantId), belegeKeys.all(mandantId), einnahmenAusgabenKeys.all(mandantId), uvaKeys.all(mandantId)].map((queryKey) =>
            queryClient.invalidateQueries({ queryKey }),
          ),
        )
      }
    },
  })
}

type Ziel = { jahr: number; standortId: string; version: number }

export function useQuelleSpeichern(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, ({ ziel, id, eingabe }: { ziel: Ziel; id?: string; eingabe: QuelleEingabe }) =>
    id
      ? api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/quellen/${id}`, { method: 'PUT', body: { ...eingabe, version: ziel.version } })
      : api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/quellen`, { body: { ...eingabe, version: ziel.version } }),
  )
}

export function useQuelleLoeschen(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, ({ ziel, id }: { ziel: Ziel; id: string }) =>
    api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/quellen/${id}?version=${ziel.version}`, { method: 'DELETE' }),
  )
}

/** Makes the source the valid figure of its quantity. */
export function useQuelleWaehlen(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, ({ ziel, id }: { ziel: Ziel; id: string }) =>
    api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/quellen/${id}/wahl`, { body: { version: ziel.version } }),
  )
}

export function useRechnungSpeichern(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, ({ ziel, id, eingabe }: { ziel: Ziel; id?: string; eingabe: RechnungEingabe }) =>
    id
      ? api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/rechnungen/${id}`, { method: 'PUT', body: { ...eingabe, version: ziel.version } })
      : api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/rechnungen`, { body: { ...eingabe, version: ziel.version } }),
  )
}

export function useRechnungLoeschen(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, ({ ziel, id }: { ziel: Ziel; id: string }) =>
    api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/rechnungen/${id}?version=${ziel.version}`, { method: 'DELETE' }),
  )
}

export function useEinstellungenSpeichern(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, ({ ziel, eingabe }: { ziel: Ziel; eingabe: EinstellungenEingabe }) =>
    api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/einstellungen`, { method: 'PUT', body: { ...eingabe, version: ziel.version } }),
  )
}

export function useUebernehmen(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(
    mandantId,
    standortId,
    ({ ziel, geschaeftspartnerId, kategorieId }: { ziel: Ziel; geschaeftspartnerId: string; kategorieId: string | null }) =>
      api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/uebernahme`, { body: { geschaeftspartnerId, kategorieId, version: ziel.version } }),
    true,
  )
}

export function useUebernahmeZuruecknehmen(mandantId: string, standortId: string | undefined) {
  return useJahrMutation(mandantId, standortId, (ziel: { jahr: number; standortId: string }) => api<EigenverbrauchJahr>(`${jahrPfad(mandantId, ziel)}/uebernahme`, { method: 'DELETE' }), true)
}
