import { z } from 'zod'
import { lohnzettelArten, type LohnzettelEingabe, type LohnzettelView } from '../api/lohnzettel.ts'
import { kennzahlen, tageImZeitraum, telearbeit, type KennzahlFeld } from './texte.ts'

// The form of a Lohnzettel: its values, the checks that mirror the server's, and the way to the
// input the server takes. The server checks everything again and has the last word.

const betrag = z.number().nullable()

const pflichtBetraege = ['bruttobezuege', 'steuerpflichtigeBezuege', 'anrechenbareLohnsteuer'] as const satisfies readonly KennzahlFeld[]

/** The longest name of a paying office and the longest note the server keeps. */
const maxStelle = 200
const maxNotiz = 2000
const maxTage = 366

/** The form's checks for a Lohnzettel of `jahr`. */
export function lohnzettelSchema(jahr: number) {
  return z
    .object({
      bezugsauszahlendeStelle: z
        .string()
        .trim()
        .min(1, 'Bitte angeben, wer ausgezahlt hat, wie oben am Lohnzettel, zum Beispiel „Muster Software GmbH“.')
        .max(maxStelle, `Bitte höchstens ${maxStelle} Zeichen.`),
      art: z.enum(lohnzettelArten),
      von: z.string(),
      bis: z.string(),
      bruttobezuege: betrag,
      steuerpflichtigeBezuege: betrag,
      anrechenbareLohnsteuer: betrag,
      steuerfreieBezuege: betrag,
      sonstigeBezuege: betrag,
      svBeitraegeSonstigeBezuege: betrag,
      svBeitraegeLaufendeBezuege: betrag,
      uebrigeAbzuege: betrag,
      homeofficeTage: z.string(),
      homeofficePauschaleArbeitgeber: betrag,
      pendlerpauschale: betrag,
      pendlereuro: betrag,
      belegId: z.string(),
      notiz: z.string().max(maxNotiz, `Bitte höchstens ${maxNotiz} Zeichen.`),
    })
    .superRefine((werte, context) => {
      const fehler = (path: keyof LohnzettelWerte, message: string) => context.addIssue({ code: 'custom', path: [path], message })
      const imJahr = (tag: string) => tag.startsWith(`${jahr}-`)

      if (werte.von === '') fehler('von', 'Bitte den ersten Tag des Zeitraums angeben, wie am Lohnzettel.')
      else if (!imJahr(werte.von)) fehler('von', 'Der Tag muss im Jahr des Lohnzettels liegen.')
      if (werte.bis === '') fehler('bis', 'Bitte den letzten Tag des Zeitraums angeben, wie am Lohnzettel.')
      else if (!imJahr(werte.bis)) fehler('bis', 'Der Tag muss im Jahr des Lohnzettels liegen.')
      else if (werte.von !== '' && werte.bis < werte.von) fehler('bis', '„Bis“ darf nicht vor „Von“ liegen.')

      for (const feld of pflichtBetraege) {
        if (werte[feld] === null) fehler(feld, `Bitte den Betrag aus Kennzahl ${kennzahlen[feld].kennzahl} angeben; steht dort nichts, 0 eintragen.`)
      }
      const { bruttobezuege, steuerpflichtigeBezuege } = werte
      if (bruttobezuege !== null && steuerpflichtigeBezuege !== null && steuerpflichtigeBezuege > bruttobezuege) {
        fehler(
          'steuerpflichtigeBezuege',
          'Die steuerpflichtigen Bezüge (Kennzahl 245) können nicht höher sein als die Bruttobezüge (Kennzahl 210). Bitte beide Beträge am Lohnzettel prüfen.',
        )
      }

      const text = werte.homeofficeTage.trim()
      if (text !== '') {
        const tage = /^\d{1,3}$/.test(text) ? Number(text) : Number.NaN
        const imZeitraum = tageImZeitraum(werte.von, werte.bis)
        if (!Number.isInteger(tage) || tage > maxTage) fehler('homeofficeTage', `Bitte eine ganze Zahl zwischen 0 und ${maxTage} angeben.`)
        else if (imZeitraum > 0 && tage > imZeitraum) {
          fehler('homeofficeTage', `Der Zeitraum von „Von“ bis „Bis“ hat nur ${imZeitraum} Tage; mehr ${telearbeit(jahr).tage} kann es nicht geben.`)
        }
      }
    })
}

export type LohnzettelWerte = z.infer<ReturnType<typeof lohnzettelSchema>>

