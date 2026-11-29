import { Camera, Landmark, Mail, Upload, type LucideIcon } from 'lucide-react'
import { z } from 'zod'
import { ApiError } from '../../../api/client.ts'
import { betraegeAusBrutto, summeBuchung, toCents, type Betraege } from '../../calc.ts'
import type { Beleg, Buchung, BuchungEingabe, Eingangsvorgang, ErkanntesFeldKey, Quelle, Sicherheit, Zahlungsweg } from '../../model.ts'

// Rules of the Eingang screen that are not calculations: in which order the waiting Vorgänge
// are offered, which of them need a person's look, and the small correction a person can make
// before confirming. Every amount still comes from calc.ts.

/** Where a Vorgang came from, as a person says it. */
export const quellen: Record<Quelle, { label: string; kurz: string; icon: LucideIcon }> = {
  Email: { label: 'aus einer E-Mail', kurz: 'E-Mail', icon: Mail },
  Bank: { label: 'vom Bankkonto', kurz: 'Bankkonto', icon: Landmark },
  Upload: { label: 'hochgeladen', kurz: 'Hochgeladen', icon: Upload },
  Foto: { label: 'als Foto vom Handy', kurz: 'Foto', icon: Camera },
}

export const zahlungswege: Record<Zahlungsweg, string> = {
  Bank: 'Über das Bankkonto',
  Bar: 'Bar bezahlt',
  PrivatAusgelegt: 'Privat ausgelegt',
}

/**
 * Whether a person should look at a Vorgang before it is booked: the recognition was not sure,
 * or it left a hint. Such Vorgänge are never confirmed in a bulk action unless the person
 * explicitly includes them after reading the hints.
 */
export function brauchtBlick(vorgang: Eingangsvorgang): boolean {
  return vorgang.sicherheit !== 'Hoch' || vorgang.hinweise.length > 0
}

/**
 * The order the Eingang offers the open Vorgänge in: the surely recognised ones first, so that
 * they are done with a key press each, then those that need a look. Alike Vorgänge (same
 * `gruppe`) stand next to each other. Within that, the order of the store (newest first) stays.
 */
export function reihenfolge(offen: readonly Eingangsvorgang[]): Eingangsvorgang[] {
  const sortiert = [...offen.filter((vorgang) => !brauchtBlick(vorgang)), ...offen.filter(brauchtBlick)]
  const result: Eingangsvorgang[] = []
  for (const vorgang of sortiert) {
    if (result.includes(vorgang)) continue
    result.push(vorgang)
    if (vorgang.gruppe) {
      result.push(...sortiert.filter((other) => other !== vorgang && other.gruppe === vorgang.gruppe && brauchtBlick(other) === brauchtBlick(vorgang)))
    }
  }
  return result
}

/** The Vorgang to show after `erledigt` were done: the next one below the current, else the first left. */
export function naechster(order: readonly Eingangsvorgang[], aktuellId: string | undefined, erledigt: readonly string[]): Eingangsvorgang | undefined {
  const uebrig = (list: readonly Eingangsvorgang[]) => list.filter((vorgang) => !erledigt.includes(vorgang.id))
  const index = order.findIndex((vorgang) => vorgang.id === aktuellId)
  return uebrig(order.slice(index + 1))[0] ?? uebrig(order)[0]
}

/** The other open Vorgänge alike to this one, itself included; empty when it has none. */
export function gleichartige(order: readonly Eingangsvorgang[], vorgang: Eingangsvorgang): Eingangsvorgang[] {
  if (!vorgang.gruppe) return []
  const gruppe = order.filter((other) => other.gruppe === vorgang.gruppe)
  return gruppe.length > 1 ? gruppe : []
}

/**
 * A Buchung already booked from the same document (same partner and Belegnummer), which makes
 * the Vorgang a likely duplicate. Storno Buchungen do not count.
 */
export function bestehendeBuchung(vorschlag: BuchungEingabe, buchungen: readonly Buchung[]): Buchung | undefined {
  if (vorschlag.belegnummer.trim() === '') return undefined
  return buchungen.find((buchung) => !buchung.stornoVonId && buchung.partnerId === vorschlag.partnerId && buchung.belegnummer === vorschlag.belegnummer)
}

/**
 * calc.summeBuchung for a Buchung not yet booked. It asks for positions with IDs, which a
 * proposal does not have yet; the sum does not depend on them.
 */
