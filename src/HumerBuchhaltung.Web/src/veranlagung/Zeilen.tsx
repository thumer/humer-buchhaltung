import { Link } from '@tanstack/react-router'
import { useState, type ReactNode } from 'react'
import type {
  VeranlagungGruppe,
  VeranlagungHinweis,
  VeranlagungHinweisCode,
  VeranlagungNebeneinkuenfte,
  VeranlagungReferenz,
  VeranlagungSchritt,
  VeranlagungVorjahrZeile,
  VeranlagungZeileView,
} from '../api/veranlagung.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { cx } from '../ui/cx.ts'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Badge } from '../ui/Feedback.tsx'
import { formatCount, formatDate, formatEuro, formatPercent } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { gruppenNamen, kzText, schrittNamen, telearbeit, type TelearbeitBegriffe } from './texte.ts'

// „In FinanzOnline eintragen“: per group of the L 1 one row per line with its Kennzahl and the amount to enter, set large,
// and how the server got there (Herleitung), step by step. Every amount is the server's; nothing is added up here.

const gruppenFolge: readonly VeranlagungGruppe[] = ['Werbungskosten', 'Sonderausgaben', 'AussergewoehnlicheBelastungen', 'Einkuenfte']

/** Notes of the server shown at their line rather than in the list of notes: the quiet ones about a line that is shown. */
export function hinweisBeiZeile(hinweis: VeranlagungHinweis, zeilen: readonly VeranlagungZeileView[]): boolean {
  return hinweis.schwere === 'Hinweis' && hinweis.zeile !== null && zeilen.some((zeile) => zeile.code === hinweis.zeile)
}

export function Zeilen({
  zeilen,
  hinweise,
  vorjahr,
  nebeneinkuenfte,
}: {
  zeilen: readonly VeranlagungZeileView[]
  hinweise: readonly VeranlagungHinweis[]
  vorjahr: { jahr: number; zeilen: readonly VeranlagungVorjahrZeile[] } | null
  nebeneinkuenfte: VeranlagungNebeneinkuenfte | null
}) {
  return (
    <div className="grid gap-8">
      {gruppenFolge.map((gruppe) => {
        const inGruppe = zeilen.filter((zeile) => zeile.gruppe === gruppe)
        if (inGruppe.length === 0) return null
        return (
          <section key={gruppe} aria-label={gruppenNamen[gruppe]}>
            <h3>{gruppenNamen[gruppe]}</h3>
            <ul className="mt-2 border-t border-line">
              {inGruppe.map((zeile) => (
                <ZeileEintrag
                  key={zeile.code}
                  zeile={zeile}
                  hinweise={hinweise.filter((hinweis) => hinweis.zeile === zeile.code && hinweisBeiZeile(hinweis, zeilen))}
                  vorjahr={vorjahr}
                  nebeneinkuenfte={nebeneinkuenfte}
                />
              ))}
            </ul>
          </section>
        )
      })}
    </div>
  )
}

/** Notes of the server that say themselves what to enter for their line. */
const sagtWasEintragen: ReadonlySet<VeranlagungHinweisCode> = new Set([
  'AutomatischUebermittelt',
  'NurWennNichtImLohnzettel',
  'DigitaleArbeitsmittelGekuerzt',
  'MobiliarVortragNichtEintragen',
  'NebeneinkuenfteSteuerfrei',
  'NebeneinkuenfteMitE1',
])

