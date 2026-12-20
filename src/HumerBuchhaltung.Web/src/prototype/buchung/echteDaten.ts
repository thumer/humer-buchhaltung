import { useQueries, useQuery } from '@tanstack/react-query'
import { buchungenJahrQuery, type BuchungEingabe as ApiEingabe, type BuchungView, type GemeldeterZeitraum } from '../../api/buchungen.ts'
import { regelwerkDesJahres, regelwerkeQuery } from '../../api/regelwerke.ts'
import { stammdatenQuery, type StoredRecord } from '../../api/stammdaten.ts'
import type { BuchungAusVorlage } from '../../api/vorlagen.ts'
import { uvaFaelligkeit } from '../calc.ts'
import type { Buchung, BuchungArt, BuchungEingabe, IsoDate, Meldezeitraum, PrototypStammdaten, SteuerschluesselKey, TechnischeAnlage } from '../model.ts'

// The server's answers in the shapes of prototype/model.ts, which the Buchungsliste, the Buchung
// form and the Belegprüfung were written against: Buchungen, Stammdaten with the Steuerschlüssel of
// the year, reported periods, a Buchung prepared from a Vorlage. Nothing here reads the prototype
// store; only the Eingang still books there (BuchungFormPage, NeueBuchungAusEingang).

/** A Buchung of the server in the shape of the prototype, with what only the server knows. */
export interface EchteBuchung extends Buchung {
  version: number
  partnerName: string
  /** The day that decides period and year by the rule set; the Belegdatum while unpaid. */
  stichtag: IsoDate
  /** Unpaid: the Buchung belongs to no period yet, the Belegdatum only stands in. */
  stichtagVorlaeufig: boolean
  /** The day whose period it counts in: the start of the period its Vorsteuer is caught up in, else the Stichtag. */
  periodenTag: IsoDate
  /** An Ausgabe caught up from a reported period: the period it counts in and the one it comes from. */
  nachgeholtIn?: string
  nachgeholtAus?: string
  /** Reported, or in a reported period: only cancelled, never changed. */
  gesperrt: boolean
  /** The reported period it lies in, „3. Quartal 2026“. */
  gemeldetIn?: string
  /** All Belege of the Buchung; `belegId` is the first. */
  belegIds: string[]
  /** The yearly transfer (Fahrtenliste, Eigenverbrauch) that created the Buchung; it is changed only there. */
  jahresuebernahme: BuchungView['jahresuebernahme']
  rechnung: NonNullable<BuchungView['rechnung']> | null
  /** Kategorie names by ID, as the server sent them with the positions. */
  kategorieNamen: Readonly<Record<string, string>>
}

const bekannteSchluessel: readonly SteuerschluesselKey[] = ['USt20', 'USt10', 'USt0', 'RC', 'VSt20', 'VSt10', 'VSt0']

/** The codes of the rule sets are those the screens know; anything else is passed on as it is and shown by its code. */
function alsSchluessel(code: string): SteuerschluesselKey {
  return (bekannteSchluessel.find((key) => key === code) ?? code) as SteuerschluesselKey
}

export function zuBuchung(view: BuchungView): EchteBuchung {
  return {
    id: view.id,
    art: view.art,
    status: view.status,
    partnerId: view.geschaeftspartnerId,
    belegnummer: view.belegnummer,
    belegdatum: view.belegdatum,
    leistungsdatum: view.leistungsdatum ?? undefined,
    zahlungsdatum: view.zahlungsdatum ?? undefined,
    zahlungsweg: view.zahlungsweg,
    anlageId: view.technischeAnlageId ?? undefined,
    begruendung: view.begruendung ?? undefined,
    belegId: view.belegIds[0],
    stornoVonId: view.stornoVonId ?? undefined,
    // The prototype's model knows no takeover yet; the origin is only passed through, never decided on.
    herkunft: view.herkunft as Buchung['herkunft'],
    positionen: view.positionen.map((position) => ({
      id: `${view.id}-${position.nr}`,
      bezeichnung: position.bezeichnung ?? position.kategorieName,
      kategorieId: position.kategorieId,
      steuerschluessel: alsSchluessel(position.steuerschluessel),
      netto: position.netto,
      ust: position.umsatzsteuer,
      brutto: position.brutto,
      privatanteilProzent: position.privatanteilProzent ?? undefined,
    })),
    storniertDurch: view.storniertDurch ?? undefined,
    original: view.original ?? undefined,
    version: view.version,
    partnerName: view.partnerName,
    stichtag: view.stichtag,
    stichtagVorlaeufig: view.stichtagVorlaeufig,
    periodenTag: view.periodenTag ?? view.stichtag,
    nachgeholtIn: view.nachgeholtIn ?? undefined,
    nachgeholtAus: view.nachgeholtAus ?? undefined,
    gesperrt: view.gesperrt,
    gemeldetIn: view.gemeldetIn ?? undefined,
    belegIds: view.belegIds,
    jahresuebernahme: view.jahresuebernahme,
    rechnung: view.rechnung ?? null,
    kategorieNamen: Object.fromEntries(view.positionen.map((position) => [position.kategorieId, position.kategorieName])),
  }
}

