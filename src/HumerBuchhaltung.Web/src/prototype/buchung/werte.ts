import { z } from 'zod'
import type { BetragsAntwort, BetragsEingabe, PositionsBetraege } from '../../api/regelwerke.ts'
import type { Betraege } from '../calc.ts'
import type {
  BuchungArt,
  BuchungEingabe,
  ErkanntesFeld,
  ErkanntesFeldKey,
  Kategorie,
  Partner,
  PrototypStammdaten,
  Sicherheit,
  Steuerschluessel,
  SteuerschluesselKey,
  Zahlungsweg,
} from '../model.ts'

// What the Buchung form holds while it is filled in, and the way from and to BuchungEingabe.
// Amounts are typed as they stand on the Beleg: one amount per position (gross or net, chosen
// once for the whole Buchung) and the tax, which the server calculates until the person types the
// one printed on the Beleg. The Steuerschlüssel come with the Stammdaten the form is given (from the
// server's rule set of the year), the split into Netto, Umsatzsteuer and Brutto from the server too
// (betragsEingaben); the form keeps no rules and does no tax arithmetic of its own.

export type Betragsart = 'brutto' | 'netto'

export interface PositionWerte {
  bezeichnung: string
  kategorieId: string
  steuerschluessel: SteuerschluesselKey | ''
  /** The amount typed, gross or net as `BuchungWerte.betragsart` says; null while empty. */
  betrag: number | null
  /** The tax as printed on the Beleg; only counts while `ustManuell`, otherwise it is calculated. */
  ust: number | null
  ustManuell: boolean
  /** The private share in percent; null for none. Only counts for an Ausgabe. */
  privatanteilProzent: number | null
  /**
   * The private share follows the usual one of the chosen Kategorie (see `privatanteilDerKategorie`):
   * true while nobody typed or cleared it by hand and nothing was given when the form started. A
   * stored Buchung, a share prepared by a Vorlage or a recognition, or a hand edit make it false.
   */
  privatanteilFolgtKategorie: boolean
  /** Index of the position in the values the form started with, for its recognition marks; null for added ones. */
  ursprung: number | null
}

export interface BuchungWerte {
  art: BuchungArt
  /** What stands in the partner field; it must name a known partner to save. */
  partnerName: string
  belegnummer: string
  belegdatum: string
  /** Empty: the day of the Beleg counts. */
  leistungsdatum: string
  zahlungsdatum: string
  zahlungsweg: Zahlungsweg
  anlageId: string
  begruendung: string
  betragsart: Betragsart
  positionen: PositionWerte[]
}

/** What a page keeps of a form it does not show right now, to bring it back as it was left. */
export interface BuchungEntwurf {
  werte: BuchungWerte
  /** Fields changed since, whose recognition marks no longer show. */
  bearbeitet: readonly string[]
}

/** How a Zahlungsweg is named and, in one sentence, what it means. */
export const zahlungswege: Record<Zahlungsweg, { label: string; erklaerung: string }> = {
  Bank: { label: 'Bank', erklaerung: 'Über ein Bankkonto überwiesen oder abgebucht.' },
  Bar: { label: 'Bar', erklaerung: 'In bar bezahlt oder erhalten.' },
  PrivatAusgelegt: {
    label: 'Privat ausgelegt',
    erklaerung: 'Mit privatem Geld bezahlt, etwa mit der eigenen Karte – der Betrieb schuldet den Betrag zurück.',
  },
  Entnahme: {
    label: 'Entnahme',
    erklaerung: 'Es fließt kein Geld: Die Beteiligten haben etwas des Betriebs privat verbraucht, etwa den Photovoltaikstrom.',
  },
}

// --- Fields and recognition marks ---------------------------------------------------------------

type KopfFeld = 'art' | 'partnerId' | 'belegnummer' | 'belegdatum' | 'leistungsdatum' | 'zahlungsdatum' | 'zahlungsweg' | 'anlageId' | 'begruendung'
type PositionFeld = 'bezeichnung' | 'kategorieId' | 'steuerschluessel' | 'netto' | 'ust' | 'brutto' | 'privatanteilProzent'

