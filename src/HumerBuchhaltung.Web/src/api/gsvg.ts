import { queryOptions } from '@tanstack/react-query'
import { api } from './client.ts'

/** Where a figure stands against a limit of the GSVG exemption: below 80 %, from 80 % up to the limit, above it. */
export type GsvgStufe = 'ImRahmen' | 'NaehertSich' | 'Ueberschritten'

export interface GsvgGrenze {
  betrag: number
  grenze: number
  warngrenze: number
  bisZurGrenze: number
  stufe: GsvgStufe
}

/**
 * The exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG) in a year. The figures are set only when
 * `ausgenommen`: income = result of the Einnahmen-Ausgaben-Rechnung after the Grundfreibetrag, turnover = that of the
 * Kleinunternehmer counter. `hinweis` says where it stands and what to do; `umfang` that only this Mandant is counted.
 */
export interface GsvgAusnahmeStand {
  jahr: number
  ausgenommen: boolean
  ausgenommenAb: string | null
  ausgenommenBis: string | null
  einkuenfte: GsvgGrenze | null
  umsatz: GsvgGrenze | null
  stufe: GsvgStufe | null
  hinweis: string | null
  umfang: string
  vorlaeufig: string[]
}

/** A period of the exemption as the Stammdaten keep it (`…/gsvg-ausnahmen`, like the Steuerprofile). */
export interface GsvgAusnahmeData {
  von: string | null
  bis: string | null
  note: string | null
}

/** Under the key of the invoices, so that every change of an invoice reads the counter anew, like the Kleinunternehmer counter. */
export const gsvgKeys = {
  stand: (mandantId: string, jahr: number) => ['mandanten', mandantId, 'rechnungen', 'gsvg-ausnahme', jahr] as const,
}

/** The counter beside the Kleinunternehmer counter; 422 for a year without rule set. */
export const gsvgAusnahmeQuery = (mandantId: string, jahr: number) =>
  queryOptions({
    queryKey: gsvgKeys.stand(mandantId, jahr),
    queryFn: ({ signal }) => api<GsvgAusnahmeStand>(`/mandanten/${mandantId}/gsvg-ausnahmen/stand?jahr=${jahr}`, { signal }),
  })
