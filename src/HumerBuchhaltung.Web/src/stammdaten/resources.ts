import type { Seite } from '../api/regelwerke.ts'
import type { RecordData, StammdatenPath } from '../api/stammdaten.ts'
import { formatAmount, formatDate, formatEuro, formatPercent } from '../ui/format.ts'
import { gruppenNamen, zeileName, zeilenNachGruppe } from '../veranlagung/texte.ts'

// One description per kind of master data. List and form are built from it, so that every
// kind looks and behaves the same and a new field is one line here.

export type FieldKind =
  | 'text'
  | 'email'
  | 'date'
  | 'number'
  | 'integer'
  /** An amount in euro. */
  | 'money'
  /** A share in percent. */
  | 'percent'
  | 'select'
  | 'checkbox'
  | 'textarea'
  /** Several values, one per line (for example IBANs). */
  | 'lines'
  /** Another record of the same Mandant. */
  | 'reference'
  /** Kennzahl per form and year. */
  | 'kennzahlen'
  /** Line of the Einnahmen-Ausgaben-Rechnung per year, from the rule sets. */
  | 'zeilen'
  /** A Steuerschlüssel of the current year's rule set. */
  | 'steuerschluessel'
  /** A kind of cost the rule set says is not entered. */
  | 'kostenart'

/** What the form holds for the other fields, to decide what a field offers or whether it shows. */
export type FormSnapshot = Record<string, unknown>

/** What the form knows about the Mandant, for fields that only some Mandanten need. */
export interface FormContext {
  /** The Mandant has an Arbeitnehmerveranlagung (see `Bereiche.veranlagung`). */
  veranlagung: boolean
  /** The Mandant has a business with a Gewinnermittlung (see `Bereiche.betrieb`). */
  betrieb: boolean
}

/** Only an Arbeitnehmerveranlagung, no business: a private person whose Ausgaben count there. */
export const ohneBetrieb = (context: FormContext) => context.veranlagung && !context.betrieb

export interface FieldDef {
  name: string
  label: string
  kind: FieldKind
  required?: boolean
  hint?: string
  placeholder?: string
  maxLength?: number
  /** For `select`; options with a `group` are shown under that heading. */
  options?: readonly { value: string; label: string; group?: string }[]
  /** For an optional `select`: the choice for no value, instead of „Keine Angabe“. */
  emptyLabel?: string
  /** For `reference`: where the choices come from. */
  reference?: StammdatenPath
  /** Takes the full width of the form instead of half. */
  wide?: boolean
  /** Value of a new record. */
  initial?: string | boolean
  /** Unit shown behind a number, for example "kWp". */
  unit?: string
  /** For `zeilen` and `steuerschluessel`: offer only what fits Einnahmen or Ausgaben; undefined offers both. */
  seite?: (values: FormSnapshot) => Seite | undefined
  /** Shows the field only while this holds. A hidden field is sent empty. */
  showWhen?: (values: FormSnapshot, context: FormContext) => boolean
}

/** Names of referenced records, by kind and ID. */
export type Lookup = (path: StammdatenPath, id: unknown) => string | undefined

/** German names of codes of the rule sets, for lists; the code itself while they load or for an unknown one. */
export interface RegelLabels {
  zeile: (jahr: number, code: string) => string
}

export interface ResourceDef {
  path: StammdatenPath
  /** Heading of the list. */
  title: string
  /** One record, for buttons and dialogs: "Person", "Bankkonto". */
  singular: string
  /** "Neue Person" / "Neues Bankkonto". */
  newLabel: string
  /** Text under the heading; a function where it depends on the Mandant. */
  lead?: string | ((context: FormContext) => string)
  emptyText: string
  fields: FieldDef[]
  label: (data: RecordData) => string
  sub?: (data: RecordData, lookup: Lookup, regeln: RegelLabels, context: FormContext) => string
  /** Short states next to the name. */
  badges?: (data: RecordData) => string[]
}

