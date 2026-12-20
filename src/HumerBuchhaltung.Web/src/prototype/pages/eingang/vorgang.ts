import { Camera, FileSpreadsheet, Landmark, Mail, MessagesSquare, PenLine, ScanText, Upload, type LucideIcon } from 'lucide-react'
import { z } from 'zod'
import type { DuplicateHint } from '../../../api/belege.ts'
import type { BuchungEingabe, BuchungView, Herkunft } from '../../../api/buchungen.ts'
import { ApiError } from '../../../api/client.ts'
import type { BetragsEingabe, PositionsBetraege } from '../../../api/regelwerke.ts'
import { abgelehnteVorschlaege, type VorschlagView } from '../../../api/vorschlaege.ts'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { toCents } from '../../calc.ts'

// Rules of the Eingang screen that are not calculations: which Vorschläge need a person's look,
// which are alike, in which order they are offered, and the small correction a person can make
// before confirming. Every amount comes from the server: a changed gross amount is split by
// POST /api/regelwerke/{jahr}/betraege, as in the Buchung form.

/** Where a Vorschlag came from, as a person says it. */
export const herkuenfte: Record<Herkunft, { label: string; kurz: string; icon: LucideIcon }> = {
  Uebernahme: { label: 'aus der Übernahme', kurz: 'Übernahme', icon: FileSpreadsheet },
  Erkennung: { label: 'vom Beleg erkannt', kurz: 'Belegerkennung', icon: ScanText },
  Assistent: { label: 'vom Assistenten vorgeschlagen', kurz: 'Assistent', icon: MessagesSquare },
  Email: { label: 'aus einer E-Mail', kurz: 'E-Mail', icon: Mail },
  Bank: { label: 'vom Bankkonto', kurz: 'Bankkonto', icon: Landmark },
  Upload: { label: 'hochgeladen', kurz: 'Hochgeladen', icon: Upload },
  Foto: { label: 'als Foto vom Handy', kurz: 'Foto', icon: Camera },
  Manuell: { label: 'von Hand', kurz: 'Von Hand', icon: PenLine },
  Erzeugt: { label: 'von der Anwendung erstellt', kurz: 'Anwendung', icon: FileSpreadsheet },
}

/** How the Eingang names a Vorschlag: what its first position is for, and how many more there are. */
export function titelVon(vorschlag: VorschlagView): string {
  const [erste, ...weitere] = vorschlag.buchung.positionen
  const was = erste?.bezeichnung ?? erste?.kategorieName ?? `${vorschlag.buchung.art} ${vorschlag.buchung.belegnummer}`
  return weitere.length === 0 ? was : `${was} und ${weitere.length === 1 ? 'eine weitere Position' : `${weitere.length} weitere Positionen`}`
}

/**
 * Whether a person should look at a Vorschlag before it is booked: it may be the same document as
 * an existing Buchung, it breaks a rule of its year as it is, or it falls into a reported period –
 * also an Ausgabe whose Vorsteuer is caught up in the open period: it counts elsewhere than its date
 * says, which a person should see once. Such Vorschläge are never confirmed in a bulk action unless
 * the person includes them explicitly.
 */
export function brauchtBlick(vorschlag: VorschlagView): boolean {
  // Notes of an import (a Storno link, a date outside the workbook's quarter) are read before confirming, never in bulk.
  return (
    vorschlag.dubletten.length > 0 ||
    vorschlag.regelverstoesse.length > 0 ||
    vorschlag.buchung.gesperrt ||
    vorschlag.buchung.nachgeholtIn !== null ||
    (vorschlag.hinweise ?? []).length > 0
  )
}

/** „Das 3. Quartal 2026 ist gemeldet. Die Vorsteuer zählt im 4. Quartal 2026, dem nächsten noch nicht gemeldeten Zeitraum.“ */
export function nachgeholtText(buchung: BuchungView): string {
  return `Das ${buchung.nachgeholtAus ?? 'Quartal'} ist gemeldet. Die Vorsteuer zählt im ${buchung.nachgeholtIn ?? ''}, dem nächsten noch nicht gemeldeten Zeitraum.`
}

/** Why a Vorschlag cannot be confirmed into its reported period, by its Art. */
export function gesperrtText(buchung: BuchungView): string {
  return buchung.art === 'Einnahme'
    ? `Gehört in den schon gemeldeten Zeitraum „${buchung.gemeldetIn ?? ''}“; eine Einnahme kommt dort nur als Nachtrag hinein.`
    : `Gehört in den schon gemeldeten Zeitraum „${buchung.gemeldetIn ?? ''}“ und lässt sich nicht nachholen (sie verringert die Vorsteuer, schafft Steuer, oder im Jahr ist kein Zeitraum mehr offen); die Ausgabe kommt dort nur als Nachtrag hinein.`
}

/**
 * Alike: the same kind of Buchung from the same partner, with the same Kategorien and Steuerschlüssel
 * – such as the monthly credit notes of two meters. Then only the amounts and dates differ, which the
 * person compares in the list; they can be confirmed together.
 */