/** Where the server's field names land in the form: they are the same, except the year and the version, which the form has not. */
export const feldVomServer = (name: string): keyof LohnzettelWerte | undefined =>
  formFelder.has(name) ? (name as keyof LohnzettelWerte) : undefined

const formFelder: ReadonlySet<string> = new Set(Object.keys(leereWerte(2000)))

function leereWerte(jahr: number): LohnzettelWerte {
  return {
    bezugsauszahlendeStelle: '',
    art: 'Arbeitgeber',
    von: `${jahr}-01-01`,
    bis: `${jahr}-12-31`,
    bruttobezuege: null,
    steuerpflichtigeBezuege: null,
    anrechenbareLohnsteuer: null,
    steuerfreieBezuege: null,
    sonstigeBezuege: null,
    svBeitraegeSonstigeBezuege: null,
    svBeitraegeLaufendeBezuege: null,
    uebrigeAbzuege: null,
    homeofficeTage: '',
    homeofficePauschaleArbeitgeber: null,
    pendlerpauschale: null,
    pendlereuro: null,
    belegId: '',
    notiz: '',
  }
}

/**
 * The form's values: for a new Lohnzettel the whole year and every amount empty; for a stored one as entered. An
 * optional amount stored as 0 shows as empty, as it was most likely left empty.
 */
export function werteAus(lohnzettel: LohnzettelView | null, jahr: number): LohnzettelWerte {
  if (!lohnzettel) return leereWerte(jahr)
  const freiwillig = (wert: number) => (wert === 0 ? null : wert)
  return {
    bezugsauszahlendeStelle: lohnzettel.bezugsauszahlendeStelle,
    art: lohnzettel.art,
    von: lohnzettel.von,
    bis: lohnzettel.bis,
    bruttobezuege: lohnzettel.bruttobezuege,
    steuerpflichtigeBezuege: lohnzettel.steuerpflichtigeBezuege,
    anrechenbareLohnsteuer: lohnzettel.anrechenbareLohnsteuer,
    steuerfreieBezuege: freiwillig(lohnzettel.steuerfreieBezuege),
    sonstigeBezuege: freiwillig(lohnzettel.sonstigeBezuege),
    svBeitraegeSonstigeBezuege: freiwillig(lohnzettel.svBeitraegeSonstigeBezuege),
    svBeitraegeLaufendeBezuege: freiwillig(lohnzettel.svBeitraegeLaufendeBezuege),
    uebrigeAbzuege: freiwillig(lohnzettel.uebrigeAbzuege),
    homeofficeTage: lohnzettel.homeofficeTage === 0 ? '' : String(lohnzettel.homeofficeTage),
    homeofficePauschaleArbeitgeber: freiwillig(lohnzettel.homeofficePauschaleArbeitgeber),
    pendlerpauschale: freiwillig(lohnzettel.pendlerpauschale),
    pendlereuro: freiwillig(lohnzettel.pendlereuro),
    belegId: lohnzettel.belegId ?? '',
    notiz: lohnzettel.notiz ?? '',
  }
}

/** What goes to the server. Empty optional amounts and days go as null, which the server takes as 0. */
export function eingabeAusWerten(werte: LohnzettelWerte, jahr: number, version?: number): LohnzettelEingabe {
  const leer = (text: string) => (text.trim() === '' ? null : text.trim())
  const tage = werte.homeofficeTage.trim()
  return {
    jahr,
    bezugsauszahlendeStelle: werte.bezugsauszahlendeStelle.trim(),
    art: werte.art,
    von: werte.von,
    bis: werte.bis,
    bruttobezuege: werte.bruttobezuege,
    steuerfreieBezuege: werte.steuerfreieBezuege,
    sonstigeBezuege: werte.sonstigeBezuege,
    svBeitraegeSonstigeBezuege: werte.svBeitraegeSonstigeBezuege,
    svBeitraegeLaufendeBezuege: werte.svBeitraegeLaufendeBezuege,
    uebrigeAbzuege: werte.uebrigeAbzuege,
    steuerpflichtigeBezuege: werte.steuerpflichtigeBezuege,
    anrechenbareLohnsteuer: werte.anrechenbareLohnsteuer,
    pendlerpauschale: werte.pendlerpauschale,
    pendlereuro: werte.pendlereuro,
    homeofficeTage: tage === '' ? null : Number(tage),
    homeofficePauschaleArbeitgeber: werte.homeofficePauschaleArbeitgeber,
    belegId: leer(werte.belegId),
    notiz: leer(werte.notiz),
    version,
  }
}
