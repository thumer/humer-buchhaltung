import { useEffect, useState } from 'react'
import type { AuditChange, AuditEntry, AuditPage } from '../api/audit.ts'
import { Button } from '../ui/Button.tsx'
import { EmptyState, Loading, Notice } from '../ui/Feedback.tsx'
import { formatDate, formatDateTime, formatEuro, formatNumber } from '../ui/format.ts'

const actionWords = { Created: 'angelegt', Changed: 'geändert', Deleted: 'gelöscht' } as const

const fieldNames: Record<string, string> = {
  Name: 'Name',
  Type: 'Art',
  Email: 'E-Mail-Adresse',
  DisplayName: 'Name',
  IsAdmin: 'Administrator',
  TwoFactorEnabled: 'Zweiter Faktor',
  LockoutEnd: 'Gesperrt bis',
  User: 'Person',
  Mandant: 'Mandant',
  // Master data
  OfficialName: 'Bezeichnung laut Finanzamt',
  LegalForm: 'Rechtsform',
  Street: 'Straße',
  PostalCode: 'Postleitzahl',
  City: 'Ort',
  Country: 'Land',
  Phone: 'Telefon',
  Steuernummer: 'Steuernummer',
  Uid: 'UID-Nummer',
  Gln: 'GLN',
  Finanzamt: 'Finanzamt',
  FoundedOn: 'Gegründet am',
  Note: 'Notiz',
  FirstName: 'Vorname',
  LastName: 'Nachname',
  BirthDate: 'Geburtsdatum',
  Sozialversicherungsnummer: 'Sozialversicherungsnummer',
  Person: 'Person',
  ValidFrom: 'Gültig ab',
  SharePercent: 'Anteil in Prozent',
  Gewinnermittlung: 'Gewinnermittlung',
  Umsatzsteuer: 'Umsatzsteuer',
  VerzichtAufKleinunternehmerbefreiung: 'Verzicht auf Kleinunternehmerbefreiung',
  UvaZeitraum: 'Umsatzsteuervoranmeldung',
  Label: 'Bezeichnung',
  Iban: 'IBAN',
  Bic: 'BIC',
  BankName: 'Bank',
  AccountHolder: 'Lautend auf',
  IsActive: 'In Verwendung',
  Kind: 'Art',
  SortOrder: 'Reihenfolge',
  Kennzahlen: 'Kennzahlen',
  IsCustomer: 'Kunde',
  IsSupplier: 'Lieferant',
  Ibans: 'IBANs',
  SenderAddresses: 'Absenderadressen',
  DefaultKategorie: 'Übliche Kategorie',
  Standort: 'Standort',
  PowerKwp: 'Leistung in kWp',
  CapacityKwh: 'Speicherkapazität in kWh',
  Einspeisung: 'Einspeisung',
  InOperationSince: 'In Betrieb seit',
  Number: 'Zählpunktnummer',
  Direction: 'Richtung',
  TechnischeAnlage: 'Anlage',
  Netzbetreiber: 'Netzbetreiber',
  Versteuerungsart: 'Versteuerungsart',
  NichtAnsetzbar: 'Nicht ansetzbar',
  NichtAnsetzbareKostenart: 'Allgemeine Kostenart',
  Hinweis: 'Hinweis',
  Auswertungszeilen: 'Zeilen der Einnahmen-Ausgaben-Rechnung',
  RegelmaessigWiederkehrend: 'Regelmäßig wiederkehrend',
  Geschaeftspartner: 'Geschäftspartner',
  DefaultSteuerschluessel: 'Üblicher Steuerschlüssel',
  // Books: Buchung, Position, Beleg, Wirtschaftsgut, UVA, Vorlage
  Art: 'Art',
  Status: 'Status',
  Belegnummer: 'Belegnummer',
  Belegdatum: 'Belegdatum',
  Leistungsdatum: 'Leistungsdatum',
  Zahlungsdatum: 'Zahlungsdatum',
  Zahlungsweg: 'Zahlungsweg',
  Begruendung: 'Begründung',
  Herkunft: 'Herkunft',
  Urheber: 'Vorbereitet von',
  StornoVon: 'Storno von',
  Meldung: 'Gemeldet mit',
  CreatedAt: 'Angelegt am',
  ConfirmedBy: 'Bestätigt von',
  ConfirmedAt: 'Bestätigt am',
  Bezeichnung: 'Bezeichnung',
  Kategorie: 'Kategorie',
  Steuerschluessel: 'Steuerschlüssel',
  Netto: 'Netto',
  Brutto: 'Brutto',
  PrivatanteilProzent: 'Privatanteil in Prozent',
  DocumentId: 'Ablagekennung',
  FileName: 'Dateiname',
  MediaType: 'Dateiart',
  Size: 'Größe in Bytes',
  Sha256: 'Prüfsumme',
  EingegangenAm: 'Eingegangen am',
  Buchung: 'Buchung',
  VerworfenAm: 'Verworfen am',
  Lieferant: 'Lieferant',
  Anschaffungsdatum: 'Anschaffungsdatum',
  Inbetriebnahme: 'Inbetriebnahme',
  Anschaffungskosten: 'Anschaffungskosten',
  NutzungsdauerJahre: 'Nutzungsdauer in Jahren',
  UebernahmeStichtag: 'Übernommen zum',
  UebernahmeBuchwert: 'Buchwert bei der Übernahme',
  UebernahmeAfaBisher: 'Abschreibung bis zur Übernahme',
  AbgangDatum: 'Abgang am',
  AbgangArt: 'Art des Abgangs',
  AbgangErloes: 'Erlös beim Abgang',
  AbgangBuchung: 'Buchung des Abgangs',
  Jahr: 'Jahr',
  ZeitraumArt: 'Zeitraum',
  Periode: 'Periode',
  GemeldetAm: 'Gemeldet am',
  RecordedBy: 'Erfasst von',
  RecordedAt: 'Erfasst am',
  Ergebnis: 'Zahllast oder Guthaben',
  Regelwerk: 'Regelwerk',
  BerichtigtMeldung: 'Berichtigung von',
  Rhythmus: 'Rhythmus',
  ErwartetBrutto: 'Erwarteter Bruttobetrag',
  ErwartetAb: 'Erwartet ab',
  // Fahrtenliste: routes, trips, the transfer of a year
  Datum: 'Datum',
  Strecke: 'Strecke',
  Von: 'Von',
  Nach: 'Nach',
  KmEinfach: 'Kilometer einfach',
  HinUndZurueck: 'Hin und zurück',
  Zweck: 'Zweck',
  Fahrer: 'Gefahren von',
  Mitfahrer: 'Mitfahrer',
  MitfahrerNamen: 'Namen der Mitfahrer',
  UebernommenVon: 'Übernommen von',
  UebernommenAm: 'Übernommen am',
  AnzahlFahrten: 'Anzahl der Fahrten',
  KmGefahren: 'Kilometer gefahren',
  KmAngesetzt: 'Kilometer mit Kilometergeld',
  Betrag: 'Betrag',
  MitfahrerZuschlag: 'Zuschlag für Mitfahrer',
  RatePerKm: 'Kilometergeld je km',
  MitfahrerSurchargePerKm: 'Zuschlag je Mitfahrer und km',
  MaxKmPerJahr: 'Höchstens km im Jahr',
  // Eigenverbrauch: the year of a site, its sources and the supplier's invoices
  Methode: 'Bewertung',
  EigenerWert: 'Eigener Wert je kWh',
  Preisbestandteile: 'Preisbestandteile',
  PreisbestandteileBegruendung: 'Begründung der Preisbestandteile',
  UmsatzsteuerBegruendung: 'Begründung zur Umsatzsteuer',
  ErgebnisKwh: 'Eigenverbrauch in kWh',
  ErgebnisPreis: 'Preis je kWh',
  ErgebnisNetto: 'Betrag netto',
  ErgebnisUmsatzsteuer: 'Umsatzsteuer darauf',
  ErgebnisBrutto: 'Betrag brutto',
  AnhangDocumentId: 'Anhang',
  Menge: 'Menge',
  Kwh: 'kWh',
  ZaehlerstandBeginn: 'Zählerstand am Beginn',
  ZaehlerstandEnde: 'Zählerstand am Ende',
  Bis: 'Bis',
  Gewaehlt: 'Gilt',
  EnergiekostenNetto: 'Energiekosten netto',
  Beleg: 'Beleg',
}

