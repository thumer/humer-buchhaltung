import type {
  AfaJahr,
  Beleg,
  BelegStatus,
  Buchung,
  BuchungEingabe,
  BuchungVerweis,
  Eingangsvorgang,
  Einzelposten,
  FehlendeBuchung,
  Frist,
  IsoDate,
  KennzahlNummer,
  Kategorie,
  Meldezeitraum,
  OffenePunkte,
  Partner,
  Position,
  PositionEingabe,
  SteuerschluesselKey,
  UvaAuswertung,
  UvaKennzahl,
  Vorlage,
  VorlagenStand,
  Wirtschaftsgut,
} from './model.ts'
import { kennzahlen, steuerschluesselVon } from './regelwerk.ts'

// The few calculations the prototype screens need. This is a STAND-IN for the Fachkern that
// stage 1 builds and tests in C# (AGENTS.md: "Steuerbeträge rechnet der Fachkern"); nothing here
// is checked against real cases. It exists so that every screen gets the same number from the
// same function: the open items on Start and in the Eingang, a UVA figure and the list behind it.
//
// Money: euros with two decimals come in and go out (as the API sends them); in between
// everything is whole cents. Rounding is per position, half away from zero, and sums are made
// of rounded positions (AGENTS.md "Geld und Rundung").

// --- Money --------------------------------------------------------------------------------------

/** Commercial rounding: half away from zero, also for the negative amounts of a Storno. */
function roundHalfAwayFromZero(value: number): number {
  return Math.sign(value) * Math.round(Math.abs(value))
}

/** 12.34 → 1234. Removes the binary rest a euro amount may carry. */
export function toCents(euro: number): number {
  return roundHalfAwayFromZero(euro * 100)
}

export function toEuro(cents: number): number {
  return cents / 100
}

/** Sum of euro amounts, added as cents. */
export function sumEuro(values: readonly number[]): number {
  return toEuro(values.reduce((total, value) => total + toCents(value), 0))
}

/** `percent` of an amount in cents, rounded to the cent. */
function percentOfCents(cents: number, percent: number): number {
  return roundHalfAwayFromZero((cents * percent) / 100)
}

// --- Positions and Buchungen --------------------------------------------------------------------

export interface Betraege {
  netto: number
  ust: number
  brutto: number
}

/** Calculated tax and gross for a net amount. A proposal: the amount on the Beleg counts. */
export function betraegeAusNetto(netto: number, key: SteuerschluesselKey): Betraege {
  const nettoCents = toCents(netto)
  const ustCents = percentOfCents(nettoCents, steuerschluesselVon(key).satzProzent)
  return { netto: toEuro(nettoCents), ust: toEuro(ustCents), brutto: toEuro(nettoCents + ustCents) }
}

/** Net and tax for a gross amount, for receipts that only show the total. */
export function betraegeAusBrutto(brutto: number, key: SteuerschluesselKey): Betraege {
  const bruttoCents = toCents(brutto)
  const satz = steuerschluesselVon(key).satzProzent
  const nettoCents = roundHalfAwayFromZero((bruttoCents * 100) / (100 + satz))
  return { netto: toEuro(nettoCents), ust: toEuro(bruttoCents - nettoCents), brutto: toEuro(bruttoCents) }
}

/** Whether Netto + USt = Brutto to the cent. */
export function positionStimmt(position: Pick<Position, 'netto' | 'ust' | 'brutto'>): boolean {
  return toCents(position.netto) + toCents(position.ust) === toCents(position.brutto)
}

/** Netto, USt and Brutto of several amounts (positions, or what a form holds), added as cents. */
export function summeBetraege(betraege: readonly Betraege[]): Betraege {
  return {
    netto: sumEuro(betraege.map((entry) => entry.netto)),
    ust: sumEuro(betraege.map((entry) => entry.ust)),
    brutto: sumEuro(betraege.map((entry) => entry.brutto)),
  }
}

/** Sums of all positions of a Buchung, booked or only entered. */
export function summeBuchung(buchung: { positionen: readonly Betraege[] }): Betraege {
  return summeBetraege(buchung.positionen)
}

/** Sums of all positions of several Buchungen, for the foot of a list. */
export function summeBuchungen(buchungen: readonly { positionen: readonly Betraege[] }[]): Betraege {
  return summeBetraege(buchungen.flatMap((buchung) => buchung.positionen))
}

