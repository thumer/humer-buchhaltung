import { z } from 'zod'
import { sumEuro, toCents, toEuro, type Betraege } from '../calc.ts'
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
// once for the whole Buchung) and the tax, which is calculated until the person types the one
// printed on the Beleg. The Steuerschlüssel and their rates come with the Stammdaten the form is
// given (from the server's rule set of the year); the form keeps no rules of its own. Amounts are
// added in whole cents.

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
  privatanteilProzent: number | null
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
  Bank: { label: 'Bank', erklaerung: 'Vom Betriebskonto überwiesen oder abgebucht.' },
  Bar: { label: 'Bar', erklaerung: 'Bar aus der Kassa des Betriebs bezahlt.' },
  PrivatAusgelegt: {
    label: 'Privat ausgelegt',
    erklaerung: 'Mit privatem Geld bezahlt, etwa mit der eigenen Karte – der Betrieb schuldet den Betrag zurück.',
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

/** Commercial rounding: half away from zero, also for negative amounts. */
function runden(value: number): number {
  return Math.sign(value) * Math.round(Math.abs(value))
}

/** Calculated tax and gross for a net amount at a rate. A proposal: the amount on the Beleg counts. */
export function ausNetto(netto: number, satzProzent: number): Betraege {
  const nettoCents = toCents(netto)
  const ustCents = runden((nettoCents * satzProzent) / 100)
  return { netto: toEuro(nettoCents), ust: toEuro(ustCents), brutto: toEuro(nettoCents + ustCents) }
}

/** Net and tax for a gross amount at a rate, for receipts that only show the total. */
export function ausBrutto(brutto: number, satzProzent: number): Betraege {
  const bruttoCents = toCents(brutto)
  const nettoCents = runden((bruttoCents * 100) / (100 + satzProzent))
  return { netto: toEuro(nettoCents), ust: toEuro(bruttoCents - nettoCents), brutto: toEuro(bruttoCents) }
}

/** The amounts as calculated from the typed amount and the rate, a proposal; null while incomplete. */
export function berechneteBetraege(
  position: Pick<PositionWerte, 'betrag' | 'steuerschluessel'>,
  betragsart: Betragsart,
  schluessel: readonly Steuerschluessel[],
): Betraege | null {
  const satz = schluesselVon(schluessel, position.steuerschluessel)?.satzProzent
  if (position.betrag === null || satz === undefined) return null
  return betragsart === 'brutto' ? ausBrutto(position.betrag, satz) : ausNetto(position.betrag, satz)
}

/** The amounts of a position as they will be saved: with the tax typed from the Beleg, if there is one. */
export function betraegeVon(position: PositionWerte, betragsart: Betragsart, schluessel: readonly Steuerschluessel[]): Betraege | null {
  const berechnet = berechneteBetraege(position, betragsart, schluessel)
  if (!berechnet || position.betrag === null || !position.ustManuell || position.ust === null) return berechnet
  return betragsart === 'brutto'
    ? { brutto: berechnet.brutto, ust: position.ust, netto: sumEuro([position.betrag, -position.ust]) }
    : { netto: berechnet.netto, ust: position.ust, brutto: sumEuro([position.betrag, position.ust]) }
}

/** Whether the tax typed from the Beleg differs from the calculated one. */
export function ustWeichtAb(position: PositionWerte, betragsart: Betragsart, schluessel: readonly Steuerschluessel[]): boolean {
  const berechnet = berechneteBetraege(position, betragsart, schluessel)
  return Boolean(berechnet && position.ustManuell && position.ust !== null && toCents(position.ust) !== toCents(berechnet.ust))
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
  const passend = schluessel.filter((entry) => entry.art === art)
  return (passend.find((entry) => entry.satzProzent === 20) ?? passend[0])?.key ?? ''
}

/** The key of the other Art with the same rate, so that switching Einnahme/Ausgabe keeps 10 % at 10 %. */
export function passenderSchluessel(key: SteuerschluesselKey | '', art: BuchungArt, schluessel: readonly Steuerschluessel[]): SteuerschluesselKey | '' {
  const alt = schluesselVon(schluessel, key)
  if (!alt) return key === '' ? '' : standardSchluessel(art, schluessel)
  if (alt.art === art) return key
  return schluessel.find((entry) => entry.art === art && entry.satzProzent === alt.satzProzent && entry.key !== 'RC')?.key ?? standardSchluessel(art, schluessel)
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
    ursprung: null,
  }
}