/** German names of the kinds of master data and records of the books, in the form used in "… angelegt". */
const typeNames: Record<string, string> = {
  MandantStammdaten: 'Stammdaten',
  Person: 'Person',
  Beteiligung: 'Beteiligung',
  Steuerprofil: 'Steuerprofil',
  GsvgAusnahme: 'Ausnahme von der Pflichtversicherung',
  Bankkonto: 'Bankkonto',
  Kategorie: 'Kategorie',
  Geschaeftspartner: 'Geschäftspartner',
  Standort: 'Standort',
  TechnischeAnlage: 'Anlage',
  Zaehlpunkt: 'Zählpunkt',
  Vorlage: 'Vorlage',
  Buchung: 'Buchung',
  BuchungPosition: 'Position',
  Beleg: 'Beleg',
  Wirtschaftsgut: 'Wirtschaftsgut',
  UvaMeldung: 'UVA',
  Strecke: 'Strecke',
}

const dateFields = new Set([
  'FoundedOn',
  'BirthDate',
  'ValidFrom',
  'Von',
  'Bis',
  'InOperationSince',
  'Belegdatum',
  'Leistungsdatum',
  'Zahlungsdatum',
  'Anschaffungsdatum',
  'Inbetriebnahme',
  'UebernahmeStichtag',
  'AbgangDatum',
  'GemeldetAm',
  'ErwartetAb',
  'Datum',
  'Bis',
])