/**
 * A field of a BuchungEingabe, named as in the field errors of the store:
 * `partnerId`, `belegdatum`, `positionen.0.brutto`.
 */
export type BuchungFeld = KopfFeld | `positionen.${number}.${PositionFeld}`

/** How sure a recognition was per field. Fields left out (or `Hoch`) show no mark. */
export type FeldSicherheit = Partial<Record<BuchungFeld, Sicherheit>>

const rang: Record<Sicherheit, number> = { Hoch: 0, Mittel: 1, Niedrig: 2 }

/** The less sure of two, so that a field read from several places shows the weakest. */
export function unsicherere(a: Sicherheit | undefined, b: Sicherheit | undefined): Sicherheit | undefined {
  if (!a) return b
  if (!b) return a
  return rang[a] >= rang[b] ? a : b
}

/**
 * The marks for the form from what a recognition read off a Beleg. Totals (netto, ust, brutto)
 * and the tax rate are read for the whole document, so they mark every position.
 */
export function sicherheitAusErkannt(felder: readonly ErkanntesFeld[], anzahlPositionen: number): FeldSicherheit {
  const result: FeldSicherheit = {}
  const setze = (feld: BuchungFeld, sicherheit: Sicherheit) => {
    result[feld] = unsicherere(result[feld], sicherheit)
  }
  const jePosition: Partial<Record<ErkanntesFeldKey, PositionFeld>> = { netto: 'netto', ust: 'ust', brutto: 'brutto', steuersatz: 'steuerschluessel' }
  for (const { feld, sicherheit } of felder) {
    if (feld === 'aussteller' || feld === 'uid') setze('partnerId', sicherheit)
    else if (feld === 'belegnummer' || feld === 'belegdatum' || feld === 'leistungsdatum') setze(feld, sicherheit)
    else {
      const positionFeld = jePosition[feld]
      if (!positionFeld) continue
      for (let index = 0; index < anzahlPositionen; index++) setze(`positionen.${index}.${positionFeld}`, sicherheit)
    }
  }
  return result
}

// --- Steuerschlüssel and amounts ----------------------------------------------------------------

/** The key with this code among those the form was given. */
export function schluesselVon(liste: readonly Steuerschluessel[], key: SteuerschluesselKey | '' | undefined): Steuerschluessel | undefined {
  return key ? liste.find((entry) => entry.key === key) : undefined
}

/**
 * What the server is asked for the amounts of each position (POST /regelwerke/{jahr}/betraege): the key,
 * the amount as typed, the tax of the Beleg once typed, the private share. The server splits by the rule
 * set of the year; this side does no tax arithmetic.
 */
export function betragsEingaben(positionen: readonly PositionWerte[], betragsart: Betragsart): BetragsEingabe[] {
  return positionen.map((position) => ({
    steuerschluessel: position.steuerschluessel || undefined,
    betragsart: betragsart === 'brutto' ? 'Brutto' : 'Netto',
    betrag: position.betrag ?? undefined,
    umsatzsteuer: position.ustManuell && position.ust !== null ? position.ust : undefined,
    privatanteilProzent: position.privatanteilProzent ?? undefined,
  }))
}

/** The first position still without a Steuerschlüssel (the recognition leaves it open where a person has to choose), or -1. */
export function ohneSchluessel(positionen: readonly Pick<PositionWerte, 'steuerschluessel'>[]): number {
  return positionen.findIndex((position) => position.steuerschluessel === '')
}

/** Whether the tax typed from the Beleg differs from the one the rate gives. */
export function ustWeichtAb(position: Pick<PositionWerte, 'ustManuell'>, betraege: PositionsBetraege | null | undefined): boolean {
  return Boolean(betraege && position.ustManuell && betraege.umsatzsteuer !== betraege.berechneteUmsatzsteuer)
}