/** What happens with the line in FinanzOnline, in words; null where „eintragen“ is all there is to say. */
function erfassungSatz(zeile: VeranlagungZeileView, nebeneinkuenfte: VeranlagungNebeneinkuenfte | null, begriffe: TelearbeitBegriffe): string | null {
  switch (zeile.erfassung) {
    case 'AutomatischUebermittelt':
      return 'Übermittelt der Empfänger selbst an das Finanzamt; die Kennzahl ist nur für einen abweichenden Betrag.'
    case 'AndereErklaerung':
      return nebeneinkuenfte?.erklaerungE1
        ? 'Gehört nicht in die L 1, sondern in die Einkommensteuererklärung (Formular E 1).'
        : 'Gehört nicht in die L 1. Mehr dazu unter „Nebeneinkünfte“.'
    case 'EintragenWennNichtImLohnzettel':
      return 'Nur eintragen, soweit der Arbeitgeber es nicht schon bei der Lohnverrechnung abgezogen hat – bitte am Lohnzettel nachsehen.'
    case 'Eintragen':
      if (zeile.einzutragen === zeile.anzusetzen) return null
      if (zeile.code === 'DigitaleArbeitsmittel') return `Ungekürzt eintragen; das Finanzamt kürzt selbst um ${begriffe.diePauschale}.`
      if (zeile.code === 'ErgonomischesMobiliar') {
        return zeile.einzutragen === 0
          ? 'Dieses Jahr nichts eintragen; den Vortrag aus Vorjahren rechnet das Finanzamt selbst.'
          : 'Nur die Ausgaben dieses Jahres eintragen; Höchstbetrag und Vortrag rechnet das Finanzamt selbst.'
      }
      return null
  }
}

function ZeileEintrag({
  zeile,
  hinweise,
  vorjahr,
  nebeneinkuenfte,
}: {
  zeile: VeranlagungZeileView
  /** The quiet notes of the server about this line. */
  hinweise: readonly VeranlagungHinweis[]
  vorjahr: { jahr: number; zeilen: readonly VeranlagungVorjahrZeile[] } | null
  nebeneinkuenfte: VeranlagungNebeneinkuenfte | null
}) {
  const [offen, setOffen] = useState(false)
  const begriffe = telearbeit(useJahr())
  // Where a note of the server already says what to enter, it stands alone; otherwise a sentence from here comes first.
  const satz = hinweise.some((hinweis) => sagtWasEintragen.has(hinweis.code)) ? null : erfassungSatz(zeile, nebeneinkuenfte, begriffe)
  const imVorjahr = vorjahr?.zeilen.find((eintrag) => eintrag.code === zeile.code)

  return (
    <li className="grid gap-3 border-b border-line py-4">
      <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-2">
        <div className="min-w-0 flex-[1_1_18rem]">
          {zeile.kennzahl ? <p className="text-sm font-semibold text-ink-muted tabular-nums">{kzText(zeile.kennzahl)}</p> : null}
          <p className="font-semibold [overflow-wrap:anywhere]">{zeile.name}</p>
          {satz ? <p className="mt-1 max-w-prose text-sm text-ink-muted">{satz}</p> : null}
          {hinweise.map((hinweis, index) => (
            <p key={`${hinweis.code}-${index}`} className="mt-1 max-w-prose text-sm text-ink-muted">
              {hinweis.text} <HinweisVerweis hinweis={hinweis} />
            </p>
          ))}
        </div>
        <div className="grid justify-items-end text-right max-sm:w-full max-sm:grid-cols-[1fr_auto] max-sm:items-baseline max-sm:justify-items-start">
          <Eintrag zeile={zeile} nebeneinkuenfte={nebeneinkuenfte} />
          {zeile.anzusetzen !== zeile.einzutragen ? (
            <span className="text-sm text-ink-muted max-sm:col-span-2 max-sm:justify-self-end">angesetzt {formatEuro(zeile.anzusetzen)}</span>
          ) : null}
          {/* The year before quietly beside it: what was to be entered then. */}
          {vorjahr ? (
            <span className="text-sm text-ink-muted max-sm:col-span-2 max-sm:justify-self-end">
              {vorjahr.jahr}: {imVorjahr && imVorjahr.vorjahr !== 0 ? formatEuro(imVorjahr.vorjahr) : 'nichts'}
            </span>
          ) : null}
        </div>
      </div>
      <Disclosure
        label={offen ? 'Herleitung ausblenden' : 'Herleitung anzeigen'}
        summary={zeile.herleitung.length > 0 ? undefined : 'Keine Schritte.'}
        open={offen}
        onOpenChange={setOffen}
      >
        <Herleitung schritte={zeile.herleitung} name={zeile.name} />
      </Disclosure>
    </li>
  )
}