/** Moments, recorded in UTC and shown in local time. */
const momentFields = new Set(['CreatedAt', 'ConfirmedAt', 'EingegangenAm', 'VerworfenAm', 'RecordedAt', 'UebernommenAm'])

/** Amounts of money, recorded as "1234.50" and shown as "1.234,50 €". */
const amountFields = new Set([
  'Netto',
  'Umsatzsteuer',
  'Brutto',
  'ErwartetBrutto',
  'Anschaffungskosten',
  'UebernahmeBuchwert',
  'UebernahmeAfaBisher',
  'AbgangErloes',
  'Ergebnis',
  'Betrag',
  'MitfahrerZuschlag',
  'RatePerKm',
  'MitfahrerSurchargePerKm',
  'ErgebnisNetto',
  'ErgebnisUmsatzsteuer',
  'ErgebnisBrutto',
  'EnergiekostenNetto',
])

/** Quantities, recorded as "539.00" and shown as "539": kilometres and kWh. */
const quantityFields = new Set(['KmEinfach', 'KmGefahren', 'KmAngesetzt', 'MaxKmPerJahr', 'Kwh', 'ErgebnisKwh', 'ZaehlerstandBeginn', 'ZaehlerstandEnde'])

/** Values of choices whose technical name is written without umlauts. */
const valueNames: Record<string, string> = {
  Geprueft: 'Geprüft',
  Jaehrlich: 'Jährlich',
  PrivatAusgelegt: 'Privat ausgelegt',
  Entnahme: 'Entnahme',
  Ueberschuss: 'Überschuss',
  KeineUmsatzsteuer: 'Keine Umsatzsteuer',
  Umsatzsteuerpflichtig: 'Umsatzsteuerpflichtig',
  Zaehlerstand: 'Zählerstand',
  Wechselrichterportal: 'Portal des Wechselrichters',
  AbgabenUndSteuern: 'Abgaben und Steuern',
}

/** Says in one German sentence what happened. Unknown kinds of records fall back to their technical name. */
function describe(entry: AuditEntry): string {
  const label = entry.entityLabel
  const mandant = entry.changes.find((change) => change.field === 'Mandant')
  const mandantName = mandant?.after ?? mandant?.before
  switch (entry.entityType) {
    case 'Mandant':
      return `Mandant „${label}“ ${actionWords[entry.action]}`
    case 'MandantAccess':
      return entry.action === 'Deleted'
        ? `Zugriff von ${label}${mandantName ? ` auf „${mandantName}“` : ''} entzogen`
        : `Zugriff für ${label}${mandantName ? ` auf „${mandantName}“` : ''} erteilt`
    case 'User':
      return entry.action === 'Created' ? `Zugang für ${label} angelegt` : `Zugang von ${label} ${actionWords[entry.action]}`
    case 'UserPasskey':
      return entry.action === 'Deleted' ? `Passkey „${label}“ entfernt` : `Passkey „${label}“ hinzugefügt`
    case 'MandantStammdaten':
      return `Stammdaten des Mandanten ${actionWords[entry.action]}`
    case 'Beteiligung':
    case 'Steuerprofil':
    case 'UvaMeldung':
    case 'BuchungPosition':
    case 'Fahrt':
    case 'EigenverbrauchJahr':
    case 'EigenverbrauchQuelle':
    case 'EigenverbrauchRechnungszeile':
      // Their label already says what they are: "Beteiligung ab 01.04.2012", "UVA 3. Quartal 2026",
      // "WR-2026-117 vom 14.08.2026, Position 2", "Fahrt am 12.06.2026, Zählerstand abgelesen".
      return `${label} ${actionWords[entry.action]}`
    case 'FahrtenJahresuebernahme':
      return entry.action === 'Deleted' ? `Übernahme der ${label} zurückgenommen` : `${label} in die Buchhaltung übernommen`
    default:
      return `${typeNames[entry.entityType] ?? entry.entityType} „${label}“ ${actionWords[entry.action]}`
  }
}

