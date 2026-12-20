import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import type { Bankbewegung, BankNeueBuchung, BankVorschlag, KeinGeschaeftsfallGrund } from '../api/bank.ts'
import { Button, buttonLook } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Badge, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate, formatDateTime } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { Menu, MenuItem } from '../ui/Menu.tsx'
import { PostenZeile } from './Dialoge.tsx'
import { gemischt, grundText, istZuordnung, kurzText, richtung, standText, teileListe, vorschlagName } from './texte.ts'

/** What the page does for a step chosen on a line; dialogs and messages live there. */
export interface ZeileAktionen {
  zuordnen: (zeile: Bankbewegung, vorschlag: BankVorschlag) => void
  andere: (zeile: Bankbewegung) => void
  /** Without a prepared Buchung the form opens straight away. */
  neu: (zeile: Bankbewegung, neueBuchung: BankNeueBuchung | null) => void
  keinGeschaeftsfall: (zeile: Bankbewegung, grund: KeinGeschaeftsfallGrund | null) => void
  rueckbuchung: (zeile: Bankbewegung, vorschlag: BankVorschlag) => void
  zuruecknehmen: (zeile: Bankbewegung) => void
}

interface Schritt {
  label: string
  tun: () => void
}

/** The step a proposal leads to, in the words of its button. */
function schrittFuer(zeile: Bankbewegung, vorschlag: BankVorschlag, aktionen: ZeileAktionen): Schritt | null {
  if (istZuordnung(vorschlag)) return { label: 'Zuordnen', tun: () => aktionen.zuordnen(zeile, vorschlag) }
  switch (vorschlag.art) {
    case 'Rueckbuchung':
      return { label: 'Als Rückbuchung markieren', tun: () => aktionen.rueckbuchung(zeile, vorschlag) }
    case 'KeinGeschaeftsfall':
      return { label: 'Kein Geschäftsfall', tun: () => aktionen.keinGeschaeftsfall(zeile, vorschlag.grund) }
    case 'NeueBuchung':
      return { label: 'Buchung anlegen …', tun: () => aktionen.neu(zeile, vorschlag.neueBuchung) }
    default:
      return null
  }
}

/**
 * One bank line as a card, at every width: day, text in a few words, amount and where it stands. An open line shows its
 * best proposal with the reasons and the step it leads to; the others are a menu away on a phone. A cleared line says
 * what cleared it, when and by whom, and offers to take that back.
 */
export function BankZeile({
  mandantId,
  zeile,
  aktionen,
  beschaeftigt,
}: {
  mandantId: string
  zeile: Bankbewegung
  aktionen: ZeileAktionen
  /** A step on this line is under way. */
  beschaeftigt: boolean
}) {
  const [detailsOffen, setDetailsOffen] = useState(false)
  const [weitereOffen, setWeitereOffen] = useState(false)
  const stand = standText[zeile.stand]
  const offen = zeile.stand === 'Offen'
  const [bester, ...weitere] = zeile.vorschlaege
  const teile = teileListe(zeile.teile)

  return (
    <li className="grid gap-3 px-4 py-4 sm:px-5">
      <div className="grid grid-cols-[minmax(0,1fr)_auto] items-start gap-x-4 gap-y-1">
        <span className="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm text-ink-muted">
          <span className="tabular-nums">{formatDate(zeile.buchungsdatum)}</span>
          <Badge tone={stand.tone}>{stand.label}</Badge>
        </span>
        <span className="row-span-2 grid justify-items-end text-right">
          <Amount value={zeile.betrag} className="text-lg font-semibold" />
          <span className="text-sm text-ink-muted">{richtung(zeile.betrag)}</span>
        </span>
        <span className="line-clamp-2 font-semibold [overflow-wrap:anywhere]">{kurzText(zeile)}</span>
      </div>

      <Disclosure label="Details" open={detailsOffen} onOpenChange={setDetailsOffen}>
        <div className="grid gap-3 text-sm">
          <p className="[overflow-wrap:anywhere] whitespace-pre-line">{zeile.text}</p>
          {teile.length > 0 || zeile.valuta ? (
            <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-4 gap-y-1">
              {zeile.valuta ? (
                <>
                  <dt className="text-ink-muted">Valuta</dt>
                  <dd className="tabular-nums">{formatDate(zeile.valuta)}</dd>
                </>
              ) : null}
              {teile.map((teil) => (
                <div key={teil.label} className="contents">
                  <dt className="text-ink-muted">{teil.label}</dt>
                  <dd className="[overflow-wrap:anywhere]">{teil.wert}</dd>
                </div>
              ))}
            </dl>
          ) : null}
        </div>
      </Disclosure>

      {offen ? (
        <>
          {zeile.hinweis ? <p className="text-sm text-ink-muted">{zeile.hinweis}</p> : null}
          {bester ? <VorschlagAnsicht vorschlag={bester} /> : <p className="text-sm text-ink-muted">Kein Vorschlag. Bitte eine Buchung suchen, anlegen oder die Zeile als kein Geschäftsfall markieren.</p>}
          <Schritte zeile={zeile} bester={bester} aktionen={aktionen} beschaeftigt={beschaeftigt} />
          {weitere.length > 0 ? (
            <Disclosure
              label={`Weitere Vorschläge (${weitere.length})`}
              summary={weitere.map(vorschlagName).join(', ')}
              open={weitereOffen}
              onOpenChange={setWeitereOffen}
            >
              <ul className="grid gap-3">
                {weitere.map((vorschlag, index) => {
                  const schritt = schrittFuer(zeile, vorschlag, aktionen)
                  return (
                    <li key={index} className="grid gap-2">
                      <VorschlagAnsicht vorschlag={vorschlag} />
                      {schritt ? (
                        <div>
                          <Button size="sm" disabled={beschaeftigt} onClick={schritt.tun}>
                            {schritt.label}
                          </Button>
                        </div>
                      ) : null}
                    </li>
                  )
                })}
              </ul>
            </Disclosure>
          ) : null}
        </>
      ) : (
        <Geklaert mandantId={mandantId} zeile={zeile} beschaeftigt={beschaeftigt} onZuruecknehmen={() => aktionen.zuruecknehmen(zeile)} />
      )}
    </li>
  )
}