export function summeEingabe(eingabe: Pick<BuchungEingabe, 'positionen'>): Betraege {
  return summeBuchung({ positionen: eingabe.positionen.map((position, index) => ({ ...position, id: String(index) })) })
}

const rang: Record<Sicherheit, number> = { Hoch: 0, Mittel: 1, Niedrig: 2 }

/** How sure the recognition was about the fields a person can correct here; Hoch when it read nothing. */
export function feldSicherheit(beleg: Beleg | undefined): Record<'belegnummer' | 'belegdatum' | 'leistungsdatum' | 'betrag', Sicherheit> {
  const von = (...felder: ErkanntesFeldKey[]): Sicherheit =>
    (beleg?.erkannteFelder ?? [])
      .filter((feld) => felder.includes(feld.feld))
      .reduce<Sicherheit>((schlechteste, feld) => (rang[feld.sicherheit] > rang[schlechteste] ? feld.sicherheit : schlechteste), 'Hoch')
  return {
    belegnummer: von('belegnummer'),
    belegdatum: von('belegdatum'),
    leistungsdatum: von('leistungsdatum'),
    betrag: von('netto', 'ust', 'brutto'),
  }
}

// --- Correction before confirming ----------------------------------------------------------------

/**
 * What a person can correct right in the Eingang: what recognition typically misreads. Per
 * position the Kategorie and the gross amount as printed; net and tax follow from calc.ts.
 */
export const korrekturSchema = z.object({
  belegnummer: z.string().trim().min(1, 'Bitte die Belegnummer eintragen, wie sie auf dem Beleg steht.'),
  belegdatum: z.string().regex(/^\d{4}-\d{2}-\d{2}$/, 'Bitte das Belegdatum eintragen.'),
  /** Empty when the document names no day of service. */
  leistungsdatum: z.string().regex(/^(\d{4}-\d{2}-\d{2})?$/, 'Bitte ein gültiges Datum eintragen oder das Feld leeren.'),
  positionen: z.array(
    z.object({
      kategorieId: z.string().min(1, 'Bitte eine Kategorie wählen.'),
      brutto: z
        .number()
        .nullable()
        .refine((value) => value !== null, 'Bitte den Bruttobetrag eintragen, wie er auf dem Beleg steht.'),
    }),
  ),
})

/** As typed: an amount is null while its field is empty. */
export type Korrektur = z.input<typeof korrekturSchema>
/** As checked: every amount is there. */
export type GepruefteKorrektur = z.output<typeof korrekturSchema>

export function korrekturAus(vorschlag: BuchungEingabe): Korrektur {
  return {
    belegnummer: vorschlag.belegnummer,
    belegdatum: vorschlag.belegdatum,
    leistungsdatum: vorschlag.leistungsdatum ?? '',
    positionen: vorschlag.positionen.map((position) => ({ kategorieId: position.kategorieId, brutto: position.brutto })),
  }
}

/**
 * The proposal with the correction applied. An unchanged gross amount keeps net and tax as
 * printed; a changed one is split again by calc.betraegeAusBrutto. Undefined while incomplete.
 */
export function eingabeMitKorrektur(vorschlag: BuchungEingabe, korrektur: Korrektur): BuchungEingabe | undefined {
  const geprueft = korrekturSchema.safeParse(korrektur)
  if (!geprueft.success) return undefined
  const werte = geprueft.data
  return {
    ...vorschlag,
    belegnummer: werte.belegnummer.trim(),
    belegdatum: werte.belegdatum,
    leistungsdatum: werte.leistungsdatum === '' ? undefined : werte.leistungsdatum,
    positionen: vorschlag.positionen.map((position, index) => {
      const neu = werte.positionen[index]
      if (!neu) return position
      const betraege = toCents(neu.brutto) === toCents(position.brutto) ? {} : betraegeAusBrutto(neu.brutto, position.steuerschluessel)
      return { ...position, kategorieId: neu.kategorieId, ...betraege }
    }),
  }
}

// --- Refusals -------------------------------------------------------------------------------------

/** A refusal of the store, kept at the Vorgang (or the selection) it belongs to. */
export interface Fehler {
  status: number
  message: string
  /** Field errors in words, for a refused correction. */
  details: string[]
}

export function alsFehler(error: unknown): Fehler {
  if (error instanceof ApiError) {
    return { status: error.status, message: error.message, details: Object.values(error.fieldErrors).flat() }
  }
  return { status: 0, message: 'Das hat nicht geklappt. Bitte noch einmal versuchen.', details: [] }
}