/** The changes worth listing below the sentence. For access rights the sentence already says it all. */
function details(entry: AuditEntry): AuditChange[] {
  return entry.entityType === 'MandantAccess' ? [] : entry.changes
}

function formatValue(field: string, value: string | null): string {
  if (value === null || value === '') return '–'
  if (value === 'true') return 'ja'
  if (value === 'false') return 'nein'
  if (field === 'LockoutEnd') {
    const date = new Date(value)
    // A deactivated account is locked "for ever".
    return date.getUTCFullYear() > 3000 ? 'dauerhaft (deaktiviert)' : formatDateTime(date)
  }
  // "Von" is a place for a trip and a day for a source of the Eigenverbrauch.
  if (dateFields.has(field) || (field === 'Von' && /^\d{4}-\d{2}-\d{2}$/.test(value))) return formatDate(value)
  if (momentFields.has(field)) return formatDateTime(new Date(value))
  if (amountFields.has(field) && /^-?\d+(\.\d+)?$/.test(value)) return formatEuro(Number(value))
  if (quantityFields.has(field) && /^-?\d+(\.\d+)?$/.test(value)) return formatNumber(Number(value))
  return valueNames[value] ?? value
}

function ChangeLine({ change, action }: { change: AuditChange; action: AuditEntry['action'] }) {
  if (change.field === 'Password') {
    return <li>Passwort festgelegt oder geändert</li>
  }
  const name = fieldNames[change.field] ?? change.field
  if (action === 'Created') {
    return (
      <li>
        {name}: {formatValue(change.field, change.after)}
      </li>
    )
  }
  if (action === 'Deleted') {
    return (
      <li>
        {name}: {formatValue(change.field, change.before)}
      </li>
    )
  }
  return (
    <li>
      {name}: {formatValue(change.field, change.before)} → {formatValue(change.field, change.after)}
    </li>
  )
}

/**
 * The change log as a list, newest first, with "load more". `load` fetches one page;
 * pass a stable function (it is the trigger for reloading).
 */
export function AuditList({ load }: { load: (before?: number, signal?: AbortSignal) => Promise<AuditPage> }) {
  const [entries, setEntries] = useState<AuditEntry[] | null>(null)
  const [next, setNext] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const abort = new AbortController()
    load(undefined, abort.signal)
      .then((page) => {
        setEntries(page.entries)
        setNext(page.next)
        setError(null)
      })
      .catch((failure: unknown) => {
        if (abort.signal.aborted) return
        setError(failure instanceof Error ? failure.message : 'Das Protokoll konnte nicht geladen werden.')
      })
    return () => abort.abort()
  }, [load, attempt])

  async function more() {
    if (next === null) return
    setBusy(true)
    try {
      const page = await load(next)
      setEntries((current) => [...(current ?? []), ...page.entries])
      setNext(page.next)
      setError(null)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Weitere Einträge konnten nicht geladen werden.')
    } finally {
      setBusy(false)
    }
  }

  if (entries === null) {
    return error ? (
      <div className="mt-8 grid justify-items-start gap-3">
        <Notice kind="error">{error}</Notice>
        <Button onClick={() => setAttempt((value) => value + 1)}>Erneut versuchen</Button>
      </div>
    ) : (
      <Loading className="mt-8">Protokoll wird geladen …</Loading>
    )
  }

  if (entries.length === 0) {
    return (
      <div className="mt-8">
        <EmptyState title="Noch keine Einträge" />
      </div>
    )
  }

  return (
    <>
      <ol className="mt-8 divide-y divide-line rounded-card border border-line bg-surface">
        {entries.map((entry) => (
          <li key={entry.id} className="px-4 py-3.5">
            <p className="font-semibold [overflow-wrap:anywhere]">{describe(entry)}</p>
            <p className="mt-0.5 text-sm text-ink-muted">
              <time dateTime={entry.occurredAt}>{formatDateTime(entry.occurredAt)}</time> ·{' '}
              {entry.actorKind === 'System' ? 'System' : entry.actorName}
            </p>
            {details(entry).length > 0 ? (
              <ul className="mt-1.5 list-disc pl-5 text-[0.9375rem] [overflow-wrap:anywhere]">
                {details(entry).map((change) => (
                  <ChangeLine key={change.field} change={change} action={entry.action} />
                ))}
              </ul>
            ) : null}
          </li>
        ))}
      </ol>

      {error ? (
        <Notice kind="error" className="mt-4">
          {error}
        </Notice>
      ) : null}

      {next !== null ? (
        <div className="mt-4">
          <Button disabled={busy} onClick={() => void more()}>
            {busy ? 'Wird geladen …' : 'Weitere laden'}
          </Button>
        </div>
      ) : null}
    </>
  )
}