/** What the form shows for a Buchung: amounts as gross, the tax marked as typed when it differs from the calculated one. */
export function zuWerte(eingabe: BuchungEingabe, stammdaten: PrototypStammdaten): BuchungWerte {
  const partner = stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)
  const positionen = eingabe.positionen.map(
    (position, index): PositionWerte => ({
      bezeichnung: position.bezeichnung,
      kategorieId: position.kategorieId,
      steuerschluessel: position.steuerschluessel,
      betrag: position.brutto,
      ust: position.ust,
      ustManuell: toCents(position.ust) !== toCents(ausBrutto(position.brutto, schluesselVon(stammdaten.steuerschluessel, position.steuerschluessel)?.satzProzent ?? 0).ust),
      privatanteilProzent: position.privatanteilProzent ?? null,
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
 * The BuchungEingabe from checked form values. What the form does not show (Herkunft, Beleg,
 * Storno reference) comes from `basis`. An empty Bezeichnung takes the name of the Kategorie, as
 * the field says; a private share only counts for expenses.
 */
export function zuEingabe(werte: BuchungWerte, basis: BuchungEingabe, stammdaten: PrototypStammdaten): BuchungEingabe {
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
    positionen: werte.positionen.map((position) => {
      const betraege = betraegeVon(position, werte.betragsart, stammdaten.steuerschluessel) ?? { netto: 0, ust: 0, brutto: 0 }
      const privat = werte.art === 'Ausgabe' && position.privatanteilProzent ? position.privatanteilProzent : undefined
      return {
        bezeichnung: position.bezeichnung.trim() || (kategorieVon(stammdaten.kategorien, position.kategorieId)?.name ?? ''),
        kategorieId: position.kategorieId,
        // The schema guarantees a key; '' never reaches here.
        steuerschluessel: (position.steuerschluessel || standardSchluessel(werte.art, stammdaten.steuerschluessel)) as SteuerschluesselKey,
        ...betraege,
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
      .refine((anteil) => anteil === null || (anteil >= 0 && anteil <= 100), 'Der Privatanteil liegt zwischen 0 und 100 %.'),
    ursprung: z.number().nullable(),
  })

  return z.object({
    art: z.enum(['Einnahme', 'Ausgabe']),
    partnerName: z.string().superRefine((name, context) => {
      if (name.trim() === '') context.addIssue({ code: 'custom', message: 'Bitte den Geschäftspartner eintippen und aus der Liste wählen.' })
      else if (!findePartner(partner, name))
        context.addIssue({
          code: 'custom',
          message: `„${name.trim()}“ ist kein bekannter Partner. Bitte einen aus der Liste wählen (Pfeil nach unten); neue Partner lassen sich im Entwurf noch nicht anlegen.`,
        })
    }),
    belegnummer: z.string().trim().min(1, 'Bitte die Belegnummer eintragen, wie sie auf dem Beleg steht.'),
    belegdatum: z.string().regex(iso, 'Bitte das Belegdatum eintragen.'),
    leistungsdatum: z.string().refine((datum) => datum === '' || iso.test(datum), 'Bitte ein vollständiges Datum eintragen oder das Feld leeren.'),
    zahlungsdatum: z.string().refine((datum) => datum === '' || iso.test(datum), 'Bitte ein vollständiges Datum eintragen oder das Feld leeren.'),
    zahlungsweg: z.enum(['Bank', 'Bar', 'PrivatAusgelegt']),
    anlageId: z.string(),
    begruendung: z.string(),
    betragsart: z.enum(['brutto', 'netto']),
    positionen: z.array(position).min(1, 'Eine Buchung braucht mindestens eine Position.'),
  })
}