export function artVon(buchung: BuchungView): string {
  const menge = (werte: readonly string[]) => [...new Set(werte)].sort().join(',')
  return [
    buchung.art,
    buchung.geschaeftspartnerId,
    menge(buchung.positionen.map((position) => position.kategorieId)),
    menge(buchung.positionen.map((position) => position.steuerschluessel)),
  ].join('|')
}

/** The other open Vorschläge alike to this one, itself included; empty when it has none or needs a look itself. */
export function gleichartige(order: readonly VorschlagView[], vorschlag: VorschlagView): VorschlagView[] {
  if (brauchtBlick(vorschlag)) return []
  const art = artVon(vorschlag.buchung)
  const gruppe = order.filter((other) => !brauchtBlick(other) && artVon(other.buchung) === art)
  return gruppe.length > 1 ? gruppe : []
}

/**
 * The order the Eingang offers the open Vorschläge in: those without anything to look at first, so
 * that they are done with a key press each, then those that need a look. Alike ones stand next to
 * each other. Within that, the newest first (by the day that decides the period), as in the accepted
 * prototype; the same day keeps the order of the server. The order does not depend on how many are
 * left, so confirming one never shuffles the others.
 */
export function reihenfolge(offen: readonly VorschlagView[]): VorschlagView[] {
  const neueste = [...offen].sort((a, b) => b.buchung.stichtag.localeCompare(a.buchung.stichtag))
  const sortiert = [...neueste.filter((vorschlag) => !brauchtBlick(vorschlag)), ...neueste.filter(brauchtBlick)]
  const result: VorschlagView[] = []
  for (const vorschlag of sortiert) {
    if (result.includes(vorschlag)) continue
    result.push(vorschlag)
    if (brauchtBlick(vorschlag)) continue
    const art = artVon(vorschlag.buchung)
    result.push(...sortiert.filter((other) => other !== vorschlag && !brauchtBlick(other) && artVon(other.buchung) === art))
  }
  return result
}

/** The Vorschlag to show after `erledigt` were done: the next one below the current, else the first left. */
export function naechster(order: readonly VorschlagView[], aktuellId: string | undefined, erledigt: readonly string[]): VorschlagView | undefined {
  const uebrig = (list: readonly VorschlagView[]) => list.filter((vorschlag) => !erledigt.includes(vorschlag.buchung.id))
  const index = order.findIndex((vorschlag) => vorschlag.buchung.id === aktuellId)
  return uebrig(order.slice(index + 1))[0] ?? uebrig(order)[0]
}

/** The gross total of a Buchung as on the Beleg, added in cents. */
export function bruttoVon(positionen: readonly { brutto: number }[]): number {
  return positionen.reduce((summe, position) => summe + toCents(position.brutto), 0) / 100
}

/** The year whose rule set splits the amounts of a Vorschlag: the year of its Stichtag. */
export function regelJahrVon(vorschlag: VorschlagView): number {
  return Number(vorschlag.buchung.stichtag.slice(0, 4))
}

/** The hints in one line each, for the list and the selection. */
export function hinweisTexte(vorschlag: VorschlagView): string[] {
  const buchung = vorschlag.buchung
  return [
    ...(buchung.nachgeholtIn ? [nachgeholtText(buchung)] : []),
    ...(buchung.gesperrt ? [gesperrtText(buchung)] : []),
    ...vorschlag.regelverstoesse,
    ...vorschlag.dubletten.map((hint) => dublettenText(hint)),
  ]
}

export function dublettenText(hint: DuplicateHint): string {
  const wer = hint.status === 'Vorschlag' ? 'ein anderer Vorschlag im Eingang' : 'eine Buchung'
  // The reasons of the rule (docs/DOPPELTE.md) where the server sends them; an older answer knows only two.
  if (hint.gruende && hint.gruende.length > 0) {
    const stand = hint.status === 'Vorschlag' || hint.hatBeleg === undefined ? '' : `, ${hint.hatBeleg ? 'mit Beleg' : 'ohne Beleg'}${hint.hatBankzeile ? ' und Bankzeile' : ''}`
    return `Mögliche Dublette: Es gibt schon ${wer} ${hint.belegnummer} über ${formatEuro(hint.brutto)} vom ${formatDate(hint.belegdatum)}${stand} – ${hint.gruende.map((grund) => grund.text).join(', ')}.`
  }
  return hint.reasons.includes('SamePartnerAndBelegnummer')
    ? `Mögliche Dublette: Zu diesem Partner gibt es schon ${wer} mit der Belegnummer ${hint.belegnummer}.`
    : `Mögliche Dublette: Am ${formatDate(hint.belegdatum)} gibt es schon ${wer} über ${formatEuro(hint.brutto)} (${hint.belegnummer}).`
}

// --- Correction before confirming ----------------------------------------------------------------