const text = (value: unknown) => (typeof value === 'string' ? value : '')
const join = (...parts: (string | undefined | false)[]) => parts.filter(Boolean).join(' · ')

/** Every line of the L 1 a Kategorie can count in, under the heading of its part of the form. */
const veranlagungZeileOptions = zeilenNachGruppe.flatMap((eintrag) =>
  eintrag.zeilen.map((zeile) => ({ value: zeile.code, label: zeile.name, group: gruppenNamen[eintrag.gruppe] })),
)

const address: FieldDef[] = [
  { name: 'street', label: 'Straße und Hausnummer', kind: 'text', maxLength: 200, wide: true },
  { name: 'postalCode', label: 'Postleitzahl', kind: 'text', maxLength: 10 },
  { name: 'city', label: 'Ort', kind: 'text', maxLength: 100 },
]

const note: FieldDef = { name: 'note', label: 'Notiz', kind: 'textarea', maxLength: 2000, wide: true }

export const gewinnermittlungOptions = [
  { value: 'EinnahmenAusgabenRechnung', label: 'Einnahmen-Ausgaben-Rechnung' },
  { value: 'Basispauschalierung', label: 'Basispauschalierung' },
  { value: 'Keine', label: 'Keine (kein Betrieb)' },
] as const

export const umsatzsteuerOptions = [
  { value: 'Regelbesteuerung', label: 'Regelbesteuerung' },
  { value: 'Kleinunternehmer', label: 'Kleinunternehmer (ohne Umsatzsteuer)' },
  { value: 'KeinUnternehmer', label: 'Kein Unternehmer' },
] as const

export const uvaOptions = [
  { value: 'Quartal', label: 'Vierteljährlich' },
  { value: 'Monat', label: 'Monatlich' },
  { value: 'Keiner', label: 'Keine UVA' },
] as const

export const versteuerungsartOptions = [
  { value: 'Istbesteuerung', label: 'Istbesteuerung' },
  { value: 'Sollbesteuerung', label: 'Sollbesteuerung' },
] as const

const artOptions = [
  { value: 'Einnahme', label: 'Einnahme' },
  { value: 'Ausgabe', label: 'Ausgabe' },
] as const

const rhythmusOptions = [
  { value: 'Monatlich', label: 'Monatlich' },
  { value: 'Quartal', label: 'Vierteljährlich' },
  { value: 'Jaehrlich', label: 'Jährlich' },
] as const

const zahlungswegOptions = [
  { value: 'Bank', label: 'Bank' },
  { value: 'Bar', label: 'Bar' },
  { value: 'PrivatAusgelegt', label: 'Privat ausgelegt' },
] as const

/** Einnahme or Ausgabe from a field that holds one of the two. */
const seiteAus = (name: string) => (values: FormSnapshot) =>
  values[name] === 'Einnahme' || values[name] === 'Ausgabe' ? (values[name] as Seite) : undefined

const optionLabel = (options: readonly { value: string; label: string }[], value: unknown) =>
  options.find((option) => option.value === value)?.label ?? text(value)

export const personen: ResourceDef = {
  path: 'personen',
  title: 'Personen',
  singular: 'Person',
  newLabel: 'Neue Person',
  lead: 'Beteiligte, Inhaber oder die Person, deren Veranlagung hier geführt wird.',
  emptyText: 'Noch keine Person erfasst.',
  fields: [
    { name: 'firstName', label: 'Vorname', kind: 'text', maxLength: 100 },
    { name: 'lastName', label: 'Nachname', kind: 'text', required: true, maxLength: 100 },
    { name: 'birthDate', label: 'Geburtsdatum', kind: 'date' },
    { name: 'sozialversicherungsnummer', label: 'Sozialversicherungsnummer', kind: 'text', hint: 'Zehn Ziffern.', maxLength: 14 },
    { name: 'steuernummer', label: 'Steuernummer', kind: 'text', maxLength: 40 },
    { name: 'email', label: 'E-Mail-Adresse', kind: 'email', maxLength: 256 },
    ...address,
    note,
  ],
  label: (data) => join(text(data['firstName']), text(data['lastName'])).replace(' · ', ' '),
  sub: (data) => join(data['birthDate'] ? `geboren ${formatDate(text(data['birthDate']))}` : '', text(data['city'])),
}