/** A proposal: what it is, why it fits, and the Buchungen or the line it names. */
function VorschlagAnsicht({ vorschlag }: { vorschlag: BankVorschlag }) {
  const neu = vorschlag.neueBuchung
  return (
    <div className="grid gap-2 rounded-control bg-sunken px-3.5 py-3">
      <p className="flex flex-wrap items-center gap-x-2 gap-y-1">
        <span className="font-semibold">Vorschlag: {vorschlagName(vorschlag)}</span>
        {vorschlag.eindeutig ? <Badge tone="accent">eindeutig</Badge> : null}
      </p>
      {vorschlag.begruendung.length > 0 ? (
        <ul className="grid gap-0.5 text-sm text-ink-muted">
          {vorschlag.begruendung.map((satz) => (
            <li key={satz}>{satz}</li>
          ))}
        </ul>
      ) : null}
      {vorschlag.posten.length > 0 ? (
        <ul className="grid gap-2">
          {vorschlag.posten.map((posten) => (
            <li key={posten.buchungId}>
              {/* A line that nets Buchungen of both directions: each part with its direction. */}
              <PostenZeile posten={posten} vorzeichen={gemischt(vorschlag)} />
            </li>
          ))}
        </ul>
      ) : null}
      {vorschlag.rueckbuchung ? (
        <p className="text-sm [overflow-wrap:anywhere]">
          Gegenzeile vom {formatDate(vorschlag.rueckbuchung.buchungsdatum)} über <Amount value={vorschlag.rueckbuchung.betrag} />: {vorschlag.rueckbuchung.text}
        </p>
      ) : null}
      {vorschlag.art === 'KeinGeschaeftsfall' && vorschlag.grund ? <p className="text-sm">Grund: {grundText[vorschlag.grund]}</p> : null}
      {neu ? (
        <p className="text-sm">
          {[neu.eingabe.art, neu.partnerName, neu.kategorieName].filter(Boolean).join(' · ') || 'Noch ohne Partner und Kategorie'}
          {neu.vollstaendig ? ' – vollständig, kann so in den Eingang.' : neu.fehlt.length > 0 ? ` – es fehlt: ${neu.fehlt.join(', ')}` : ''}
        </p>
      ) : null}
    </div>
  )
}