/** The server's amounts in the shape the sums show. */
export function alsBetraege(betraege: Pick<PositionsBetraege, 'netto' | 'umsatzsteuer' | 'brutto'>): Betraege {
  return { netto: betraege.netto, ust: betraege.umsatzsteuer, brutto: betraege.brutto }
}

// --- From and to BuchungEingabe ------------------------------------------------------------------

const ort = 'de-AT'

/** The known partner the text names, ignoring case and surrounding spaces. */
export function findePartner(partner: readonly Partner[], name: string): Partner | undefined {
  const gesucht = name.trim().toLocaleLowerCase(ort)
  return gesucht === '' ? undefined : partner.find((entry) => entry.name.toLocaleLowerCase(ort) === gesucht)
}

/** The usual key of an Art: the normal rate of 20 % if the year has it, otherwise the first one; '' without any. */
export function standardSchluessel(art: BuchungArt, schluessel: readonly Steuerschluessel[]): SteuerschluesselKey | '' {
  const passend = schluessel.filter((entry) => entry.art === art && !entry.nurFuerZeile)
  return (passend.find((entry) => entry.satzProzent === 20) ?? passend[0])?.key ?? ''
}

/** The key of the other Art with the same rate, so that switching Einnahme/Ausgabe keeps 10 % at 10 %. */
export function passenderSchluessel(key: SteuerschluesselKey | '', art: BuchungArt, schluessel: readonly Steuerschluessel[]): SteuerschluesselKey | '' {
  const alt = schluesselVon(schluessel, key)
  if (!alt) return key === '' ? '' : standardSchluessel(art, schluessel)
  if (alt.art === art) return key
  return schluessel.find((entry) => entry.art === art && entry.satzProzent === alt.satzProzent && entry.key !== 'RC' && !entry.nurFuerZeile)?.key ?? standardSchluessel(art, schluessel)
}

export function leerePosition(
  art: BuchungArt,
  schluessel: readonly Steuerschluessel[],
  vorbild?: Pick<PositionWerte, 'kategorieId' | 'steuerschluessel'>,
): PositionWerte {
  return {
    bezeichnung: '',
    kategorieId: vorbild?.kategorieId ?? '',
    steuerschluessel: vorbild?.steuerschluessel || standardSchluessel(art, schluessel),
    betrag: null,
    ust: null,
    ustManuell: false,
    privatanteilProzent: null,
    privatanteilFolgtKategorie: true,
    ursprung: null,
  }
}

/**
 * The private share a position takes from its Kategorie while it follows it (`privatanteilFolgtKategorie`):
 * the usual share of an Ausgabe-Kategorie, null for a Kategorie without one or none chosen. undefined: the
 * position keeps what it has – it does not follow, or it is no Ausgabe.
 */
export function privatanteilDerKategorie(
  position: Pick<PositionWerte, 'kategorieId' | 'privatanteilFolgtKategorie'>,
  art: BuchungArt,
  kategorien: readonly Kategorie[],
): number | null | undefined {
  if (!position.privatanteilFolgtKategorie || art !== 'Ausgabe') return undefined
  const kategorie = kategorieVon(kategorien, position.kategorieId)
  return kategorie?.art === 'Ausgabe' ? (kategorie.ueblicherPrivatanteilProzent ?? null) : null
}

/**
 * What the form shows for a Buchung: amounts as gross. With `ustLautBeleg` (a stored Buchung) the tax
 * counts as typed from the Beleg and stays when the amount changes; otherwise (a proposal from a
 * Vorlage) the server calculates it again from every new amount. With `gespeichert` (a stored Buchung
 * opened to change it) every private share stays as stored, also an empty one; otherwise an empty
 * share follows the usual one of the Kategorie, and a share that was given (by a Vorlage or a
 * recognition) stays.
 */