/** What the form entered, as the server takes it. */
export function zuApiEingabe(eingabe: BuchungEingabe, extra: { version?: number; trotzdemSpeichern?: boolean; belegIds?: string[] } = {}): ApiEingabe {
  return {
    art: eingabe.art,
    geschaeftspartnerId: eingabe.partnerId,
    belegnummer: eingabe.belegnummer,
    belegdatum: eingabe.belegdatum,
    leistungsdatum: eingabe.leistungsdatum,
    zahlungsdatum: eingabe.zahlungsdatum,
    zahlungsweg: eingabe.zahlungsweg,
    technischeAnlageId: eingabe.anlageId,
    begruendung: eingabe.begruendung,
    herkunft: eingabe.herkunft,
    positionen: eingabe.positionen.map((position) => ({
      bezeichnung: position.bezeichnung,
      kategorieId: position.kategorieId,
      steuerschluessel: position.steuerschluessel,
      netto: position.netto,
      umsatzsteuer: position.ust,
      brutto: position.brutto,
      privatanteilProzent: position.privatanteilProzent,
    })),
    ...extra,
  }
}

/** The reported periods of a year in the shape the form warns with. */
export function meldezeitraeumeAus(gemeldet: readonly GemeldeterZeitraum[]): Meldezeitraum[] {
  return gemeldet.map((zeitraum) => {
    const [jahr = 0, monat = 1] = zeitraum.von.split('-').map(Number)
    return {
      id: zeitraum.von,
      jahr,
      quartal: (Math.floor((monat - 1) / 3) + 1) as 1 | 2 | 3 | 4,
      bezeichnung: zeitraum.bezeichnung,
      von: zeitraum.von,
      bis: zeitraum.bis,
      status: 'Gemeldet',
      gemeldetAm: zeitraum.gemeldetAm,
      faelligAm: uvaFaelligkeit(zeitraum.bis),
    }
  })
}

/** The reported periods of the given years, from the year lists (cached for the list page). */
export function useGemeldeteZeitraeume(mandantId: string, jahre: readonly number[]): Meldezeitraum[] {
  return useQueries({
    queries: [...new Set(jahre)].map((jahr) => buchungenJahrQuery(mandantId, jahr)),
    combine: (results) => meldezeitraeumeAus(results.flatMap((result) => result.data?.gemeldeteZeitraeume ?? [])),
  })
}