/** The business part of an amount of which `privatProzent` is private, rounded to the cent. */
export function betrieblicherAnteil(betrag: number, privatProzent: number): number {
  return toEuro(percentOfCents(toCents(betrag), 100 - privatProzent))
}

/** The Vorsteuer of an expense position that can be claimed back: without the private share. */
export function abziehbareVorsteuer(position: PositionEingabe): number {
  if (steuerschluesselVon(position.steuerschluessel).kennzahl !== '060') return 0
  return betrieblicherAnteil(position.ust, position.privatanteilProzent ?? 0)
}

/** Whether a Buchung still lacks its Beleg. A Storno needs none: it refers to the original's. */
export function fehltBeleg(buchung: Pick<Buchung, 'belegId' | 'stornoVonId'>): boolean {
  return !buchung.belegId && !buchung.stornoVonId
}

/**
 * The day that decides period and year of a Buchung. Provisional: the day of the service,
 * otherwise the date of the Beleg. Whether the business taxes by agreed or by received payment
 * (Soll- or Istbesteuerung) is decided by the rule set of stage 1.
 */
export function stichtag(buchung: Pick<Buchung, 'leistungsdatum' | 'belegdatum'>): IsoDate {
  return buchung.leistungsdatum ?? buchung.belegdatum
}

export function buchungenImJahr<T extends Pick<Buchung, 'leistungsdatum' | 'belegdatum'>>(buchungen: readonly T[], jahr: number): T[] {
  return buchungen.filter((buchung) => jahrVon(stichtag(buchung)) === jahr)
}

/** The Storno that cancels this Buchung, if there is one. */
export function stornoZu(buchung: Pick<Buchung, 'id'>, alle: readonly Buchung[]): Buchung | undefined {
  return alle.find((other) => other.stornoVonId === buchung.id)
}

/**
 * A Buchung booked from the same document: the same partner and Belegnummer, neither a Storno
 * nor cancelled. Booking the document again would count it twice.
 */
export function bestehendeBuchung(eingabe: Pick<BuchungEingabe, 'partnerId' | 'belegnummer'>, buchungen: readonly Buchung[]): Buchung | undefined {
  const nummer = eingabe.belegnummer.trim()
  if (nummer === '') return undefined
  return buchungen.find(
    (buchung) => !buchung.stornoVonId && buchung.partnerId === eingabe.partnerId && buchung.belegnummer.trim() === nummer && !stornoZu(buchung, buchungen),
  )
}

/** How a Buchung is named from elsewhere: a Storno and its original, a duplicate in the Eingang. */
export function verweisAuf(buchung: Buchung): BuchungVerweis {
  return { id: buchung.id, belegnummer: buchung.belegnummer, datum: stichtag(buchung) }
}

/**
 * The Storno of a Buchung: the same positions with negated amounts. It is a Buchung of its own,
 * dated on the day of the Storno so that it lands in the open period; the original, possibly
 * already reported, stays untouched (AGENTS.md: "Gemeldetes bleibt stehen").
 */
export function stornoEingabe(original: Buchung, datum: IsoDate, begruendung?: string): BuchungEingabe {
  return {
    art: original.art,
    partnerId: original.partnerId,
    belegnummer: original.belegnummer,
    belegdatum: datum,
    leistungsdatum: datum,
    zahlungsweg: original.zahlungsweg,
    anlageId: original.anlageId,
    begruendung,
    stornoVonId: original.id,
    herkunft: 'Manuell',
    positionen: original.positionen.map((position) => ({
      bezeichnung: position.bezeichnung,
      kategorieId: position.kategorieId,
      steuerschluessel: position.steuerschluessel,
      privatanteilProzent: position.privatanteilProzent,
      netto: -position.netto,
      ust: -position.ust,
      brutto: -position.brutto,
    })),
  }
}

/**
 * Checks what a person entered. Field errors carry German sentences that say what to do;
 * the keys follow the form fields (`positionen.0.brutto`).
 */