/**
 * What a person can correct right in the Eingang: Belegnummer, dates, and per position the Kategorie
 * and the gross amount as printed. Anything else goes through the full form.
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

export function korrekturAus(buchung: BuchungView): Korrektur {
  return {
    belegnummer: buchung.belegnummer,
    belegdatum: buchung.belegdatum,
    leistungsdatum: buchung.leistungsdatum ?? '',
    positionen: buchung.positionen.map((position) => ({ kategorieId: position.kategorieId, brutto: position.brutto })),
  }
}

function gleicherBetrag(a: number | null | undefined, b: number): boolean {
  return a !== null && a !== undefined && toCents(a) === toCents(b)
}

/**
 * What the server is asked to split for a correction: every position by its gross amount; one
 * whose gross amount is unchanged keeps the tax printed on the Beleg, a changed one is split by the
 * rate of its Steuerschlüssel. The answer gives the total as well.
 */
export function betragsAnfrage(buchung: BuchungView, korrektur: Korrektur): BetragsEingabe[] {
  return buchung.positionen.map((position, index) => {
    const brutto = korrektur.positionen[index]?.brutto
    if (brutto === null || brutto === undefined) return { steuerschluessel: position.steuerschluessel, betragsart: 'Brutto' }
    return gleicherBetrag(brutto, position.brutto)
      ? { steuerschluessel: position.steuerschluessel, betragsart: 'Brutto', betrag: position.brutto, umsatzsteuer: position.umsatzsteuer }
      : { steuerschluessel: position.steuerschluessel, betragsart: 'Brutto', betrag: brutto }
  })
}

/**
 * The Buchung to confirm with the correction applied, as the server takes it. An unchanged gross
 * amount keeps net and tax as printed; a changed one takes the split the server calculated
 * (`betraege`, answer to {@link betragsAnfrage}). Undefined while incomplete or not yet split.
 */
export function eingabeMitKorrektur(
  buchung: BuchungView,
  korrektur: Korrektur,
  betraege: readonly (PositionsBetraege | null)[] | undefined,
): BuchungEingabe | undefined {
  const geprueft = korrekturSchema.safeParse(korrektur)
  if (!geprueft.success) return undefined
  const werte = geprueft.data
  const positionen = []
  for (const [index, position] of buchung.positionen.entries()) {
    const neu = werte.positionen[index]
    const geteilt = neu && !gleicherBetrag(neu.brutto, position.brutto) ? betraege?.[index] : undefined
    if (neu && !gleicherBetrag(neu.brutto, position.brutto) && !geteilt) return undefined
    positionen.push({
      bezeichnung: position.bezeichnung ?? undefined,
      kategorieId: neu?.kategorieId ?? position.kategorieId,
      steuerschluessel: position.steuerschluessel,
      netto: geteilt?.netto ?? position.netto,
      umsatzsteuer: geteilt?.umsatzsteuer ?? position.umsatzsteuer,
      brutto: geteilt?.brutto ?? position.brutto,
      privatanteilProzent: position.privatanteilProzent ?? undefined,
    })
  }
  return {
    art: buchung.art,
    geschaeftspartnerId: buchung.geschaeftspartnerId,
    belegnummer: werte.belegnummer.trim(),
    belegdatum: werte.belegdatum,
    leistungsdatum: werte.leistungsdatum === '' ? undefined : werte.leistungsdatum,
    zahlungsdatum: buchung.zahlungsdatum ?? undefined,
    zahlungsweg: buchung.zahlungsweg,
    technischeAnlageId: buchung.technischeAnlageId ?? undefined,
    begruendung: buchung.begruendung ?? undefined,
    positionen,
  }
}

// --- Refusals -------------------------------------------------------------------------------------

/** A refusal of the server, kept at the Vorschlag (or the selection) it belongs to. */
export interface Fehler {
  status: number
  message: string
  /** Sentences per field, for a refused correction. */
  details: string[]
  /** The Vorschläge it is about: with several selected, every one that stopped them all. */
  vorschlagIds: readonly string[]
  /** The same business case seems booked already (for the first Vorschlag named); the person decides in `SchonGebucht`. */
  doppelt: boolean
}

export function alsFehler(error: unknown): Fehler {
  if (!(error instanceof ApiError)) {
    return { status: 0, message: 'Das hat nicht geklappt. Bitte noch einmal versuchen.', details: [], vorschlagIds: [], doppelt: false }
  }
  const vorschlagIds = abgelehnteVorschlaege(error)
  const felder = Object.entries(error.fieldErrors).filter(([key]) => !key.startsWith('vorschlaege.') && key !== 'trotzdemSpeichern')
  let details = [...new Set(felder.flatMap(([, saetze]) => saetze))].filter((satz) => satz !== error.message)
  // With several refused, the sentences stand per Vorschlag, not per field.
  if (details.length === 0 && error.status === 400) {
    details = [...new Set(vorschlagIds.flatMap((id) => error.fieldErrors[`vorschlaege.${id}`] ?? []))]
  }
  const doppelt = 'trotzdemSpeichern' in error.fieldErrors || (error.status === 409 && Array.isArray(error.extensions.doppelte) && error.extensions.doppelte.length > 0)
  return { status: error.status, message: error.message, details, vorschlagIds, doppelt }
}