/** Today in this browser, as an ISO day. */
export function heuteEcht(): IsoDate {
  const now = new Date()
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`
}

/**
 * The day that decides the period under Istbesteuerung, for the early warning while typing: an
 * Einnahme when paid, an Ausgabe when paid but not before the invoice. Unpaid: none yet. Only a
 * hint – the server decides by the rule set and refuses what lands in a reported period.
 */
export function istStichtag(art: BuchungArt, belegdatum: IsoDate, zahlungsdatum: IsoDate | undefined): IsoDate | undefined {
  if (!zahlungsdatum) return undefined
  if (art === 'Einnahme') return zahlungsdatum
  return zahlungsdatum > belegdatum ? zahlungsdatum : belegdatum
}

function text(record: StoredRecord, field: string): string | undefined {
  const value = record.data[field]
  return typeof value === 'string' && value.trim() !== '' ? value : undefined
}

function zahl(record: StoredRecord, field: string): number | undefined {
  const value = record.data[field]
  return typeof value === 'number' ? value : undefined
}

export interface EchteStammdaten {
  data: PrototypStammdaten | undefined
  isPending: boolean
  error: Error | null
  /** The year has no rule set: there are no Steuerschlüssel to pick from. */
  ohneRegelwerk: boolean
}

/**
 * Partner, Kategorien, Anlagen of the Mandant and the Steuerschlüssel of the year from the server,
 * in the shape the form takes.
 */
export function useEchteStammdaten(mandantId: string, jahr: number): EchteStammdaten {
  const listen = useQueries({
    queries: (['geschaeftspartner', 'kategorien', 'anlagen', 'standorte'] as const).map((path) => stammdatenQuery(mandantId, path)),
  })
  const regelwerke = useQuery(regelwerkeQuery)
  const regelwerk = regelwerke.data ? regelwerkDesJahres(regelwerke.data, jahr) : undefined
  const ohneRegelwerk = regelwerke.data !== undefined && regelwerk === undefined
  const [partner, kategorien, anlagen, standorte] = listen.map((result) => result.data)
  const isPending = listen.some((result) => result.isPending) || regelwerke.isPending
  const error = listen.find((result) => result.error)?.error ?? regelwerke.error

  if (!partner || !kategorien || !anlagen || !standorte || !regelwerke.data) {
    return { data: undefined, isPending, error, ohneRegelwerk }
  }

  const standortNamen = new Map(standorte.map((standort) => [standort.id, text(standort, 'name') ?? '']))
  return {
    isPending: false,
    error: null,
    ohneRegelwerk,
    data: {
      partner: partner
        .map((entry) => ({
          id: entry.id,
          name: text(entry, 'name') ?? '',
          anschrift: [text(entry, 'street'), [text(entry, 'postalCode'), text(entry, 'city')].filter(Boolean).join(' ')].filter((zeile): zeile is string => Boolean(zeile)),
          uid: text(entry, 'uid'),
          standardKategorieId: text(entry, 'defaultKategorieId'),
          standardSteuerschluessel: text(entry, 'defaultSteuerschluessel') as SteuerschluesselKey | undefined,
        }))
        .sort((a, b) => a.name.localeCompare(b.name, 'de-AT')),
      kategorien: kategorien.map((entry) => ({
        id: entry.id,
        name: text(entry, 'name') ?? '',
        art: entry.data['kind'] === 'Einnahme' ? 'Einnahme' : 'Ausgabe',
        nichtAnsetzbar: entry.data['nichtAnsetzbar'] === true,
        hinweis: text(entry, 'hinweis'),
        ueblicherPrivatanteilProzent: zahl(entry, 'ueblicherPrivatanteilProzent'),
      })),
      anlagen: anlagen.map(
        (entry): TechnischeAnlage => ({
          id: entry.id,
          name: text(entry, 'name') ?? '',
          art: entry.data['kind'] === 'Speicher' ? 'Speicher' : 'Photovoltaik',
          standort: standortNamen.get(text(entry, 'standortId') ?? '') ?? '',
          leistungKwp: zahl(entry, 'powerKwp'),
          kapazitaetKwh: zahl(entry, 'capacityKwh'),
          inBetriebSeit: text(entry, 'inOperationSince') ?? '',
        }),
      ),
      steuerschluessel: (regelwerk?.steuerschluessel ?? []).map((key) => ({
        key: alsSchluessel(key.code),
        art: key.art,
        label: key.label,
        erklaerung: key.erklaerung,
        satzProzent: key.satzProzent,
        // The form only asks whether the tax is claimed back as Vorsteuer (Kennzahl 060).
        kennzahl: key.vorsteuerabzug ? '060' : undefined,
        nurFuerZeile: key.nurFuerZeile ?? undefined,
      })),
    },
  }
}

/**
 * The form's start from a Buchung the server prepared from a Vorlage. When the year of the Buchung
 * has no such Steuerschlüssel (`steuerschluesselBekannt` false), the key stays empty for the person
 * to pick; the gross amount is kept, and the server splits it once a key is chosen.
 */
export function eingabeAusVorlage(vorlage: BuchungAusVorlage): BuchungEingabe {
  const buchung = vorlage.buchung
  return {
    art: buchung.art,
    partnerId: buchung.geschaeftspartnerId,
    belegnummer: buchung.belegnummer ?? '',
    belegdatum: buchung.belegdatum,
    leistungsdatum: buchung.leistungsdatum ?? undefined,
    zahlungsdatum: buchung.zahlungsdatum ?? undefined,
    zahlungsweg: buchung.zahlungsweg,
    anlageId: buchung.technischeAnlageId ?? undefined,
    begruendung: buchung.begruendung ?? undefined,
    herkunft: 'Manuell',
    positionen: buchung.positionen.map((position) => ({
      bezeichnung: position.bezeichnung ?? '',
      kategorieId: position.kategorieId,
      steuerschluessel: (vorlage.steuerschluesselBekannt ? alsSchluessel(position.steuerschluessel) : '') as SteuerschluesselKey,
      netto: position.netto ?? 0,
      ust: position.umsatzsteuer ?? 0,
      brutto: position.brutto,
      privatanteilProzent: position.privatanteilProzent ?? undefined,
    })),
  }
}