/**
 * The figure for FinanzOnline, large: the amount to enter, or in words why nothing is entered – transmitted by the
 * recipient, declared elsewhere, or 0 this year.
 */
function Eintrag({ zeile, nebeneinkuenfte }: { zeile: VeranlagungZeileView; nebeneinkuenfte: VeranlagungNebeneinkuenfte | null }) {
  const [label, nichts] =
    zeile.erfassung === 'AutomatischUebermittelt'
      ? ['wird übermittelt', 'nicht eintragen']
      : zeile.erfassung === 'AndereErklaerung'
        ? [nebeneinkuenfte?.erklaerungE1 ? 'gehört ins Formular E 1' : 'gehört nicht in die L 1', 'nicht eintragen']
        : zeile.einzutragen === 0
          ? ['einzutragen', 'nichts']
          : ['einzutragen', null]
  return (
    <>
      <span className="text-sm text-ink-muted">{label}</span>
      {nichts ? (
        <span className="text-xl font-semibold max-sm:justify-self-end">{nichts}</span>
      ) : (
        <Amount value={zeile.einzutragen} className="text-2xl font-semibold tracking-tight max-sm:justify-self-end" />
      )}
    </>
  )
}

/** The way from a note to what it is about: its Buchung or Arbeitsmittel, or entering the missing Lohnzettel. */
export function HinweisVerweis({ hinweis }: { hinweis: VeranlagungHinweis }) {
  const mandantId = useMandantId()
  if (hinweis.code === 'KeinLohnzettel') {
    return (
      <Link to="/m/$mandantId/lohnzettel" params={{ mandantId }}>
        Lohnzettel erfassen
      </Link>
    )
  }
  if (!hinweis.verweis) return null
  return <ReferenzLink referenz={hinweis.verweis}>{hinweis.verweis.art === 'Buchung' ? 'Zur Buchung' : 'Zum Arbeitsmittel'}</ReferenzLink>
}

/** The steps from the Belege to the amount, in the order the server calculated them. */
function Herleitung({ schritte, name }: { schritte: readonly VeranlagungSchritt[]; name: string }) {
  return (
    <ol aria-label={`Herleitung ${name}`} className="grid gap-2 rounded-control bg-sunken px-4 py-3">
      {schritte.map((schritt, index) => {
        const ergebnis = schritt.art === 'Summe' || schritt.art === 'Anzusetzen'
        return (
          <li
            key={index}
            className={cx('grid grid-cols-[minmax(0,1fr)_auto] items-baseline gap-x-4', ergebnis && 'border-t border-line-strong pt-2 font-semibold')}
          >
            <span className="min-w-0">
              <SchrittTitel schritt={schritt} />
              <SchrittDetails schritt={schritt} />
            </span>
            <Amount value={schritt.betrag} />
          </li>
        )
      })}
    </ol>
  )
}

function SchrittTitel({ schritt }: { schritt: VeranlagungSchritt }) {
  const begriffe = telearbeit(useJahr())
  if (schritt.referenz && ['Position', 'Abschreibung', 'Sofortabzug', 'Mobiliar'].includes(schritt.art)) {
    const art = schritt.art === 'Position' ? null : schrittNamen[schritt.art]
    return (
      <span className="block [overflow-wrap:anywhere]">
        {art ? `${art}: ` : null}
        <ReferenzLink referenz={schritt.referenz} />
      </span>
    )
  }
  return <span className="block">{schritt.art === 'KuerzungTelearbeit' ? `Gekürzt um ${begriffe.diePauschale}` : schrittNamen[schritt.art]}</span>
}