export function pruefeEingabe(eingabe: BuchungEingabe, partner: readonly Partner[], kategorien: readonly Kategorie[]): Record<string, string[]> {
  const errors: Record<string, string[]> = {}
  const add = (field: string, message: string) => (errors[field] ??= []).push(message)

  if (!partner.some((entry) => entry.id === eingabe.partnerId)) add('partnerId', 'Bitte einen Geschäftspartner wählen.')
  if (eingabe.belegnummer.trim() === '') add('belegnummer', 'Bitte die Belegnummer eintragen, wie sie auf dem Beleg steht.')
  if (!isIsoDate(eingabe.belegdatum)) add('belegdatum', 'Bitte das Belegdatum eintragen.')
  if (eingabe.positionen.length === 0) add('positionen', 'Eine Buchung braucht mindestens eine Position.')

  eingabe.positionen.forEach((position, index) => {
    const field = (name: string) => `positionen.${index}.${name}`
    const kategorie = kategorien.find((entry) => entry.id === position.kategorieId)
    if (!kategorie) add(field('kategorieId'), 'Bitte eine Kategorie wählen.')
    else if (kategorie.nichtAnsetzbar) add(field('kategorieId'), `„${kategorie.name}“ wird in diesen Büchern nicht erfasst. Bitte die Position entfernen oder eine andere Kategorie wählen.`)
    else if (kategorie.art !== eingabe.art) add(field('kategorieId'), `„${kategorie.name}“ ist eine Kategorie für ${kategorie.art === 'Einnahme' ? 'Einnahmen' : 'Ausgaben'}.`)
    if (steuerschluesselVon(position.steuerschluessel).art !== eingabe.art) add(field('steuerschluessel'), 'Dieser Steuerschlüssel passt nicht zur Art der Buchung.')
    if (!positionStimmt(position)) add(field('brutto'), 'Netto und Umsatzsteuer ergeben nicht den Bruttobetrag.')
    const privat = position.privatanteilProzent
    if (privat !== undefined && (privat < 0 || privat > 100)) add(field('privatanteilProzent'), 'Der Privatanteil liegt zwischen 0 und 100 %.')
  })

  return errors
}

// --- Einzelposten -------------------------------------------------------------------------------

/**
 * The items behind a sum. `betragVon` says what a position adds to the sum, or undefined when
 * it does not belong to it. The sum of the result is the sum shown: both come from here.
 */
export function einzelposten(
  buchungen: readonly Buchung[],
  partner: readonly Partner[],
  betragVon: (buchung: Buchung, position: Position) => number | undefined,
): Einzelposten[] {
  const names = new Map(partner.map((entry) => [entry.id, entry.name]))
  return buchungen
    .flatMap((buchung) =>
      buchung.positionen.flatMap((position) => {
        const betrag = betragVon(buchung, position)
        return betrag === undefined
          ? []
          : [
              {
                buchungId: buchung.id,
                positionId: position.id,
                datum: stichtag(buchung),
                belegnummer: buchung.belegnummer,
                partnerName: names.get(buchung.partnerId) ?? 'Unbekannt',
                bezeichnung: position.bezeichnung,
                betrag,
              },
            ]
      }),
    )
    .sort((a, b) => a.datum.localeCompare(b.datum) || a.belegnummer.localeCompare(b.belegnummer))
}

export function summeEinzelposten(posten: readonly Einzelposten[]): number {
  return sumEuro(posten.map((entry) => entry.betrag))
}

// --- UVA ----------------------------------------------------------------------------------------

/** 15th of the second month after the end of the period: Q1 → 15.05., Q4 → 15.02. of the next year. */
export function uvaFaelligkeit(bis: IsoDate): IsoDate {
  const [year, month] = parts(bis)
  const due = new Date(Date.UTC(year, month - 1 + 2, 15))
  return due.toISOString().slice(0, 10)
}

export function quartalVon(date: IsoDate): 1 | 2 | 3 | 4 {
  return (Math.floor((parts(date)[1] - 1) / 3) + 1) as 1 | 2 | 3 | 4
}

export function meldezeitraumIdVon(date: IsoDate): string {
  return `${jahrVon(date)}-Q${quartalVon(date)}`
}

/** The four quarters of a year, before anything was reported. */
export function meldezeitraeumeDesJahres(jahr: number): Meldezeitraum[] {
  return ([1, 2, 3, 4] as const).map((quartal) => {
    const von = isoDay(jahr, quartal * 3 - 2, 1)
    const bis = lastDayOfMonth(jahr, quartal * 3)
    return { id: `${jahr}-Q${quartal}`, jahr, quartal, bezeichnung: `${quartal}. Quartal ${jahr}`, von, bis, status: 'Offen', faelligAm: uvaFaelligkeit(bis) }
  })
}

