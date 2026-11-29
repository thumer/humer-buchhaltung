import { formatAmount, formatDate } from '../ui/format.ts'
import { betraegeAusBrutto, betraegeAusNetto, meldezeitraeumeDesJahres, monatsnamen, stichtag, stornoEingabe, sumEuro, toCents, toEuro } from './calc.ts'
import type {
  Anschrift,
  Beleg,
  BelegArt,
  BelegSumme,
  BelegZeile,
  Buchung,
  BuchungEingabe,
  Eingangsvorgang,
  ErkanntesFeld,
  ErkanntesFeldKey,
  Frist,
  Herkunft,
  IsoDate,
  Kategorie,
  Meldezeitraum,
  Partner,
  PositionEingabe,
  PrototypStammdaten,
  Sicherheit,
  SteuerschluesselKey,
  TechnischeAnlage,
  Vorlage,
  Wirtschaftsgut,
} from './model.ts'
import { steuerschluessel, steuerschluesselVon } from './regelwerk.ts'

// Fictitious data of a small photovoltaic business for the year 2026, seen on 29.11.2026:
// Q1 to Q3 are reported, Q4 is running. Every name, address, UID, document number and amount
// is invented ("… Muster GmbH", "Musterdorf"), in the style of the demo data of the server.
// Amounts are built through calc.ts, so that Netto + USt = Brutto holds to the cent everywhere.

/** The business itself, as it appears as recipient on documents. */
const mandant: Anschrift = { name: 'Sonnenstrom Muster GesbR', zeilen: ['Musterweg 1', '4000 Musterdorf'], uid: 'ATU12345678' }

// --- Stammdaten -------------------------------------------------------------------------------

const partner: Partner[] = [
  { id: 'p-stromabnehmer', name: 'Stromabnehmer Muster AG', anschrift: ['Abnehmerstraße 5', '1010 Wien'], uid: 'ATU87654321', standardKategorieId: 'k-einspeisung', standardSteuerschluessel: 'RC' },
  { id: 'p-netz', name: 'Netzbetreiber Beispiel GmbH', anschrift: ['Netzgasse 12', '4020 Linz'], uid: 'ATU22334455', standardKategorieId: 'k-netz', standardSteuerschluessel: 'VSt20' },
  { id: 'p-elektro', name: 'Elektro Probe', anschrift: ['Werkstattweg 3', '4600 Wels'], uid: 'ATU33445566', standardKategorieId: 'k-instandhaltung', standardSteuerschluessel: 'VSt20' },
  { id: 'p-solartechnik', name: 'Solartechnik Muster GmbH', anschrift: ['Sonnenallee 9', '4600 Wels'], uid: 'ATU44556677', standardKategorieId: 'k-anlagenzugang', standardSteuerschluessel: 'VSt20' },
  { id: 'p-versicherung', name: 'Versicherung Muster AG', anschrift: ['Polizzenplatz 1', '1030 Wien'], standardKategorieId: 'k-versicherung', standardSteuerschluessel: 'VSt0' },
  { id: 'p-reinigung', name: 'Modulreinigung Beispiel e.U.', anschrift: ['Glanzweg 4', '4070 Musterau'], standardKategorieId: 'k-wartung', standardSteuerschluessel: 'VSt20' },
  { id: 'p-monitoring', name: 'Monitoring Muster GmbH', anschrift: ['Datenweg 4', '8010 Graz'], standardKategorieId: 'k-buero', standardSteuerschluessel: 'VSt20' },
  { id: 'p-mobilfunk', name: 'Mobilfunk Muster AG', anschrift: ['Funkstraße 1', '1100 Wien'], standardKategorieId: 'k-telefon', standardSteuerschluessel: 'VSt20' },
  { id: 'p-bank', name: 'Musterbank AG', anschrift: ['Bankplatz 1', '4020 Linz'], standardKategorieId: 'k-bank', standardSteuerschluessel: 'VSt0' },
  { id: 'p-beratung', name: 'Steuerberatung Muster KG', anschrift: ['Kanzleigasse 8', '4020 Linz'], standardKategorieId: 'k-beratung', standardSteuerschluessel: 'VSt20' },
  { id: 'p-gasthaus', name: 'Gasthaus Zur Musterlinde', anschrift: ['Dorfplatz 2', '4001 Beispielort'], standardKategorieId: 'k-bewirtung', standardSteuerschluessel: 'VSt10' },
  { id: 'p-baumarkt', name: 'Baumarkt Beispiel GmbH', anschrift: ['Gewerbepark 7', '4050 Musterhausen'], standardKategorieId: 'k-kleinmaterial', standardSteuerschluessel: 'VSt20' },
]

