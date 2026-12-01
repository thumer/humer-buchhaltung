import { useQuery } from '@tanstack/react-query'
import type { Mandant } from '../api/mandanten.ts'
import { mandantQuery } from '../api/queries.ts'
import { stammdatenQuery, type StoredRecord } from '../api/stammdaten.ts'

/**
 * Which Auswertungen make sense for a Mandant in a year. The menu leaves out what cannot apply, so
 * that an Arbeitnehmerveranlagung or a Kleinunternehmer does not meet empty pages; the pages
 * themselves still explain their case when reached by address. Nothing here protects anything:
 * the server answers every page of an assigned Mandant.
 */
export interface Bereiche {
  /** A Steuerprofil in force during the year asks for a UVA. */
  uva: boolean
  /** The Mandant runs a business in the year: Einnahmen-Ausgaben-Rechnung, Anlagen, Fahrten, Export. */
  betrieb: boolean
  /** The Mandant has a Gewinnermittlung in the year: it writes invoices. */
  rechnungen: boolean
  /** A Standort exists, whose household meter the Eigenverbrauch is about. */
  eigenverbrauch: boolean
}

/** Until the Stammdaten are known everything shows, so the menu does not jump for the usual case. */
const alle: Bereiche = { uva: true, betrieb: true, rechnungen: true, eigenverbrauch: true }

/** The Steuerprofile in force during the year: the one valid on 1 January and every one starting later in the year. */
export function profileImJahr(profile: readonly StoredRecord[], jahr: number): StoredRecord[] {
  const beginn = `${jahr}-01-01`
  const ende = `${jahr}-12-31`
  const ab = (profil: StoredRecord) => String(profil.data['validFrom'] ?? '')
  const bisher = profile.filter((profil) => ab(profil) <= beginn).sort((a, b) => ab(b).localeCompare(ab(a)))[0]
  const imJahr = profile.filter((profil) => ab(profil) > beginn && ab(profil) <= ende)
  return bisher ? [bisher, ...imJahr] : imJahr
}

/**
 * The rule: UVA when a profile of the year names a UVA period; a business when a profile of the
 * year has a Gewinnermittlung. A year before the first profile has neither (the business did not
 * exist yet). Without any profile at all the kind of Mandant decides: everything but a Privatperson
 * counts as a business, so that a new Mandant finds its pages before the Stammdaten are complete.
 */
export function bereicheVon(mandant: Mandant, profile: readonly StoredRecord[], standorte: readonly StoredRecord[], jahr: number): Bereiche {
  const imJahr = profileImJahr(profile, jahr)
  const uva = imJahr.some((profil) => profil.data['uvaZeitraum'] !== 'Keiner')
  const betrieb = profile.length === 0 ? mandant.type !== 'Privatperson' : imJahr.some((profil) => profil.data['gewinnermittlung'] !== 'Keine')
  return { uva, betrieb, rechnungen: betrieb, eigenverbrauch: betrieb && standorte.length > 0 }
}

export function useBereiche(mandantId: string, jahr: number): Bereiche {
  const { data: mandant } = useQuery(mandantQuery(mandantId))
  const { data: profile } = useQuery(stammdatenQuery(mandantId, 'steuerprofile'))
  const { data: standorte } = useQuery(stammdatenQuery(mandantId, 'standorte'))
  return mandant && profile && standorte ? bereicheVon(mandant, profile, standorte, jahr) : alle
}