/**
 * The UVA figures of a period from its Buchungen, each with the positions behind it.
 * Taxes are the amounts per position as on the Beleg; 095 is tax minus Vorsteuer.
 */
export function uvaAuswertung(meldezeitraum: Meldezeitraum, buchungen: readonly Buchung[], partner: readonly Partner[]): UvaAuswertung {
  const imZeitraum = buchungen.filter(
    (buchung) => buchung.status !== 'Vorschlag' && inZeitraum(stichtag(buchung), meldezeitraum.von, meldezeitraum.bis),
  )
  const posten = (betragVon: (buchung: Buchung, position: Position) => number | undefined) => einzelposten(imZeitraum, partner, betragVon)
  const kennzahlVon = (position: Position) => steuerschluesselVon(position.steuerschluessel).kennzahl
  const einnahme = (kennzahl?: KennzahlNummer) => (buchung: Buchung, position: Position) =>
    buchung.art === 'Einnahme' && (kennzahl === undefined || kennzahlVon(position) === kennzahl) ? position.netto : undefined
  const steuerAuf = (kennzahl: KennzahlNummer) => (buchung: Buchung, position: Position) =>
    buchung.art === 'Einnahme' && kennzahlVon(position) === kennzahl ? position.ust : undefined

  const vorsteuerVon = (buchung: Buchung, position: Position) =>
    buchung.art === 'Ausgabe' && kennzahlVon(position) === '060' ? abziehbareVorsteuer(position) : undefined

  const steuer022 = posten(steuerAuf('022'))
  const steuer029 = posten(steuerAuf('029'))
  const vorsteuer = posten(vorsteuerVon)
  // Tax adds, Vorsteuer subtracts; one list, so that the items stay in date order.
  const zahllast = posten((buchung, position) => {
    const vorsteuerBetrag = vorsteuerVon(buchung, position)
    return vorsteuerBetrag === undefined ? (steuerAuf('022')(buchung, position) ?? steuerAuf('029')(buchung, position)) : -vorsteuerBetrag
  })

  const values: Record<KennzahlNummer, { posten: Einzelposten[]; steuerPosten?: Einzelposten[] }> = {
    '000': { posten: posten(einnahme()) },
    '021': { posten: posten(einnahme('021')) },
    '022': { posten: posten(einnahme('022')), steuerPosten: steuer022 },
    '029': { posten: posten(einnahme('029')), steuerPosten: steuer029 },
    '060': { posten: vorsteuer },
    '095': { posten: zahllast },
  }

  const result: UvaKennzahl[] = kennzahlen.map((definition) => {
    const { posten: items, steuerPosten } = values[definition.nummer]
    return {
      ...definition,
      betrag: summeEinzelposten(items),
      steuer: steuerPosten ? summeEinzelposten(steuerPosten) : undefined,
      posten: items,
      steuerPosten,
    }
  })
  const kz095 = summeEinzelposten(zahllast)
  return { meldezeitraum, kennzahlen: result, ergebnis: { art: kz095 >= 0 ? 'Zahllast' : 'Guthaben', betrag: Math.abs(kz095) } }
}

// --- Anlagen ------------------------------------------------------------------------------------

/**
 * Linear depreciation over the useful life. Put into operation in the second half of a year,
 * the first year gets half the yearly amount (Halbjahresregel) and the plan runs one year longer.
 * The last year takes whatever is left, so that the cent rests of rounding end at zero.
 */
export function afaPlan(wirtschaftsgut: Wirtschaftsgut): AfaJahr[] {
  const kosten = toCents(wirtschaftsgut.anschaffungskosten)
  const jahresAfa = roundHalfAwayFromZero(kosten / wirtschaftsgut.nutzungsdauerJahre)
  const start = jahrVon(wirtschaftsgut.inbetriebnahme)
  const halbjahr = halbjahresregel(wirtschaftsgut)
  const jahre = wirtschaftsgut.nutzungsdauerJahre + (halbjahr ? 1 : 0)

  const plan: AfaJahr[] = []
  let kumuliert = 0
  for (let index = 0; index < jahre && kumuliert < kosten; index++) {
    const regulaer = index === 0 && halbjahr ? roundHalfAwayFromZero(jahresAfa / 2) : jahresAfa
    const afa = index === jahre - 1 ? kosten - kumuliert : Math.min(regulaer, kosten - kumuliert)
    kumuliert += afa
    plan.push({ jahr: start + index, afa: toEuro(afa), kumuliert: toEuro(kumuliert), buchwertEnde: toEuro(kosten - kumuliert) })
  }
  return plan
}