export function zuWerte(eingabe: BuchungEingabe, stammdaten: PrototypStammdaten, ustLautBeleg = true, gespeichert = false): BuchungWerte {
  const partner = stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)
  const positionen = eingabe.positionen.map(
    (position, index): PositionWerte => ({
      bezeichnung: position.bezeichnung,
      kategorieId: position.kategorieId,
      steuerschluessel: position.steuerschluessel,
      betrag: position.brutto,
      ust: ustLautBeleg ? position.ust : null,
      ustManuell: ustLautBeleg,
      privatanteilProzent: position.privatanteilProzent ?? null,
      privatanteilFolgtKategorie: !gespeichert && position.privatanteilProzent == null,
      ursprung: index,
    }),
  )
  const vorbild = partner && kategorieVon(stammdaten.kategorien, partner.standardKategorieId)?.art === eingabe.art
    ? { kategorieId: partner.standardKategorieId ?? '', steuerschluessel: partner.standardSteuerschluessel ?? '' as const }
    : undefined
  return {
    art: eingabe.art,
    partnerName: partner?.name ?? '',
    belegnummer: eingabe.belegnummer,
    belegdatum: eingabe.belegdatum,
    leistungsdatum: eingabe.leistungsdatum ?? '',
    zahlungsdatum: eingabe.zahlungsdatum ?? '',
    zahlungsweg: eingabe.zahlungsweg,
    anlageId: eingabe.anlageId ?? '',
    begruendung: eingabe.begruendung ?? '',
    betragsart: 'brutto',
    positionen: positionen.length > 0 ? positionen : [leerePosition(eingabe.art, stammdaten.steuerschluessel, vorbild)],
  }
}

export function kategorieVon(kategorien: readonly Kategorie[], id: string | undefined): Kategorie | undefined {
  return id ? kategorien.find((entry) => entry.id === id) : undefined
}

/**
 * The BuchungEingabe from checked form values and the server's amounts for them (`betraege`, asked
 * with `betragsEingaben` of the same values). What the form does not show (Herkunft, Beleg, Storno
 * reference) comes from `basis`. An empty Bezeichnung takes the name of the Kategorie, as the field
 * says; a private share only counts for expenses.
 */
export function zuEingabe(werte: BuchungWerte, basis: BuchungEingabe, stammdaten: PrototypStammdaten, betraege: BetragsAntwort): BuchungEingabe {
  const ohneLeer = (text: string) => (text.trim() === '' ? undefined : text.trim())
  return {
    art: werte.art,
    partnerId: findePartner(stammdaten.partner, werte.partnerName)?.id ?? '',
    belegnummer: werte.belegnummer.trim(),
    belegdatum: werte.belegdatum,
    leistungsdatum: ohneLeer(werte.leistungsdatum),
    zahlungsdatum: ohneLeer(werte.zahlungsdatum),
    zahlungsweg: werte.zahlungsweg,
    anlageId: ohneLeer(werte.anlageId),
    begruendung: ohneLeer(werte.begruendung),
    belegId: basis.belegId,
    stornoVonId: basis.stornoVonId,
    herkunft: basis.herkunft,
    positionen: werte.positionen.map((position, index) => {
      const vomServer = betraege.positionen[index]
      const amounts = vomServer ? alsBetraege(vomServer) : { netto: 0, ust: 0, brutto: 0 }
      const privat = werte.art === 'Ausgabe' && position.privatanteilProzent ? position.privatanteilProzent : undefined
      return {
        bezeichnung: position.bezeichnung.trim() || (kategorieVon(stammdaten.kategorien, position.kategorieId)?.name ?? ''),
        kategorieId: position.kategorieId,
        // The schema guarantees a key. No other one takes its place: without a key the server refuses the Buchung.
        steuerschluessel: position.steuerschluessel as SteuerschluesselKey,
        ...amounts,
        privatanteilProzent: privat,
      }
    }),
  }
}

/**
 * Field names of the answers (`positionen.0.brutto`; the server names partner and Anlage
 * `geschaeftspartnerId` and `technischeAnlageId`, the tax `umsatzsteuer`) to form field names
 * (`positionen.0.betrag`). Fields the form does not have give null.
 */