export const steuerprofile: ResourceDef = {
  path: 'steuerprofile',
  title: 'Steuerprofil',
  singular: 'Steuerprofil',
  newLabel: 'Neues Steuerprofil',
  lead: 'Wie der Mandant ab einem Stichtag besteuert wird. Eine Änderung ist ein neues Profil mit eigenem Beginn; frühere Zeiträume behalten ihres.',
  emptyText: 'Noch kein Steuerprofil erfasst.',
  fields: [
    { name: 'validFrom', label: 'Gültig ab', kind: 'date', required: true },
    { name: 'gewinnermittlung', label: 'Gewinnermittlung', kind: 'select', required: true, options: gewinnermittlungOptions },
    { name: 'umsatzsteuer', label: 'Umsatzsteuer', kind: 'select', required: true, options: umsatzsteuerOptions },
    { name: 'uvaZeitraum', label: 'Umsatzsteuervoranmeldung', kind: 'select', required: true, options: uvaOptions },
    {
      name: 'versteuerungsart',
      label: 'Versteuerungsart',
      kind: 'select',
      required: true,
      options: versteuerungsartOptions,
      initial: 'Istbesteuerung',
      hint: 'Bei der Istbesteuerung (nach vereinnahmten Entgelten) zählt die Umsatzsteuer im Monat, in dem bezahlt wird, bei der Sollbesteuerung (nach vereinbarten Entgelten) im Monat der Leistung. Kleine Betriebe versteuern meist nach Ist.',
    },
    {
      name: 'verzichtAufKleinunternehmerbefreiung',
      label: 'Verzicht auf die Kleinunternehmerbefreiung',
      kind: 'checkbox',
      hint: 'Der Umsatz ließe die Befreiung zu, es wurde aber darauf verzichtet, um die Vorsteuer abzuziehen. Der Verzicht bindet fünf Jahre.',
      wide: true,
    },
    note,
  ],
  label: (data) => `Ab ${formatDate(text(data['validFrom']))}`,
  sub: (data) =>
    join(
      optionLabel(gewinnermittlungOptions, data['gewinnermittlung']),
      optionLabel(umsatzsteuerOptions, data['umsatzsteuer']),
      `UVA: ${optionLabel(uvaOptions, data['uvaZeitraum'])}`,
      data['versteuerungsart'] === 'Sollbesteuerung' ? 'Sollbesteuerung' : 'Istbesteuerung',
    ),
  badges: (data) => (data['verzichtAufKleinunternehmerbefreiung'] ? ['Verzicht auf Kleinunternehmerbefreiung'] : []),
}

export const gsvgAusnahmen: ResourceDef = {
  path: 'gsvg-ausnahmen',
  title: 'Ausnahme von der Pflichtversicherung',
  singular: 'Ausnahme',
  newLabel: 'Neue Ausnahme',
  lead: 'Ausnahme von der Kranken- und Pensionsversicherung nach § 4 Abs. 1 Z 7 GSVG (bei der SVS beantragt). Sie gilt nur, solange Einkünfte und Umsatz im Jahr unter den Grenzen bleiben; die Rechnungsseite zeigt den Stand.',
  emptyText: 'Keine Ausnahme erfasst.',
  fields: [
    { name: 'von', label: 'Ausgenommen ab', kind: 'date', required: true },
    { name: 'bis', label: 'Ausgenommen bis', kind: 'date', hint: 'Leer, solange die Ausnahme gilt.' },
    note,
  ],
  label: (data) => (data['bis'] ? `${formatDate(text(data['von']))} bis ${formatDate(text(data['bis']))}` : `Ab ${formatDate(text(data['von']))}`),
}