/** Whether the first year counts only half: put into operation in the second half of the year (Halbjahresregel). */
export function halbjahresregel(wirtschaftsgut: Pick<Wirtschaftsgut, 'inbetriebnahme'>): boolean {
  return parts(wirtschaftsgut.inbetriebnahme)[1] > 6
}

/** One line of the asset register for a year. */
export interface AfaZeile {
  buchwertBeginn: number
  /** The purchase, in the year the Wirtschaftsgut was put into operation. */
  zugang: number
  afa: number
  buchwertEnde: number
}

/** The line of the asset register for `jahr`; all zero before the Wirtschaftsgut existed. */
export function afaImJahr(wirtschaftsgut: Wirtschaftsgut, plan: readonly AfaJahr[], jahr: number): AfaZeile {
  const startJahr = jahrVon(wirtschaftsgut.inbetriebnahme)
  if (jahr < startJahr) return { buchwertBeginn: 0, zugang: 0, afa: 0, buchwertEnde: 0 }

  const zugang = jahr === startJahr ? wirtschaftsgut.anschaffungskosten : 0
  // After the last year of the plan the book value stays at zero.
  const buchwertBeginn = jahr === startJahr ? 0 : (plan.find((entry) => entry.jahr === jahr - 1)?.buchwertEnde ?? 0)
  const eintrag = plan.find((entry) => entry.jahr === jahr)
  return { buchwertBeginn, zugang, afa: eintrag?.afa ?? 0, buchwertEnde: eintrag?.buchwertEnde ?? sumEuro([buchwertBeginn, zugang]) }
}

// --- Eingang and Belege -------------------------------------------------------------------------

/** The Vorgänge waiting for a person. Start page, navigation and Eingang all count these. */
export function offeneVorgaenge(eingang: readonly Eingangsvorgang[]): Eingangsvorgang[] {
  return eingang.filter((vorgang) => vorgang.status === 'Offen')
}

export function belegStatus(beleg: Beleg, eingang: readonly Eingangsvorgang[]): BelegStatus {
  if (beleg.buchungId) return 'Gebucht'
  if (beleg.verworfenAm) return 'Verworfen'
  const vorgang = eingang.find((entry) => entry.belegId === beleg.id)
  if (vorgang?.status === 'Offen') return 'ImEingang'
  if (vorgang?.status === 'Abgelehnt') return 'Verworfen'
  return 'ZuPruefen'
}

/** The Belege for the Belegprüfung, oldest first. */
export function belegeZuPruefen(belege: readonly Beleg[], eingang: readonly Eingangsvorgang[]): Beleg[] {
  return belege
    .filter((beleg) => belegStatus(beleg, eingang) === 'ZuPruefen')
    .sort((a, b) => a.eingegangenAm.localeCompare(b.eingegangenAm) || a.id.localeCompare(b.id))
}

// --- Vorlagen and Fristen -----------------------------------------------------------------------

/** Days after the end of a period before an expected Buchung counts as missing; bills arrive late. */
const karenzTage = 20

/** A period in which a Vorlage expects a Buchung. */
interface ErwarteterZeitraum {
  vorlage: Vorlage
  zeitraum: string
  von: IsoDate
  bis: IsoDate
}

/**
 * The periods of the year in which the Vorlagen expect a Buchung, from the day each one is
 * expected on (`erwartetAb`), each with whether a Buchung (not cancelled) or an open
 * Eingangsvorgang covers it.
 */