const kategorien: Kategorie[] = [
  { id: 'k-einspeisung', name: 'Einspeisung', art: 'Einnahme', nichtAnsetzbar: false },
  { id: 'k-erloese', name: 'Sonstige Erlöse', art: 'Einnahme', nichtAnsetzbar: false },
  { id: 'k-netz', name: 'Netzkosten', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-instandhaltung', name: 'Instandhaltung und Reparaturen', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-wartung', name: 'Wartung und Reinigung', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-kleinmaterial', name: 'Kleinmaterial', art: 'Ausgabe', nichtAnsetzbar: false },
  {
    id: 'k-anlagenzugang',
    name: 'Anlagenzugang',
    art: 'Ausgabe',
    nichtAnsetzbar: false,
    hinweis: 'Wird nicht sofort als Ausgabe angesetzt, sondern über die Nutzungsdauer abgeschrieben. Das Wirtschaftsgut erscheint im Anlagenverzeichnis.',
  },
  { id: 'k-versicherung', name: 'Versicherung', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-beratung', name: 'Steuerberatung', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-buero', name: 'Büro und Verwaltung', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-telefon', name: 'Telefon und Internet', art: 'Ausgabe', nichtAnsetzbar: false },
  { id: 'k-bank', name: 'Bankspesen', art: 'Ausgabe', nichtAnsetzbar: false },
  {
    id: 'k-bewirtung',
    name: 'Bewirtung',
    art: 'Ausgabe',
    nichtAnsetzbar: false,
    hinweis: 'Bewirtung von Geschäftspartnern ist nur zur Hälfte ansetzbar. Bitte unter „Begründung“ Anlass und Gäste angeben.',
  },
  // Kinds of costs that are not entered here at all; they exist so that whoever looks for them learns why.
  {
    id: 'k-eigenleistung',
    name: 'Eigenleistung der Beteiligten',
    art: 'Ausgabe',
    nichtAnsetzbar: true,
    hinweis: 'Eigene Arbeit der Beteiligten wird in diesen Büchern nicht erfasst: Dafür wird nichts bezahlt, also entsteht auch keine Ausgabe.',
  },
  {
    id: 'k-grund',
    name: 'Grund und Boden',
    art: 'Ausgabe',
    nichtAnsetzbar: true,
    hinweis: 'Kosten für Grund und Boden werden in diesen Büchern nicht erfasst: Sie hängen nicht unmittelbar mit der Photovoltaikanlage zusammen.',
  },
]

const anlagen: TechnischeAnlage[] = [
  { id: 'a-tracker', name: 'PV Tracker', art: 'Photovoltaik', standort: 'Musterwiese', leistungKwp: 18.4, inBetriebSeit: '2013-05-14' },
  { id: 'a-dach', name: 'PV Dach', art: 'Photovoltaik', standort: 'Wohnhaus', leistungKwp: 6.6, inBetriebSeit: '2024-09-16' },
  { id: 'a-speicher', name: 'Speicher', art: 'Speicher', standort: 'Wohnhaus', kapazitaetKwh: 12.8, inBetriebSeit: '2024-08-12' },
]

// --- Builders -----------------------------------------------------------------------------------

function pos(bezeichnung: string, kategorieId: string, netto: number, key: SteuerschluesselKey, privatanteilProzent?: number): PositionEingabe {
  return { bezeichnung, kategorieId, steuerschluessel: key, ...betraegeAusNetto(netto, key), privatanteilProzent }
}

/** For receipts that only print the total. */
function posBrutto(bezeichnung: string, kategorieId: string, brutto: number, key: SteuerschluesselKey): PositionEingabe {
  return { bezeichnung, kategorieId, steuerschluessel: key, ...betraegeAusBrutto(brutto, key) }
}

type Eingabe = Omit<BuchungEingabe, 'zahlungsweg' | 'herkunft'> & Partial<Pick<BuchungEingabe, 'zahlungsweg' | 'herkunft'>>

function eingabe(values: Eingabe): BuchungEingabe {
  return { zahlungsweg: 'Bank', herkunft: 'Email', ...values }
}

/** Quantity and unit price of document lines, where the document shows them (feed-in in kWh). */
type ZeilenDetails = Pick<BelegZeile, 'menge' | 'einheit' | 'einzelpreis'>[]

function partnerVon(id: string): Partner {
  const found = partner.find((entry) => entry.id === id)
  if (!found) throw new Error(`Unknown partner ${id}.`)
  return found
}

function anschriftVon(entry: Partner): Anschrift {
  return { name: entry.name, zeilen: entry.anschrift, uid: entry.uid }
}

const reverseCharge = 'Gutschrift. Die Steuerschuld geht auf den Leistungsempfänger über (Übergang der Steuerschuld gemäß § 19 Abs. 1c UStG).'

/** Prints what a Buchung says as the document it came from: who issued it, lines, totals per rate. */
function belegAus(
  id: string,
  daten: BuchungEingabe,
  optionen: { quelle: Herkunft; eingegangenAm: IsoDate; art?: BelegArt; details?: ZeilenDetails; erkannt?: Partial<Record<ErkanntesFeldKey, Sicherheit>> },
): Beleg {
  const gegenueber = anschriftVon(partnerVon(daten.partnerId))
  const reverse = daten.positionen.some((position) => position.steuerschluessel === 'RC')
  // Feed-in credit notes are issued by the buyer; other income is invoiced by the business itself.
  const vonMandant = daten.art === 'Einnahme' && !reverse
  const zeilen = daten.positionen.map((position, index) => ({
    bezeichnung: position.bezeichnung,
    netto: position.netto,
    satzProzent: steuerschluesselVon(position.steuerschluessel).satzProzent,
    brutto: position.brutto,
    ...optionen.details?.[index],
  }))

  const beleg: Beleg = {
    id,
    art: optionen.art ?? (reverse ? 'Gutschrift' : 'Rechnung'),
    quelle: optionen.quelle,
    eingegangenAm: optionen.eingegangenAm,
    aussteller: vonMandant ? mandant : gegenueber,
    empfaenger: vonMandant ? gegenueber : mandant,
    nummer: daten.belegnummer,
    datum: daten.belegdatum,
    leistungsdatum: daten.leistungsdatum,
    zeilen,
    summen: summenJeSatz(daten.positionen),
    hinweis: reverse ? reverseCharge : undefined,
    erkannteFelder: [],
  }
  return optionen.erkannt ? { ...beleg, erkannteFelder: erkannteFelder(beleg, optionen.erkannt), vorschlag: daten } : beleg
}

function summenJeSatz(positionen: readonly PositionEingabe[]): BelegSumme[] {
  const saetze = [...new Set(positionen.map((position) => steuerschluesselVon(position.steuerschluessel).satzProzent))].sort((a, b) => b - a)
  return saetze.map((satzProzent) => {
    const mitSatz = positionen.filter((position) => steuerschluesselVon(position.steuerschluessel).satzProzent === satzProzent)
    return {
      satzProzent,
      netto: sumEuro(mitSatz.map((position) => position.netto)),
      ust: sumEuro(mitSatz.map((position) => position.ust)),
      brutto: sumEuro(mitSatz.map((position) => position.brutto)),
    }
  })
}

/** What a recognition would have read from the document; unsure fields are marked. */
function erkannteFelder(beleg: Beleg, sicherheit: Partial<Record<ErkanntesFeldKey, Sicherheit>>): ErkanntesFeld[] {
  const total = (pick: (summe: BelegSumme) => number) => formatAmount(sumEuro(beleg.summen.map(pick)))
  const felder: [ErkanntesFeldKey, string, string | undefined][] = [
    ['aussteller', 'Aussteller', beleg.aussteller.name],
    ['uid', 'UID-Nummer', beleg.aussteller.uid],
    ['belegnummer', 'Belegnummer', beleg.nummer],
    ['belegdatum', 'Belegdatum', formatDate(beleg.datum)],
    ['leistungsdatum', 'Leistungsdatum', beleg.leistungsdatum ? formatDate(beleg.leistungsdatum) : undefined],
    ['netto', 'Netto', total((summe) => summe.netto)],
    ['ust', 'Umsatzsteuer', total((summe) => summe.ust)],
    ['brutto', 'Brutto', total((summe) => summe.brutto)],
    ['steuersatz', 'Steuersatz', beleg.summen.map((summe) => `${summe.satzProzent} %`).join(', ')],
  ]
  return felder.flatMap(([feld, label, wert]) => (wert === undefined ? [] : [{ feld, label, wert, sicherheit: sicherheit[feld] ?? 'Hoch' }]))
}

function isoDay(month: number, day: number, year = 2026): IsoDate {
  return `${year}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`
}

function lastDay(month: number): IsoDate {
  return isoDay(month, new Date(Date.UTC(2026, month, 0)).getUTCDate())
}

// --- Recurring Buchungen ------------------------------------------------------------------------

/** Fed-in kWh and price per kWh by month (Jänner … Oktober). October is still in the Eingang. */
const einspeisung = {
  wiese: [520, 980, 1890, 2560, 2980, 3120, 3210, 2840, 2010, 1240],
  haus: [90, 210, 480, 690, 820, 860, 900, 780, 540, 300],
  preis: [0.1012, 0.0954, 0.0821, 0.0698, 0.0612, 0.0587, 0.0645, 0.0703, 0.0789, 0.0866],
}

interface Gutschrift {
  daten: BuchungEingabe
  details: ZeilenDetails
}

function gutschrift(monat: number, zaehlpunkt: 'wiese' | 'haus'): Gutschrift {
  const kwh = einspeisung[zaehlpunkt][monat - 1] ?? 0
  const preis = einspeisung.preis[monat - 1] ?? 0
  const standort = zaehlpunkt === 'wiese' ? 'Musterwiese' : 'Wohnhaus'
  const netto = toEuro(toCents(kwh * preis))
  return {
    daten: eingabe({
      art: 'Einnahme',
      partnerId: 'p-stromabnehmer',
      belegnummer: `GS-2026-${String(monat).padStart(2, '0')}${zaehlpunkt === 'wiese' ? '01' : '02'}`,
      belegdatum: isoDay(monat + 1, 5),
      leistungsdatum: lastDay(monat),
      zahlungsdatum: isoDay(monat + 1, 12),
      anlageId: zaehlpunkt === 'wiese' ? 'a-tracker' : 'a-dach',
      positionen: [pos(`Einspeisung ${monatsnamen[monat - 1]} 2026, ${standort}`, 'k-einspeisung', netto, 'RC')],
    }),
    details: [{ menge: kwh, einheit: 'kWh', einzelpreis: preis }],
  }
}

function netzrechnung(monat: number): BuchungEingabe {
  const kwh = (einspeisung.wiese[monat - 1] ?? 0) + (einspeisung.haus[monat - 1] ?? 0)
  return eingabe({
    art: 'Ausgabe',
    partnerId: 'p-netz',
    belegnummer: `NB-2026-${100 + monat}`,
    belegdatum: isoDay(monat + 1, 3),
    leistungsdatum: lastDay(monat),
    zahlungsdatum: isoDay(monat + 1, 17),
    positionen: [
      pos(`Messentgelt Einspeisung ${monatsnamen[monat - 1]} 2026`, 'k-netz', 4.8, 'VSt20'),
      pos(`Netzverlustentgelt ${kwh} kWh`, 'k-netz', toEuro(toCents(kwh * 0.0021)), 'VSt20'),
    ],
  })
}

const quartalsende = [lastDay(3), lastDay(6), lastDay(9)]

/** The corrected invoice of October; it arrives a second time by e-mail and waits in the Eingang as a duplicate. */
function fehlersucheOktober(herkunft: Herkunft = 'Upload'): BuchungEingabe {
  return eingabe({
    art: 'Ausgabe', partnerId: 'p-elektro', belegnummer: 'RE-2026-0262', belegdatum: '2026-10-14', zahlungsdatum: '2026-10-20', herkunft, anlageId: 'a-tracker',
    positionen: [pos('Fehlersuche Stringausfall, 4 Stunden', 'k-instandhaltung', 232, 'VSt20'), pos('Steckverbinder MC4, 10 Paar', 'k-instandhaltung', 48, 'VSt20')],
  })
}

// --- The data set -------------------------------------------------------------------------------

/** Everything the store holds for one Mandant. */
export interface Ausgangsdaten {
  stammdaten: PrototypStammdaten
  buchungen: Buchung[]
  belege: Beleg[]
  eingang: Eingangsvorgang[]
  wirtschaftsgueter: Wirtschaftsgut[]
  meldezeitraeume: Meldezeitraum[]
  vorlagen: Vorlage[]
  weitereFristen: Frist[]
}

const gemeldet: Record<string, IsoDate> = { '2026-Q1': '2026-05-08', '2026-Q2': '2026-08-12', '2026-Q3': '2026-11-10' }

/** A fresh copy of the fictitious data; the store calls it for every Mandant and on reset. */
export function ausgangsdaten(): Ausgangsdaten {
  const meldezeitraeume = meldezeitraeumeDesJahres(2026).map((zeitraum): Meldezeitraum => {
    const am = gemeldet[zeitraum.id]
    return am ? { ...zeitraum, status: 'Gemeldet', gemeldetAm: am } : zeitraum
  })
  const istGemeldet = (datum: IsoDate) => meldezeitraeume.some((zeitraum) => zeitraum.status === 'Gemeldet' && datum >= zeitraum.von && datum <= zeitraum.bis)

  const buchungen: Buchung[] = []
  const belege: Beleg[] = []

  /** Books `daten` as confirmed, with the document it came from unless `ohneBeleg`. */
  function buche(daten: BuchungEingabe, optionen: { art?: BelegArt; details?: ZeilenDetails; ohneBeleg?: boolean } = {}): Buchung {
    const id = `b-${String(buchungen.length + 1).padStart(3, '0')}`
    const belegId = optionen.ohneBeleg || daten.stornoVonId ? undefined : `bl-${id}`
    const buchung: Buchung = {
      ...daten,
      id,
      status: istGemeldet(stichtag(daten)) ? 'Gemeldet' : 'Geprueft',
      belegId,
      positionen: daten.positionen.map((position, index) => ({ ...position, id: `${id}-${index + 1}` })),
    }
    buchungen.push(buchung)
    if (belegId) {
      const quelle = daten.herkunft === 'Manuell' ? 'Upload' : daten.herkunft
      belege.push({ ...belegAus(belegId, daten, { quelle, eingegangenAm: daten.belegdatum, art: optionen.art, details: optionen.details }), buchungId: id })
    }
    return buchung
  }

  for (let monat = 1; monat <= 9; monat++) {
    for (const zaehlpunkt of ['wiese', 'haus'] as const) {
      const { daten, details } = gutschrift(monat, zaehlpunkt)
      buche(daten, { details })
    }
    buche(netzrechnung(monat))
  }

  buche(eingabe({ art: 'Ausgabe', partnerId: 'p-versicherung', belegnummer: 'POL-47-0815/2026', belegdatum: '2026-01-15', zahlungsdatum: '2026-02-01', herkunft: 'Upload', positionen: [pos('Allgefahrenversicherung PV-Anlagen 2026', 'k-versicherung', 486.2, 'VSt0')] }))
  ;['2026-01-02', '2026-04-01', '2026-07-01'].forEach((datum, index) =>
    buche(eingabe({ art: 'Ausgabe', partnerId: 'p-versicherung', belegnummer: `HP-2026-${index + 1}`, belegdatum: datum, zahlungsdatum: datum, herkunft: 'Bank', positionen: [pos(`Betriebshaftpflicht ${index + 1}. Quartal 2026`, 'k-versicherung', 89.4, 'VSt0')] })),
  )
  quartalsende.forEach((datum, index) => {
    buche(eingabe({ art: 'Ausgabe', partnerId: 'p-mobilfunk', belegnummer: `MF-${7712 + index}`, belegdatum: datum, positionen: [pos(`Mobilfunk und Datentarif ${index + 1}. Quartal 2026`, 'k-telefon', 59.85, 'VSt20', 40)], begruendung: 'Das Handy wird auch privat genutzt; geschätzter Privatanteil 40 %.' }))
    buche(eingabe({ art: 'Ausgabe', partnerId: 'p-bank', belegnummer: `KA-2026-${index + 1}`, belegdatum: datum, zahlungsdatum: datum, herkunft: 'Bank', positionen: [pos(`Kontoführung ${index + 1}. Quartal 2026`, 'k-bank', 18.6, 'VSt0')] }))
  })

  buche(eingabe({ art: 'Ausgabe', partnerId: 'p-monitoring', belegnummer: 'MM-2026-0117', belegdatum: '2026-01-20', zahlungsdatum: '2026-01-20', zahlungsweg: 'PrivatAusgelegt', anlageId: 'a-tracker', begruendung: 'Mit der privaten Kreditkarte von Anna Muster bezahlt.', positionen: [pos('Monitoring-Portal Jahreslizenz 2026', 'k-buero', 99, 'VSt20')] }))
  buche(eingabe({ art: 'Ausgabe', partnerId: 'p-beratung', belegnummer: 'SB-2026-031', belegdatum: '2026-03-18', zahlungsdatum: '2026-03-30', positionen: [pos('Jahresabschluss und Erklärungen 2025', 'k-beratung', 1150, 'VSt20')] }))
  buche(eingabe({ art: 'Ausgabe', partnerId: 'p-reinigung', belegnummer: 'MR-26-014', belegdatum: '2026-05-22', leistungsdatum: '2026-05-20', zahlungsdatum: '2026-06-02', herkunft: 'Upload', anlageId: 'a-tracker', positionen: [pos('Reinigung Trackermodule', 'k-wartung', 380, 'VSt20')] }))
  buche(eingabe({
    art: 'Ausgabe', partnerId: 'p-elektro', belegnummer: 'RE-2026-0142', belegdatum: '2026-06-18', leistungsdatum: '2026-06-12', zahlungsdatum: '2026-06-30', herkunft: 'Upload', anlageId: 'a-tracker',
    positionen: [pos('Überspannungsableiter Typ 2, 2 Stück', 'k-instandhaltung', 184, 'VSt20'), pos('Arbeitszeit 2,5 Stunden', 'k-instandhaltung', 162.5, 'VSt20')],
  }))
  const wechselrichter = buche(eingabe({ art: 'Ausgabe', partnerId: 'p-solartechnik', belegnummer: 'SM-2026-1088', belegdatum: '2026-08-18', zahlungsdatum: '2026-08-28', herkunft: 'Upload', anlageId: 'a-tracker', positionen: [pos('Wechselrichter 15 kW, Ersatz für den Tracker', 'k-anlagenzugang', 2890, 'VSt20')] }))
  buche(eingabe({ art: 'Einnahme', partnerId: 'p-elektro', belegnummer: 'AR-2026-001', belegdatum: '2026-09-02', zahlungsdatum: '2026-09-09', herkunft: 'Manuell', positionen: [pos('Verkauf Altgerät Wechselrichter', 'k-erloese', 150, 'USt20')] }))
  const falscheRechnung = buche(eingabe({
    art: 'Ausgabe', partnerId: 'p-elektro', belegnummer: 'RE-2026-0231', belegdatum: '2026-09-24', leistungsdatum: '2026-09-22', zahlungsdatum: '2026-10-02', herkunft: 'Upload', anlageId: 'a-tracker',
    positionen: [pos('Fehlersuche Stringausfall, 4 Stunden', 'k-instandhaltung', 260, 'VSt20'), pos('Steckverbinder MC4, 10 Paar', 'k-instandhaltung', 48, 'VSt20')],
  }))

  // Q4: the cancelled invoice of September is replaced; the reported Q3 stays as it was.
  buche(stornoEingabe(falscheRechnung, '2026-10-14', 'Falscher Stundensatz verrechnet; ersetzt durch RE-2026-0262.'))
  buche(fehlersucheOktober())
  buche(eingabe({
    art: 'Ausgabe', partnerId: 'p-gasthaus', belegnummer: 'Bon 2026-1008-17', belegdatum: '2026-10-08', zahlungsweg: 'Bar', herkunft: 'Foto',
    begruendung: 'Arbeitsessen mit dem Elektriker nach der Herbstwartung.',
    positionen: [pos('Speisen', 'k-bewirtung', 38.18, 'VSt10'), pos('Getränke', 'k-bewirtung', 10.25, 'VSt20')],
  }), { art: 'Foto' })
  buche(eingabe({ art: 'Ausgabe', partnerId: 'p-reinigung', belegnummer: 'MR-26-031', belegdatum: '2026-10-21', zahlungsweg: 'Bar', herkunft: 'Manuell', anlageId: 'a-dach', begruendung: 'Rechnung folgt per Post.', positionen: [pos('Reinigung Dachmodule', 'k-wartung', 160, 'VSt20')] }), { ohneBeleg: true })
  buche(eingabe({ art: 'Ausgabe', partnerId: 'p-baumarkt', belegnummer: 'Kassenbon 4411-0611', belegdatum: '2026-11-06', zahlungsweg: 'Bar', herkunft: 'Foto', anlageId: 'a-tracker', positionen: [pos('Kabelbinder UV-beständig, Schrauben', 'k-kleinmaterial', 24.9, 'VSt20')] }), { art: 'Foto' })

  const { eingang, eingangBelege } = eingangsvorgaenge()
  return {
    stammdaten: structuredClone({ partner, kategorien, steuerschluessel: [...steuerschluessel], anlagen }),
    buchungen,
    belege: [...belege, ...eingangBelege, ...belegeZurPruefung()],
    eingang,
    wirtschaftsgueter: wirtschaftsgueter(wechselrichter.id),
    meldezeitraeume,
    vorlagen: structuredClone(vorlagen),
    weitereFristen: structuredClone(weitereFristen),
  }
}

// --- Eingang ------------------------------------------------------------------------------------

function eingangsvorgaenge(): { eingang: Eingangsvorgang[]; eingangBelege: Beleg[] } {
  const eingang: Eingangsvorgang[] = []
  const eingangBelege: Beleg[] = []

  function vorgang(
    titel: string,
    daten: BuchungEingabe,
    optionen: Pick<Eingangsvorgang, 'quelle' | 'eingegangenAm' | 'sicherheit' | 'gruppe'> & {
      hinweise?: string[]
      beleg?: { art?: BelegArt; details?: ZeilenDetails; erkannt: Partial<Record<ErkanntesFeldKey, Sicherheit>>; daten?: BuchungEingabe }
    },
  ) {
    const id = `e-${eingang.length + 1}`
    const belegId = optionen.beleg ? `bl-${id}` : undefined
    if (optionen.beleg) {
      const { daten: gedruckt = daten, ...rest } = optionen.beleg
      eingangBelege.push(belegAus(`bl-${id}`, gedruckt, { quelle: optionen.quelle, eingegangenAm: optionen.eingegangenAm, ...rest }))
    }
    eingang.push({
      id,
      titel,
      vorschlag: daten,
      belegId,
      quelle: optionen.quelle,
      eingegangenAm: optionen.eingegangenAm,
      sicherheit: optionen.sicherheit,
      gruppe: optionen.gruppe,
      hinweise: optionen.hinweise ?? [],
      status: 'Offen',
    })
  }

  for (const zaehlpunkt of ['wiese', 'haus'] as const) {
    const { daten, details } = gutschrift(10, zaehlpunkt)
    vorgang(`Gutschrift Einspeisung Oktober 2026 – ${zaehlpunkt === 'wiese' ? 'Musterwiese' : 'Wohnhaus'}`, daten, {
      quelle: 'Email',
      eingegangenAm: '2026-11-05',
      sicherheit: 'Hoch',
      gruppe: 'gutschrift-stromabnehmer',
      beleg: { details, erkannt: {} },
    })
  }

  // The recognition misread a 3 as a 7: the proposal is off by 60 €, the document is right.
  const sturm = eingabe({
    art: 'Ausgabe', partnerId: 'p-elektro', belegnummer: 'RE-2026-0288', belegdatum: '2026-11-19', leistungsdatum: '2026-11-17', herkunft: 'Upload', anlageId: 'a-tracker',
    positionen: [pos('Prüfung nach Sturm, 3 Stunden', 'k-instandhaltung', 174, 'VSt20'), pos('Anfahrt', 'k-instandhaltung', 38, 'VSt20'), pos('Kabelkanal und Befestigung', 'k-instandhaltung', 46.4, 'VSt20')],
  })
  vorgang('Rechnung Elektro Probe – Prüfung nach Sturm', { ...sturm, positionen: [posBrutto('Prüfung nach Sturm', 'k-instandhaltung', 370.08, 'VSt20')] }, {
    quelle: 'Upload',
    eingegangenAm: '2026-11-20',
    sicherheit: 'Niedrig',
    hinweise: ['Betrag schlecht lesbar – bitte mit dem Beleg vergleichen.'],
    beleg: { daten: sturm, erkannt: { brutto: 'Niedrig', netto: 'Niedrig', ust: 'Mittel', leistungsdatum: 'Mittel' } },
  })

  // Booked already in October from the upload; the store recognises it as the same document.
  vorgang('Rechnung Elektro Probe – Fehlersuche Stringausfall', fehlersucheOktober('Email'), {
    quelle: 'Email',
    eingegangenAm: '2026-11-18',
    sicherheit: 'Mittel',
    beleg: { erkannt: {} },
  })

  vorgang(
    'Abbuchung Versicherung Muster AG',
    eingabe({ art: 'Ausgabe', partnerId: 'p-versicherung', belegnummer: 'Lastschrift 01.10.2026', belegdatum: '2026-10-01', zahlungsdatum: '2026-10-01', herkunft: 'Bank', positionen: [pos('Betriebshaftpflicht 4. Quartal 2026', 'k-versicherung', 89.4, 'VSt0')] }),
    { quelle: 'Bank', eingegangenAm: '2026-10-02', sicherheit: 'Mittel', hinweise: ['Kein Beleg vorhanden – die Vorschreibung lässt sich nachreichen.'] },
  )

  vorgang(
    'Foto vom Handy – Baumarkt Beispiel',
    eingabe({ art: 'Ausgabe', partnerId: 'p-baumarkt', belegnummer: 'Kassenbon 4411-2811', belegdatum: '2026-11-28', zahlungsweg: 'Bar', herkunft: 'Foto', anlageId: 'a-tracker', positionen: [posBrutto('Silikonspray, Arbeitshandschuhe', 'k-kleinmaterial', 17.48, 'VSt20')] }),
    { quelle: 'Foto', eingegangenAm: '2026-11-28', sicherheit: 'Niedrig', hinweise: ['Mit dem Handy fotografiert – Felder bitte prüfen.'], beleg: { art: 'Foto', erkannt: { aussteller: 'Mittel', netto: 'Niedrig', ust: 'Niedrig' } } },
  )

  vorgang(
    'Rechnung Monitoring Muster GmbH – Datentarif Oktober',
    eingabe({ art: 'Ausgabe', partnerId: 'p-monitoring', belegnummer: 'MM-2026-1031', belegdatum: '2026-11-02', leistungsdatum: '2026-10-31', anlageId: 'a-tracker', positionen: [pos('SIM-Datentarif Gateway Oktober 2026', 'k-buero', 4.9, 'VSt20')] }),
    { quelle: 'Email', eingegangenAm: '2026-11-02', sicherheit: 'Hoch', beleg: { erkannt: {} } },
  )

  return { eingang, eingangBelege }
}

// --- Belegprüfung -------------------------------------------------------------------------------

/** Uploaded documents nobody has looked at yet; each carries what the recognition read. */
function belegeZurPruefung(): Beleg[] {
  return [
    belegAus(
      'bl-r-1',
      eingabe({ art: 'Ausgabe', partnerId: 'p-elektro', belegnummer: 'RE-2026-0275', belegdatum: '2026-10-30', leistungsdatum: '2026-10-28', herkunft: 'Upload', anlageId: 'a-tracker', positionen: [pos('Herbstwartung Wechselrichter und Tracker, 2 Stunden', 'k-wartung', 116, 'VSt20'), pos('Schmierfett Antrieb', 'k-wartung', 22.5, 'VSt20')] }),
      { quelle: 'Upload', eingegangenAm: '2026-11-03', erkannt: { leistungsdatum: 'Mittel' } },
    ),
    belegAus(
      'bl-r-2',
      eingabe({ art: 'Ausgabe', partnerId: 'p-netz', belegnummer: 'NB-2026-K07', belegdatum: '2026-11-10', herkunft: 'Upload', positionen: [pos('Nachverrechnung Messentgelt 2025', 'k-netz', 12.6, 'VSt20')] }),
      { quelle: 'Upload', eingegangenAm: '2026-11-12', erkannt: { belegnummer: 'Mittel' } },
    ),
    belegAus(
      'bl-r-3',
      eingabe({ art: 'Ausgabe', partnerId: 'p-gasthaus', belegnummer: 'Bon 2026-1114-09', belegdatum: '2026-11-14', zahlungsweg: 'Bar', herkunft: 'Foto', begruendung: 'Besprechung mit Solartechnik Muster GmbH zur Erweiterung.', positionen: [pos('Speisen', 'k-bewirtung', 27.27, 'VSt10'), pos('Getränke', 'k-bewirtung', 7.5, 'VSt20')] }),
      { quelle: 'Foto', eingegangenAm: '2026-11-15', art: 'Foto', erkannt: { netto: 'Niedrig', ust: 'Niedrig', steuersatz: 'Mittel' } },
    ),
    belegAus(
      'bl-r-4',
      eingabe({ art: 'Ausgabe', partnerId: 'p-versicherung', belegnummer: 'POL-47-0815/2027', belegdatum: '2026-11-20', herkunft: 'Upload', positionen: [pos('Vorschreibung Allgefahrenversicherung PV-Anlagen 2027', 'k-versicherung', 498.4, 'VSt0')] }),
      { quelle: 'Upload', eingegangenAm: '2026-11-22', erkannt: { uid: 'Mittel' } },
    ),
    belegAus(
      'bl-r-5',
      eingabe({ art: 'Ausgabe', partnerId: 'p-baumarkt', belegnummer: 'Kassenbon 4411-2111', belegdatum: '2026-11-21', zahlungsweg: 'Bar', herkunft: 'Foto', positionen: [pos('Verlängerungskabel 25 m', 'k-kleinmaterial', 41.58, 'VSt20')] }),
      { quelle: 'Foto', eingegangenAm: '2026-11-21', art: 'Foto', erkannt: { aussteller: 'Niedrig', belegnummer: 'Niedrig' } },
    ),
  ]
}

// --- Anlagen, Vorlagen, Fristen -----------------------------------------------------------------

function wirtschaftsgueter(wechselrichterBuchungId: string): Wirtschaftsgut[] {
  return [
    { id: 'wg-tracker', bezeichnung: 'PV-Tracker Musterwiese, 18,40 kWp', anlageId: 'a-tracker', lieferantId: 'p-solartechnik', inbetriebnahme: '2013-05-14', anschaffungskosten: 64800, nutzungsdauerJahre: 20 },
    { id: 'wg-steuerung', bezeichnung: 'Trackersteuerung (Erstausstattung)', anlageId: 'a-tracker', lieferantId: 'p-solartechnik', inbetriebnahme: '2013-05-14', anschaffungskosten: 4200, nutzungsdauerJahre: 10 },
    { id: 'wg-gateway', bezeichnung: 'Monitoring-Gateway', anlageId: 'a-tracker', lieferantId: 'p-monitoring', inbetriebnahme: '2022-03-10', anschaffungskosten: 1140, nutzungsdauerJahre: 5 },
    { id: 'wg-speicher', bezeichnung: 'Stromspeicher 12,8 kWh', anlageId: 'a-speicher', lieferantId: 'p-solartechnik', inbetriebnahme: '2024-08-12', anschaffungskosten: 9960, nutzungsdauerJahre: 10 },
    { id: 'wg-dach', bezeichnung: 'PV-Anlage Dach, 6,60 kWp', anlageId: 'a-dach', lieferantId: 'p-solartechnik', inbetriebnahme: '2024-09-16', anschaffungskosten: 12390, nutzungsdauerJahre: 20 },
    { id: 'wg-wechselrichter', bezeichnung: 'Wechselrichter 15 kW (Ersatz)', anlageId: 'a-tracker', lieferantId: 'p-solartechnik', inbetriebnahme: '2026-08-18', anschaffungskosten: 2890, nutzungsdauerJahre: 10, buchungId: wechselrichterBuchungId },
  ]
}

/** These books begin with 2026; earlier years were kept elsewhere, so nothing is expected before. */
const buecherAb: IsoDate = '2026-01-01'

const vorlagen: Vorlage[] = ([
  { id: 'v-gs-wiese', bezeichnung: 'Gutschrift Einspeisung Musterwiese', art: 'Einnahme', partnerId: 'p-stromabnehmer', kategorieId: 'k-einspeisung', steuerschluessel: 'RC', rhythmus: 'Monatlich', erwartetBrutto: 180, zahlungsweg: 'Bank', anlageId: 'a-tracker' },
  { id: 'v-gs-haus', bezeichnung: 'Gutschrift Einspeisung Wohnhaus', art: 'Einnahme', partnerId: 'p-stromabnehmer', kategorieId: 'k-einspeisung', steuerschluessel: 'RC', rhythmus: 'Monatlich', erwartetBrutto: 45, zahlungsweg: 'Bank', anlageId: 'a-dach' },
  { id: 'v-netz', bezeichnung: 'Netzentgelte Einspeisung', art: 'Ausgabe', partnerId: 'p-netz', kategorieId: 'k-netz', steuerschluessel: 'VSt20', rhythmus: 'Monatlich', erwartetBrutto: 12, zahlungsweg: 'Bank' },
  { id: 'v-haftpflicht', bezeichnung: 'Betriebshaftpflicht', art: 'Ausgabe', partnerId: 'p-versicherung', kategorieId: 'k-versicherung', steuerschluessel: 'VSt0', rhythmus: 'Quartal', erwartetBrutto: 89.4, zahlungsweg: 'Bank' },
  { id: 'v-mobilfunk', bezeichnung: 'Mobilfunk und Datentarif', art: 'Ausgabe', partnerId: 'p-mobilfunk', kategorieId: 'k-telefon', steuerschluessel: 'VSt20', rhythmus: 'Quartal', erwartetBrutto: 71.82, zahlungsweg: 'Bank', privatanteilProzent: 40 },
  { id: 'v-bank', bezeichnung: 'Kontoführung', art: 'Ausgabe', partnerId: 'p-bank', kategorieId: 'k-bank', steuerschluessel: 'VSt0', rhythmus: 'Quartal', erwartetBrutto: 18.6, zahlungsweg: 'Bank' },
] satisfies Omit<Vorlage, 'erwartetAb'>[]).map((vorlage) => ({ ...vorlage, erwartetAb: buecherAb }))

const weitereFristen: Frist[] = [
  { id: 'ust-2026', titel: 'Umsatzsteuererklärung 2026', art: 'Erklaerung', faelligAm: '2027-06-30', erledigt: false },
  { id: 'feststellung-2026', titel: 'Feststellungserklärung 2026', art: 'Erklaerung', faelligAm: '2027-06-30', erledigt: false },
]