export const bankkonten: ResourceDef = {
  path: 'bankkonten',
  title: 'Bankkonten',
  singular: 'Bankkonto',
  newLabel: 'Neues Bankkonto',
  emptyText: 'Noch kein Bankkonto erfasst.',
  fields: [
    { name: 'label', label: 'Bezeichnung', kind: 'text', required: true, placeholder: 'z. B. Firmenkonto', maxLength: 100 },
    { name: 'iban', label: 'IBAN', kind: 'text', required: true, maxLength: 42 },
    { name: 'bankName', label: 'Bank', kind: 'text', maxLength: 100 },
    { name: 'bic', label: 'BIC', kind: 'text', maxLength: 11 },
    { name: 'accountHolder', label: 'Lautend auf', kind: 'text', maxLength: 200, wide: true },
    { name: 'isActive', label: 'In Verwendung', kind: 'checkbox', initial: true, wide: true },
    note,
  ],
  label: (data) => text(data['label']),
  sub: (data) => join(formatIban(text(data['iban'])), text(data['bankName'])),
  badges: (data) => (data['isActive'] ? [] : ['Nicht mehr in Verwendung']),
}

export const kategorien: ResourceDef = {
  path: 'kategorien',
  title: 'Kategorien',
  singular: 'Kategorie',
  newLabel: 'Neue Kategorie',
  lead: (context) =>
    ohneBetrieb(context)
      ? 'Worum es bei einer Ausgabe, einem Ersatz oder einer Nebeneinkunft geht. Jede Kategorie sagt, in welche Zeile der Arbeitnehmerveranlagung sie fällt, etwa Arbeitsmittel oder Fachliteratur; ohne Zeile zählt sie dort nicht.'
      : 'Worum es bei einer Einnahme oder Ausgabe geht. Jede Kategorie sagt, in welche Zeile der Einnahmen-Ausgaben-Rechnung und in welche Kennzahl welches Formulars sie je Jahr fällt.',
  emptyText: 'Noch keine Kategorie erfasst.',
  fields: [
    { name: 'name', label: 'Name', kind: 'text', required: true, maxLength: 100 },
    { name: 'kind', label: 'Art', kind: 'select', required: true, options: artOptions },
    {
      name: 'ueblicherPrivatanteilProzent',
      label: 'Üblicher Privatanteil',
      kind: 'percent',
      hint: 'Wird bei neuen Ausgaben dieser Kategorie vorgeschlagen und lässt sich dort ändern.',
      // Only an Ausgabe has a private share; a value set earlier stays visible, so that it can be removed.
      showWhen: (values) => values['kind'] === 'Ausgabe' || typeof values['ueblicherPrivatanteilProzent'] === 'number',
    },
    { name: 'sortOrder', label: 'Reihenfolge', kind: 'integer', hint: 'Kleinere Zahlen stehen weiter oben.', initial: '0' },
    { name: 'isActive', label: 'In Verwendung', kind: 'checkbox', initial: true },
    {
      name: 'auswertungszeilen',
      label: 'Zeile der Einnahmen-Ausgaben-Rechnung',
      kind: 'zeilen',
      wide: true,
      seite: seiteAus('kind'),
      // A private person without a business has no Einnahmen-Ausgaben-Rechnung; lines set earlier stay visible, so that they can be removed.
      showWhen: (values, context) => !ohneBetrieb(context) || (Array.isArray(values['auswertungszeilen']) && values['auswertungszeilen'].length > 0),
      hint: 'In welcher Zeile der Auswertung die Kategorie je Jahr zusammengezählt wird. Ohne Zeile erscheint sie dort als „nicht zugeordnet“.',
    },
    {
      name: 'regelmaessigWiederkehrend',
      label: 'Regelmäßig wiederkehrend',
      kind: 'checkbox',
      wide: true,
      hint: 'Zahlungen bis 15 Tage vor oder nach dem Jahreswechsel zählen dann im Jahr, zu dem sie gehören, etwa die Gutschrift für Dezember, die im Jänner kommt. Ohne Häkchen zählt jede Zahlung im Jahr, in dem sie fließt.',
    },
    { name: 'kennzahlen', label: 'Kennzahlen', kind: 'kennzahlen', wide: true },
    {
      name: 'nichtAnsetzbar',
      label: 'Nicht ansetzbar',
      kind: 'checkbox',
      wide: true,
      hint: 'Solche Kosten werden nicht angesetzt, etwa die eigene Arbeit der Beteiligten: Sie zählen in keinem Ergebnis und geben keine Vorsteuer. Gebucht wird darauf nur zur Information, mit „Ohne Vorsteuer“.',
    },
    {
      name: 'nichtAnsetzbareKostenart',
      label: 'Allgemeine Kostenart',
      kind: 'kostenart',
      wide: true,
      showWhen: (values) => values['nichtAnsetzbar'] === true || (typeof values['nichtAnsetzbareKostenart'] === 'string' && values['nichtAnsetzbareKostenart'] !== ''),
      hint: 'Aus dem Regelwerk; dessen Hinweis gilt, wenn unten keiner steht. Für eine eigene Kostenart leer lassen und den Grund als Hinweis schreiben.',
    },
    {
      name: 'veranlagungZeile',
      label: 'Zeile der Arbeitnehmerveranlagung',
      kind: 'select',
      wide: true,
      options: veranlagungZeileOptions,
      emptyLabel: 'Keine – zählt dort nicht',
      // Only a Privatperson has a Veranlagung; a line set elsewhere stays visible, so that it can be removed.
      showWhen: (values, context) => context.veranlagung || (typeof values['veranlagungZeile'] === 'string' && values['veranlagungZeile'] !== ''),
      hint: 'Gilt für jedes Jahr. Eine Einnahme in einer Zeile der Werbungskosten ist ein Ersatz und mindert sie; bei den Nebeneinkünften zählen beide Seiten.',
    },
    {
      name: 'hinweis',
      label: 'Hinweis',
      kind: 'textarea',
      maxLength: 2000,
      wide: true,
      hint: 'Erscheint, wenn die Kategorie gewählt wird, etwa warum sie nicht angesetzt wird oder was dabei zu beachten ist.',
    },
    note,
  ],
  label: (data) => text(data['name']),
  sub: (data, _lookup, regeln, context) => {
    const zeilen = (data['auswertungszeilen'] as { jahr: number; zeile: string }[] | undefined) ?? []
    const kennzahlen = (data['kennzahlen'] as { jahr: number; formular: string; kennzahl: string }[] | undefined) ?? []
    const latest = zeilen.at(-1)
    const veranlagung = text(data['veranlagungZeile'])
    const fehlend = veranlagung ? '' : ohneBetrieb(context) ? 'keine Zeile der Veranlagung' : 'keine Zeile der Auswertung'
    return join(
      text(data['kind']),
      // A Kategorie of the Veranlagung needs no line of the Einnahmen-Ausgaben-Rechnung, so its absence is not named.
      data['nichtAnsetzbar'] ? '' : latest ? `${latest.jahr}: ${regeln.zeile(latest.jahr, latest.zeile)}` : fehlend,
      veranlagung ? `L 1: ${zeileName(veranlagung)}` : '',
      typeof data['ueblicherPrivatanteilProzent'] === 'number' ? `üblich ${formatPercent(data['ueblicherPrivatanteilProzent'])} privat` : '',
      ...kennzahlen.map((entry) => `${entry.jahr}: ${entry.formular} ${entry.kennzahl}`),
    )
  },
  badges: (data) => [
    ...(data['nichtAnsetzbar'] ? ['Nicht ansetzbar'] : []),
    ...(data['regelmaessigWiederkehrend'] ? ['Regelmäßig wiederkehrend'] : []),
    ...(data['isActive'] ? [] : ['Nicht mehr in Verwendung']),
  ],
}

