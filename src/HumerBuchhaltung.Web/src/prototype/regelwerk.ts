import type { KennzahlNummer, Steuerschluessel, SteuerschluesselKey } from './model.ts'

// A provisional rule set for 2026, just enough for the prototype screens. Stage 1 (S1-1) builds the
// real one per Veranlagungsjahr in the Fachkern, with a test for every assignment; wording and
// assignments here are placeholders to look at, not tax advice.

export const steuerschluessel: readonly Steuerschluessel[] = [
  {
    key: 'USt20',
    art: 'Einnahme',
    label: '20 % USt',
    erklaerung: 'Normalsteuersatz für Lieferungen und Leistungen im Inland.',
    satzProzent: 20,
    kennzahl: '022',
  },
  {
    key: 'USt10',
    art: 'Einnahme',
    label: '10 % USt',
    erklaerung: 'Ermäßigter Steuersatz, etwa für Lebensmittel oder Vermietung zu Wohnzwecken.',
    satzProzent: 10,
    kennzahl: '029',
  },
  {
    key: 'USt0',
    art: 'Einnahme',
    label: '0 % USt',
    erklaerung: 'Nullsteuersatz, etwa beim Verkauf von Photovoltaikmodulen an Private.',
    satzProzent: 0,
  },
  {
    key: 'RC',
    art: 'Einnahme',
    label: 'Übergang der Steuerschuld (Stromlieferung)',
    erklaerung: 'Strom an einen Wiederverkäufer: Die Umsatzsteuer schuldet der Abnehmer, auf der Gutschrift steht keine.',
    satzProzent: 0,
    kennzahl: '021',
  },
  {
    key: 'VSt20',
    art: 'Ausgabe',
    label: '20 % Vorsteuer',
    erklaerung: 'Rechnung mit 20 % Umsatzsteuer; sie wird als Vorsteuer vom Finanzamt zurückgeholt.',
    satzProzent: 20,
    kennzahl: '060',
  },
  {
    key: 'VSt10',
    art: 'Ausgabe',
    label: '10 % Vorsteuer',
    erklaerung: 'Rechnung mit 10 % Umsatzsteuer, etwa Speisen im Gasthaus.',
    satzProzent: 10,
    kennzahl: '060',
  },
  {
    key: 'VSt0',
    art: 'Ausgabe',
    label: 'Ohne Vorsteuer',
    erklaerung: 'Keine Umsatzsteuer auf dem Beleg, etwa Versicherungen, Bankspesen oder Gebühren.',
    satzProzent: 0,
  },
]

export function steuerschluesselVon(key: SteuerschluesselKey): Steuerschluessel {
  const found = steuerschluessel.find((entry) => entry.key === key)
  if (!found) throw new Error(`Unknown Steuerschluessel ${key}.`)
  return found
}

/** Label and short explanation of each UVA Kennzahl, in FinanzOnline order. Wording is provisional. */
export const kennzahlen: readonly { nummer: KennzahlNummer; label: string; erklaerung: string }[] = [
  {
    nummer: '000',
    label: 'Gesamtbetrag der Lieferungen und Leistungen',
    erklaerung: 'Alle Einnahmen des Zeitraums ohne Umsatzsteuer, auch die mit Übergang der Steuerschuld.',
  },
  {
    nummer: '021',
    label: 'Davon Übergang der Steuerschuld',
    erklaerung: 'Einnahmen, für die der Abnehmer die Umsatzsteuer schuldet, hier die Stromgutschriften.',
  },
  {
    nummer: '022',
    label: 'Davon zu versteuern mit 20 %',
    erklaerung: 'Einnahmen mit Normalsteuersatz; daneben die Umsatzsteuer darauf.',
  },
  {
    nummer: '029',
    label: 'Davon zu versteuern mit 10 %',
    erklaerung: 'Einnahmen mit ermäßigtem Steuersatz; daneben die Umsatzsteuer darauf.',
  },
  {
    nummer: '060',
    label: 'Gesamtbetrag der Vorsteuern',
    erklaerung: 'Die Umsatzsteuer auf den Ausgaben, die zurückgeholt werden kann, ohne Privatanteile.',
  },
  {
    nummer: '095',
    label: 'Zahllast oder Gutschrift',
    erklaerung: 'Umsatzsteuer abzüglich Vorsteuer. Ein Minus ist ein Guthaben, das das Finanzamt überweist.',
  },
]