/** The small print of a step: dates, gross amounts, private shares, the plan of an Arbeitsmittel. */
function SchrittDetails({ schritt }: { schritt: VeranlagungSchritt }) {
  const teile: ReactNode[] = []
  const begriffe = telearbeit(useJahr())
  const privat = schritt.privatanteilProzent ? `davon ${formatPercent(schritt.privatanteilProzent)} privat` : null
  switch (schritt.art) {
    case 'Position':
      if (schritt.datum) teile.push(`bezahlt am ${formatDate(schritt.datum)}`)
      if (privat && schritt.ausgangsbetrag !== null) teile.push(`${formatEuro(schritt.ausgangsbetrag)} brutto, ${privat}`)
      break
    case 'Abschreibung': {
      const plan = schritt.abschreibung
      if (schritt.datum) teile.push(`in Betrieb seit ${formatDate(schritt.datum)}`)
      if (plan) {
        teile.push(`Anschaffungskosten ${formatEuro(plan.anschaffungskosten)}, ${formatCount(plan.nutzungsdauerJahre, 'Jahr', 'Jahre')} Nutzungsdauer, je Jahr ${formatEuro(plan.jahresbetrag)}`)
        teile.push(`${plan.halbesJahr ? 'halbe Jahresabschreibung (Halbjahresregel)' : 'Abschreibung im Jahr'} ${formatEuro(plan.abschreibungImJahr)}${privat ? `, ${privat}` : ''}`)
        teile.push(`Buchwert am Jahresende ${formatEuro(plan.buchwertEnde)}`)
      }
      break
    }
    case 'Sofortabzug':
    case 'Mobiliar':
      if (schritt.datum) teile.push(`in Betrieb seit ${formatDate(schritt.datum)}`)
      if (schritt.ausgangsbetrag !== null) teile.push(`Anschaffungskosten ${formatEuro(schritt.ausgangsbetrag)}${privat ? `, ${privat}` : ''}`)
      teile.push(schritt.art === 'Mobiliar' ? 'Mobiliar wird nicht abgeschrieben, sondern auf einmal angesetzt' : 'auf einmal angesetzt statt abgeschrieben (geringwertig oder ein Jahr Nutzungsdauer)')
      break
    case 'KuerzungTelearbeit':
    case 'MobiliarOhneVoraussetzung':
      if (schritt.tage !== null) teile.push(`${formatCount(schritt.tage, begriffe.tag, begriffe.tage)} laut Lohnzettel`)
      break
    case 'Hoechstbetrag':
      if (schritt.ausgangsbetrag !== null) teile.push(`höchstens ${formatEuro(schritt.ausgangsbetrag)} im Jahr`)
      break
    case 'MobiliarVortrag':
      if (schritt.ausgangsbetrag !== null) teile.push(`offen aus Vorjahren: ${formatEuro(schritt.ausgangsbetrag)}`)
      break
    default:
      break
  }
  if (schritt.rundung !== 0) teile.push('auf Cent gerundet')

  const ohneBeleg = schritt.mitBeleg === false
  if (teile.length === 0 && !ohneBeleg) return null
  return (
    <span className="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-sm font-normal text-ink-muted">
      {teile.length > 0 ? <span>{teile.join(' · ')}</span> : null}
      {ohneBeleg ? <Badge tone="warning">ohne Beleg</Badge> : null}
    </span>
  )
}

/** A Buchung opens in its form, a Wirtschaftsgut in the Arbeitsmittel (the asset register), in the same year. */
export function ReferenzLink({ referenz, children }: { referenz: VeranlagungReferenz; children?: ReactNode }) {
  const mandantId = useMandantId()
  return referenz.art === 'Buchung' ? (
    <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: referenz.id }}>
      {children ?? referenz.bezeichnung}
    </Link>
  ) : (
    <Link to="/m/$mandantId/anlagen" params={{ mandantId }} search={(previous) => ({ ...previous, wirtschaftsgut: referenz.id })}>
      {children ?? referenz.bezeichnung}
    </Link>
  )
}