export const geschaeftspartner: ResourceDef = {
  path: 'geschaeftspartner',
  title: 'Geschäftspartner',
  singular: 'Geschäftspartner',
  newLabel: 'Neuer Geschäftspartner',
  lead: 'Kunden und Lieferanten. Name und Anschrift stehen so auf Rechnungen. IBANs und Absenderadressen dienen dazu, Bankzeilen und E-Mails zuzuordnen.',
  emptyText: 'Noch kein Geschäftspartner erfasst.',
  fields: [
    { name: 'name', label: 'Name', kind: 'text', required: true, maxLength: 200, wide: true, hint: 'Wie auf der Rechnung, etwa mit Rechtsform: „Anlagenbau Muster GmbH“.' },
    { name: 'isCustomer', label: 'Kunde', kind: 'checkbox' },
    { name: 'isSupplier', label: 'Lieferant', kind: 'checkbox' },
    {
      name: 'uid',
      label: 'UID-Nummer',
      kind: 'text',
      placeholder: 'ATU12345678',
      maxLength: 20,
      hint: 'Bei Unternehmen; auf Rechnungen über 10.000 € brutto vorgeschrieben.',
    },
    { name: 'country', label: 'Land', kind: 'text', hint: 'Zwei Buchstaben, z. B. AT oder DE.', maxLength: 2, initial: 'AT' },
    { name: 'addressAddition', label: 'Adresszusatz', kind: 'text', placeholder: 'z. Hd. Buchhaltung', maxLength: 200, wide: true, hint: 'Optional; steht auf Rechnungen zwischen Name und Straße.' },
    ...address,
    { name: 'email', label: 'E-Mail-Adresse', kind: 'email', maxLength: 256 },
    { name: 'defaultKategorieId', label: 'Übliche Kategorie', kind: 'reference', reference: 'kategorien', hint: 'Wird bei neuen Buchungen vorgeschlagen.' },
    {
      name: 'defaultSteuerschluessel',
      label: 'Üblicher Steuerschlüssel',
      kind: 'steuerschluessel',
      // A customer gets Einnahmen, a supplier Ausgaben; for both or neither every key is offered.
      seite: (values) => (values['isCustomer'] === true) === (values['isSupplier'] === true) ? undefined : values['isCustomer'] === true ? 'Einnahme' : 'Ausgabe',
      hint: 'Wird bei neuen Buchungen vorgeschlagen.',
    },
    { name: 'ibans', label: 'IBANs', kind: 'lines', hint: 'Eine je Zeile.', wide: true },
    { name: 'senderAddresses', label: 'Absenderadressen von Rechnungen', kind: 'lines', hint: 'Eine E-Mail-Adresse je Zeile.', wide: true },
    note,
  ],
  label: (data) => text(data['name']),
  sub: (data, lookup) =>
    join(
      data['isCustomer'] && data['isSupplier'] ? 'Kunde und Lieferant' : data['isCustomer'] ? 'Kunde' : data['isSupplier'] ? 'Lieferant' : '',
      text(data['city']),
      text(data['uid']),
      lookup('kategorien', data['defaultKategorieId']),
      text(data['defaultSteuerschluessel']),
    ),
}