function erwarteteZeitraeume(
  vorlagen: readonly Vorlage[],
  buchungen: readonly Buchung[],
  eingang: readonly Eingangsvorgang[],
  jahr: number,
): (ErwarteterZeitraum & { da: boolean })[] {
  const gueltig = buchungen.filter((buchung) => !buchung.stornoVonId && !stornoZu(buchung, buchungen))
  const vorhanden = [...gueltig, ...offeneVorgaenge(eingang).map((vorgang) => vorgang.vorschlag)]
  return vorlagen.flatMap((vorlage) =>
    zeitraeume(vorlage, jahr)
      .filter((zeitraum) => zeitraum.bis >= vorlage.erwartetAb)
      .map((zeitraum) => ({
        vorlage,
        ...zeitraum,
        da: vorhanden.some((buchung) => passtZuVorlage(buchung, vorlage) && inZeitraum(stichtag(buchung), zeitraum.von, zeitraum.bis)),
      })),
  )
}

/**
 * Periods of the year for which a Vorlage expects a Buchung but there is neither one (not
 * cancelled) nor an open Eingangsvorgang. Only periods that ended at least `karenzTage` ago count.
 */
export function fehlendeBuchungen(
  vorlagen: readonly Vorlage[],
  buchungen: readonly Buchung[],
  eingang: readonly Eingangsvorgang[],
  jahr: number,
  heute: IsoDate,
): FehlendeBuchung[] {
  return erwarteteZeitraeume(vorlagen, buchungen, eingang, jahr)
    .filter((entry) => !entry.da && addDays(entry.bis, karenzTage) <= heute)
    .map(({ vorlage, zeitraum, von, bis }) => ({ vorlageId: vorlage.id, bezeichnung: vorlage.bezeichnung, erwartetBrutto: vorlage.erwartetBrutto, zeitraum, von, bis }))
}

/** What the Vorlagen expect within a Meldezeitraum, also for months still running, and how much of it is there. */
export function vorlagenStand(
  vorlagen: readonly Vorlage[],
  buchungen: readonly Buchung[],
  eingang: readonly Eingangsvorgang[],
  meldezeitraum: Meldezeitraum,
): VorlagenStand {
  const imZeitraum = erwarteteZeitraeume(vorlagen, buchungen, eingang, meldezeitraum.jahr).filter(
    (entry) => inZeitraum(entry.von, meldezeitraum.von, meldezeitraum.bis) && inZeitraum(entry.bis, meldezeitraum.von, meldezeitraum.bis),
  )
  return { erwartet: imZeitraum.length, da: imZeitraum.filter((entry) => entry.da).length }
}

function passtZuVorlage(buchung: BuchungEingabe, vorlage: Vorlage): boolean {
  return (
    buchung.partnerId === vorlage.partnerId &&
    (vorlage.anlageId === undefined || buchung.anlageId === vorlage.anlageId) &&
    buchung.positionen.some((position) => position.kategorieId === vorlage.kategorieId)
  )
}

function zeitraeume(vorlage: Vorlage, jahr: number): { zeitraum: string; von: IsoDate; bis: IsoDate }[] {
  switch (vorlage.rhythmus) {
    case 'Monatlich':
      return Array.from({ length: 12 }, (_, index) => ({
        zeitraum: `${monatsnamen[index]} ${jahr}`,
        von: isoDay(jahr, index + 1, 1),
        bis: lastDayOfMonth(jahr, index + 1),
      }))
    case 'Quartal':
      return meldezeitraeumeDesJahres(jahr).map((quartal) => ({ zeitraum: quartal.bezeichnung, von: quartal.von, bis: quartal.bis }))
    case 'Jaehrlich':
      return [{ zeitraum: String(jahr), von: isoDay(jahr, 1, 1), bis: isoDay(jahr, 12, 31) }]
  }
}

/**
 * A Buchung from a Vorlage: only date and, if different from the expected one, the amount are
 * needed. For a missing period, `leistungsdatum` (its last day) puts the Buchung into it.
 */
export function eingabeAusVorlage(vorlage: Vorlage, datum: IsoDate, brutto = vorlage.erwartetBrutto, leistungsdatum?: IsoDate): BuchungEingabe {
  return {
    art: vorlage.art,
    partnerId: vorlage.partnerId,
    belegnummer: '',
    belegdatum: datum,
    leistungsdatum,
    zahlungsweg: vorlage.zahlungsweg,
    anlageId: vorlage.anlageId,
    herkunft: 'Manuell',
    positionen: [
      {
        bezeichnung: vorlage.bezeichnung,
        kategorieId: vorlage.kategorieId,
        steuerschluessel: vorlage.steuerschluessel,
        privatanteilProzent: vorlage.privatanteilProzent,
        ...betraegeAusBrutto(brutto, vorlage.steuerschluessel),
      },
    ],
  }
}