export function formFeldVon(key: string): string | null {
  if (key === 'partnerId' || key === 'geschaeftspartnerId') return 'partnerName'
  if (key === 'technischeAnlageId') return 'anlageId'
  if (['art', 'belegnummer', 'belegdatum', 'leistungsdatum', 'zahlungsdatum', 'zahlungsweg', 'anlageId', 'begruendung'].includes(key)) return key
  if (key === 'positionen') return 'positionen.root'
  const match = /^positionen\.(\d+)\.(\w+)$/.exec(key)
  if (!match) return null
  const [, index, feld = ''] = match
  const formFeld = feld === 'netto' || feld === 'brutto' ? 'betrag' : feld === 'umsatzsteuer' ? 'ust' : feld
  return ['bezeichnung', 'kategorieId', 'steuerschluessel', 'betrag', 'ust', 'privatanteilProzent'].includes(formFeld) ? `positionen.${index}.${formFeld}` : null
}

// --- Checks before saving -----------------------------------------------------------------------

const iso = /^\d{4}-\d{2}-\d{2}$/

/** The obvious checks, in the words of the server's own; the server checks again, also against the rule set of the year. */
export function buchungSchema(partner: readonly Partner[], schluessel: readonly Steuerschluessel[]) {
  const position = z.object({
    bezeichnung: z.string(),
    kategorieId: z.string().min(1, 'Bitte eine Kategorie wählen.'),
    steuerschluessel: z.custom<SteuerschluesselKey | ''>((key) => typeof key === 'string').superRefine((key, context) => {
      if (key === '') context.addIssue({ code: 'custom', message: 'Bitte einen Steuerschlüssel wählen.' })
      else if (!schluesselVon(schluessel, key))
        context.addIssue({ code: 'custom', message: 'Diesen Steuerschlüssel gibt es in diesem Jahr nicht. Bitte einen aus der Liste wählen.' })
    }),
    betrag: z
      .number()
      .nullable()
      .refine((betrag) => betrag !== null && betrag !== 0, 'Bitte den Betrag eintragen, wie er auf dem Beleg steht.'),
    ust: z.number().nullable(),
    ustManuell: z.boolean(),
    privatanteilProzent: z
      .number()
      .nullable()
      .refine((anteil) => anteil === null || (anteil >= 0 && anteil <= 100), 'Der Privatanteil liegt zwischen 0 und 100 %. Leer, wenn alles betrieblich ist.'),
    privatanteilFolgtKategorie: z.boolean(),
    ursprung: z.number().nullable(),
  })

  return z.object({
    art: z.enum(['Einnahme', 'Ausgabe']),
    partnerName: z.string().superRefine((name, context) => {
      if (name.trim() === '') context.addIssue({ code: 'custom', message: 'Bitte den Geschäftspartner eintippen und aus der Liste wählen oder neu anlegen.' })
      else if (!findePartner(partner, name))
        context.addIssue({
          code: 'custom',
          message: `„${name.trim()}“ ist noch kein Geschäftspartner. Bitte einen aus der Liste wählen (Pfeil nach unten) oder gleich hier neu anlegen.`,
        })
    }),
    belegnummer: z.string().trim().min(1, 'Bitte die Belegnummer eintragen, wie sie auf dem Beleg steht.'),
    belegdatum: z.string().regex(iso, 'Bitte das Belegdatum eintragen.'),
    leistungsdatum: z.string().refine((datum) => datum === '' || iso.test(datum), 'Bitte ein vollständiges Datum eintragen oder das Feld leeren.'),
    zahlungsdatum: z.string().refine((datum) => datum === '' || iso.test(datum), 'Bitte ein vollständiges Datum eintragen oder das Feld leeren.'),
    zahlungsweg: z.enum(['Bank', 'Bar', 'PrivatAusgelegt', 'Entnahme']),
    anlageId: z.string(),
    begruendung: z.string(),
    betragsart: z.enum(['brutto', 'netto']),
    positionen: z.array(position).min(1, 'Eine Buchung braucht mindestens eine Position.'),
  })
}