export const vorlagen: ResourceDef = {
  path: 'vorlagen',
  title: 'Vorlagen',
  singular: 'Vorlage',
  newLabel: 'Neue Vorlage',
  lead: 'Buchungen, die regelmäßig kommen, etwa die monatliche Gutschrift für den eingespeisten Strom. Fehlt eine, steht sie unter „Fehlt noch“, und aus der Vorlage ist sie mit wenigen Angaben erfasst.',
  emptyText: 'Noch keine Vorlage erfasst.',
  fields: [
    { name: 'bezeichnung', label: 'Bezeichnung', kind: 'text', required: true, placeholder: 'z. B. Gutschrift Einspeisung', maxLength: 200, wide: true },
    { name: 'art', label: 'Art', kind: 'select', required: true, options: artOptions },
    { name: 'geschaeftspartnerId', label: 'Geschäftspartner', kind: 'reference', reference: 'geschaeftspartner', required: true },
    { name: 'kategorieId', label: 'Kategorie', kind: 'reference', reference: 'kategorien', required: true },
    {
      name: 'steuerschluessel',
      label: 'Steuerschlüssel',
      kind: 'steuerschluessel',
      required: true,
      seite: seiteAus('art'),
      hint: 'Wie die Buchung versteuert wird; daraus werden Netto und Umsatzsteuer berechnet.',
    },
    { name: 'rhythmus', label: 'Rhythmus', kind: 'select', required: true, options: rhythmusOptions, initial: 'Monatlich' },
    { name: 'erwartetBrutto', label: 'Erwarteter Bruttobetrag', kind: 'money', required: true, hint: 'Damit beginnt eine Buchung aus der Vorlage; der Betrag laut Beleg gilt.' },
    { name: 'zahlungsweg', label: 'Zahlungsweg', kind: 'select', required: true, options: zahlungswegOptions, initial: 'Bank' },
    { name: 'technischeAnlageId', label: 'Anlage', kind: 'reference', reference: 'anlagen', hint: 'Wenn die Buchung zu genau einer Anlage gehört, etwa die Gutschrift eines Zählpunkts.' },
    { name: 'privatanteilProzent', label: 'Privatanteil', kind: 'percent', hint: 'Nur bei Ausgaben: der Teil, der privat genutzt wird, etwa beim Handy.' },
    { name: 'erwartetAb', label: 'Erwartet ab', kind: 'date', required: true, hint: 'Ab diesem Tag fällt auf, wenn eine Buchung fehlt.' },
    { name: 'isActive', label: 'In Verwendung', kind: 'checkbox', initial: true, hint: 'Ohne Häkchen wird nichts mehr erwartet.' },
    note,
  ],
  label: (data) => text(data['bezeichnung']),
  sub: (data, lookup) =>
    join(
      lookup('geschaeftspartner', data['geschaeftspartnerId']),
      optionLabel(rhythmusOptions, data['rhythmus']),
      typeof data['erwartetBrutto'] === 'number' ? formatEuro(data['erwartetBrutto']) : '',
      text(data['steuerschluessel']),
      typeof data['privatanteilProzent'] === 'number' && data['privatanteilProzent'] > 0 ? `${formatPercent(data['privatanteilProzent'])} privat` : '',
    ),
  badges: (data) => (data['isActive'] ? [] : ['Nicht mehr in Verwendung']),
}