/** UVA deadlines from the periods plus the other deadlines, in the order they fall due. */
export function fristen(meldezeitraeume: readonly Meldezeitraum[], weitere: readonly Frist[]): Frist[] {
  const uva: Frist[] = meldezeitraeume.map((zeitraum) => ({
    id: `uva-${zeitraum.id}`,
    titel: `UVA ${zeitraum.bezeichnung}`,
    art: 'UVA',
    faelligAm: zeitraum.faelligAm,
    erledigt: zeitraum.status === 'Gemeldet',
    meldezeitraumId: zeitraum.id,
  }))
  return [...uva, ...weitere].sort((a, b) => a.faelligAm.localeCompare(b.faelligAm))
}

/** The earliest deadline not yet met; an overdue one comes first. */
export function naechsteFrist(alle: readonly Frist[]): Frist | undefined {
  return alle.filter((frist) => !frist.erledigt).sort((a, b) => a.faelligAm.localeCompare(b.faelligAm))[0]
}

/** Days from `heute` to `datum`; negative when it lies in the past. */
export function tageBis(datum: IsoDate, heute: IsoDate): number {
  return Math.round((utc(datum) - utc(heute)) / 86_400_000)
}

// --- Start page ---------------------------------------------------------------------------------

export interface Datenbestand {
  buchungen: readonly Buchung[]
  belege: readonly Beleg[]
  eingang: readonly Eingangsvorgang[]
  vorlagen: readonly Vorlage[]
  meldezeitraeume: readonly Meldezeitraum[]
  weitereFristen: readonly Frist[]
  stammdaten: { partner: readonly Partner[] }
}

/** "What is to do?" for one year. Each number here is the length of a list another screen shows. */
export function offenePunkte(daten: Datenbestand, jahr: number, heute: IsoDate): OffenePunkte {
  const ohneBeleg = buchungenImJahr(daten.buchungen, jahr).filter(fehltBeleg)
  const laufenderMeldezeitraum = daten.meldezeitraeume.find((zeitraum) => zeitraum.jahr === jahr && inZeitraum(heute, zeitraum.von, zeitraum.bis))
  return {
    eingang: offeneVorgaenge(daten.eingang).length,
    belegeZuPruefen: belegeZuPruefen(daten.belege, daten.eingang).length,
    ohneBeleg: einzelposten(ohneBeleg, daten.stammdaten.partner, (_, position) => position.brutto),
    fehlend: fehlendeBuchungen(daten.vorlagen, daten.buchungen, daten.eingang, jahr, heute),
    naechsteFrist: naechsteFrist(fristen(daten.meldezeitraeume, daten.weitereFristen)),
    laufenderMeldezeitraum,
    laufenderStand: laufenderMeldezeitraum ? vorlagenStand(daten.vorlagen, daten.buchungen, daten.eingang, laufenderMeldezeitraum) : undefined,
  }
}

// --- Dates --------------------------------------------------------------------------------------

/** Austrian month names: "Jänner", not "Januar". */
export const monatsnamen = ['Jänner', 'Februar', 'März', 'April', 'Mai', 'Juni', 'Juli', 'August', 'September', 'Oktober', 'November', 'Dezember'] as const

export function jahrVon(date: IsoDate): number {
  return parts(date)[0]
}

export function inZeitraum(date: IsoDate, von: IsoDate, bis: IsoDate): boolean {
  return date >= von && date <= bis
}

export function addDays(date: IsoDate, days: number): IsoDate {
  return new Date(utc(date) + days * 86_400_000).toISOString().slice(0, 10)
}

function isIsoDate(value: string): boolean {
  return /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(utc(value))
}

function parts(date: IsoDate): [number, number, number] {
  const [year = NaN, month = NaN, day = NaN] = date.split('-').map(Number)
  return [year, month, day]
}

function utc(date: IsoDate): number {
  const [year, month, day] = parts(date)
  return Date.UTC(year, month - 1, day)
}

function isoDay(year: number, month: number, day: number): IsoDate {
  return `${year}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`
}

function lastDayOfMonth(year: number, month: number): IsoDate {
  return isoDay(year, month, new Date(Date.UTC(year, month, 0)).getUTCDate())
}