/** The steps for an open line: the one its best proposal leads to, then the others – on a phone in a menu. */
function Schritte({
  zeile,
  bester,
  aktionen,
  beschaeftigt,
}: {
  zeile: Bankbewegung
  bester: BankVorschlag | undefined
  aktionen: ZeileAktionen
  beschaeftigt: boolean
}) {
  const haupt = bester ? schrittFuer(zeile, bester, aktionen) : null
  const neueBuchung = zeile.vorschlaege.find((vorschlag) => vorschlag.art === 'NeueBuchung')?.neueBuchung ?? null
  const weitere: Schritt[] = [
    { label: 'Andere Buchung …', tun: () => aktionen.andere(zeile) },
    ...(bester?.art === 'NeueBuchung' ? [] : [{ label: 'Buchung anlegen …', tun: () => aktionen.neu(zeile, neueBuchung) }]),
    ...(bester?.art === 'KeinGeschaeftsfall' ? [] : [{ label: 'Kein Geschäftsfall …', tun: () => aktionen.keinGeschaeftsfall(zeile, null) }]),
  ]

  return (
    <div className="flex flex-wrap items-center gap-2">
      {haupt ? (
        <Button size="sm" disabled={beschaeftigt} onClick={haupt.tun} className="max-sm:flex-1">
          {haupt.label}
        </Button>
      ) : null}
      {weitere.map((schritt) => (
        <Button key={schritt.label} size="sm" variant="ghost" disabled={beschaeftigt} onClick={schritt.tun} className="max-sm:hidden">
          {schritt.label}
        </Button>
      ))}
      <div className="sm:hidden max-sm:flex-1 max-sm:[&>button]:w-full">
        <Menu trigger="Weitere Schritte" label={`Weitere Schritte für die Zeile vom ${formatDate(zeile.buchungsdatum)}`} align="end" triggerClassName={buttonLook({ size: 'sm' })}>
          {weitere.map((schritt) => (
            <MenuItem key={schritt.label} onSelect={schritt.tun}>
              {schritt.label}
            </MenuItem>
          ))}
        </Menu>
      </div>
    </div>
  )
}

/** What cleared a line, when and by whom; „Zurücknehmen“ while that is possible, else why not. */
function Geklaert({
  mandantId,
  zeile,
  beschaeftigt,
  onZuruecknehmen,
}: {
  mandantId: string
  zeile: Bankbewegung
  beschaeftigt: boolean
  onZuruecknehmen: () => void
}) {
  return (
    <div className="grid gap-2">
      {zeile.stand === 'Zugeordnet' && zeile.zuordnungen.length > 0 ? (
        <div className="grid gap-1">
          <span className="text-sm text-ink-muted">Zugeordnet {zeile.zuordnungen.length > 1 ? `zu ${formatCount(zeile.zuordnungen.length, 'Buchung', 'Buchungen')}` : 'zu'}</span>
          <ul className="grid gap-1">
            {zeile.zuordnungen.map((zuordnung) => (
              <li key={zuordnung.buchungId} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
                <span className="min-w-0 [overflow-wrap:anywhere]">
                  {zuordnung.fehlt ? (
                    <span className="text-ink-muted">{zuordnung.belegnummer ?? 'Buchung'} gibt es nicht mehr</span>
                  ) : (
                    <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: zuordnung.buchungId }}>
                      {zuordnung.belegnummer ?? 'Buchung'}
                    </Link>
                  )}
                  {zuordnung.partnerName ? ` · ${zuordnung.partnerName}` : ''}
                  {zuordnung.belegdatum ? ` · ${formatDate(zuordnung.belegdatum)}` : ''}
                  {zuordnung.zahlungGesetzt ? <span className="text-sm text-ink-muted"> · Zahlung damit vermerkt</span> : null}
                </span>
                <Amount value={zuordnung.betrag} />
              </li>
            ))}
          </ul>
        </div>
      ) : null}
      {zeile.stand === 'ImEingang' ? (
        <p>
          Als Vorschlag im Eingang. Dort bestätigt, gilt die Zeile als zugeordnet.{' '}
          {zeile.vorschlagBuchungId ? (
            <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: zeile.vorschlagBuchungId }}>
              Zum Vorschlag
            </Link>
          ) : null}
        </p>
      ) : null}
      {zeile.stand === 'KeinGeschaeftsfall' ? (
        <p className="[overflow-wrap:anywhere]">
          Kein Geschäftsfall{zeile.grund ? `: ${grundText[zeile.grund]}` : ''}
          {zeile.notiz ? <span className="text-ink-muted"> – {zeile.notiz}</span> : null}
        </p>
      ) : null}
      {zeile.geklaertAm ? (
        <p className="text-sm text-ink-muted">
          Geklärt am {formatDateTime(zeile.geklaertAm)}
          {zeile.geklaertVon ? ` von ${zeile.geklaertVon}` : ''}
        </p>
      ) : null}
      {zeile.hinweis ? (
        zeile.bitteAnsehen ? (
          <Notice kind="warning">{zeile.hinweis}</Notice>
        ) : (
          <p className="text-sm text-ink-muted">{zeile.hinweis}</p>
        )
      ) : null}
      {zeile.zuruecknehmbar ? (
        <div>
          <Button size="sm" disabled={beschaeftigt} onClick={onZuruecknehmen}>
            Zurücknehmen
          </Button>
        </div>
      ) : null}
    </div>
  )
}