export const standorte: ResourceDef = {
  path: 'standorte',
  title: 'Standorte',
  singular: 'Standort',
  newLabel: 'Neuer Standort',
  emptyText: 'Noch kein Standort erfasst.',
  fields: [{ name: 'name', label: 'Name', kind: 'text', required: true, maxLength: 100, wide: true }, ...address, note],
  label: (data) => text(data['name']),
  sub: (data) => join(text(data['street']), join(text(data['postalCode']), text(data['city'])).replace(' · ', ' ')),
}

const anlageKinds = [
  { value: 'Photovoltaik', label: 'Photovoltaik' },
  { value: 'Speicher', label: 'Speicher' },
  { value: 'Sonstige', label: 'Sonstige' },
] as const

const einspeisungOptions = [
  { value: 'Volleinspeisung', label: 'Volleinspeisung' },
  { value: 'Ueberschuss', label: 'Überschusseinspeisung' },
  { value: 'Keine', label: 'Keine Einspeisung' },
] as const

export const anlagen: ResourceDef = {
  path: 'anlagen',
  title: 'Anlagen',
  singular: 'Anlage',
  newLabel: 'Neue Anlage',
  lead: 'Was technisch an einem Standort steht. Was es gekostet hat und wie es abgeschrieben wird, gehört zum Anlagenverzeichnis.',
  emptyText: 'Noch keine Anlage erfasst.',
  fields: [
    { name: 'name', label: 'Name', kind: 'text', required: true, maxLength: 100, wide: true },
    { name: 'standortId', label: 'Standort', kind: 'reference', reference: 'standorte', required: true },
    { name: 'kind', label: 'Art', kind: 'select', required: true, options: anlageKinds },
    { name: 'powerKwp', label: 'Leistung', kind: 'number', unit: 'kWp' },
    { name: 'capacityKwh', label: 'Speicherkapazität', kind: 'number', unit: 'kWh' },
    { name: 'einspeisung', label: 'Einspeisung', kind: 'select', required: true, options: einspeisungOptions },
    { name: 'inOperationSince', label: 'In Betrieb seit', kind: 'date' },
    note,
  ],
  label: (data) => text(data['name']),
  sub: (data, lookup) =>
    join(
      lookup('standorte', data['standortId']),
      typeof data['powerKwp'] === 'number' ? `${formatAmount(data['powerKwp'])} kWp` : '',
      typeof data['capacityKwh'] === 'number' ? `${formatAmount(data['capacityKwh'])} kWh` : '',
      optionLabel(einspeisungOptions, data['einspeisung']),
    ),
}

export const zaehlpunkte: ResourceDef = {
  path: 'zaehlpunkte',
  title: 'Zählpunkte',
  singular: 'Zählpunkt',
  newLabel: 'Neuer Zählpunkt',
  lead: 'Die Zähler, wie der Netzbetreiber sie führt. Die 33-stellige Nummer kann später nachgetragen werden.',
  emptyText: 'Noch kein Zählpunkt erfasst.',
  fields: [
    { name: 'label', label: 'Bezeichnung', kind: 'text', required: true, placeholder: 'z. B. Einspeisung Garage', maxLength: 100, wide: true },
    { name: 'standortId', label: 'Standort', kind: 'reference', reference: 'standorte', required: true },
    {
      name: 'direction',
      label: 'Richtung',
      kind: 'select',
      required: true,
      options: [
        { value: 'Einspeisung', label: 'Einspeisung' },
        { value: 'Bezug', label: 'Bezug' },
      ],
    },
    { name: 'number', label: 'Zählpunktnummer', kind: 'text', hint: 'Beginnt mit AT und hat 33 Zeichen.', maxLength: 45, wide: true },
    { name: 'technischeAnlageId', label: 'Anlage', kind: 'reference', reference: 'anlagen', hint: 'Wenn der Zähler genau eine Anlage misst.' },
    { name: 'netzbetreiber', label: 'Netzbetreiber', kind: 'text', maxLength: 100 },
    note,
  ],
  label: (data) => text(data['label']),
  sub: (data, lookup) => join(text(data['direction']), lookup('standorte', data['standortId']), lookup('anlagen', data['technischeAnlageId']), text(data['number'])),
}

/** Fields of the one record with name, address and tax numbers of the Mandant. */
export const mandantFields: FieldDef[] = [
  { name: 'officialName', label: 'Bezeichnung laut Finanzamt', kind: 'text', hint: 'So, wie der Mandant auf Bescheiden und Rechnungen heißt.', maxLength: 200, wide: true },
  { name: 'legalForm', label: 'Rechtsform', kind: 'text', placeholder: 'z. B. Gesellschaft bürgerlichen Rechts', maxLength: 100 },
  { name: 'foundedOn', label: 'Gegründet am', kind: 'date' },
  ...address,
  { name: 'phone', label: 'Telefon', kind: 'text', maxLength: 40 },
  { name: 'email', label: 'E-Mail-Adresse', kind: 'email', maxLength: 256 },
  { name: 'steuernummer', label: 'Steuernummer', kind: 'text', maxLength: 40 },
  { name: 'finanzamt', label: 'Finanzamt', kind: 'text', maxLength: 100 },
  { name: 'uid', label: 'UID-Nummer', kind: 'text', placeholder: 'ATU12345678', maxLength: 20 },
  { name: 'gln', label: 'GLN', kind: 'text', hint: '13 Ziffern; nur nötig, wenn ein Partner sie verlangt.', maxLength: 13 },
  note,
]

/** AT61 1904 3002 3457 3201: easier to compare with a bank statement. */
export function formatIban(iban: string): string {
  return iban.replace(/(.{4})/g, '$1 ').trim()
}
