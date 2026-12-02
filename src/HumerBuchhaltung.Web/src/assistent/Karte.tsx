import { Link } from '@tanstack/react-router'
import { useState } from 'react'
import { useKarte, type AssistentKarte } from '../api/assistent.ts'
import { errorText } from '../api/queries.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Badge, Notice } from '../ui/Feedback.tsx'
import { formatDate, formatDateTime } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { kartenStaende, zahlungswege } from './texte.ts'

/**
 * A change the Assistent proposes, as a card below its answer. Nothing has happened yet: a person lays a new Buchung into
 * the Eingang (where it is confirmed like any Vorschlag) or takes a change of a Kategorie over, or discards the card. The
 * amounts are the Fachkern's. Once done, the card says by whom and when, and leads to what came of it.
 */
export function KarteAnsicht({ mandantId, threadId, karte }: { mandantId: string; threadId: string; karte: AssistentKarte }) {
  const schritt = useKarte(mandantId, threadId)
  const [fehler, setFehler] = useState<string | null>(null)
  const { inhalt } = karte
  const anlegen = karte.art === 'BuchungAnlegen'
  const titel = anlegen ? `${inhalt.art} anlegen` : 'Kategorie ändern'

  function ausfuehren(art: 'uebernahme' | 'verwerfen') {
    setFehler(null)
    schritt.mutate({ karte, schritt: art }, { onError: (error) => setFehler(errorText(error, 'Das hat nicht geklappt.')) })
  }

  return (
    <article aria-label={`Vorschlag: ${titel}`} className="grid gap-3 rounded-card border border-line-strong bg-surface p-4">
      <header className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="font-semibold">{titel}</h3>
        <Badge tone={karte.stand === 'Offen' ? 'accent' : karte.stand === 'NichtMehrMoeglich' ? 'warning' : 'neutral'}>{kartenStaende[karte.stand]}</Badge>
      </header>

      {/* Everything taking the card over uses stands on it. */}
      <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-4 gap-y-1 text-sm">
        <dt className="text-ink-muted">Partner</dt>
        <dd className="[overflow-wrap:anywhere]">{inhalt.partnerName}</dd>
        <dt className="text-ink-muted">Beleg</dt>
        <dd className="[overflow-wrap:anywhere]">
          {inhalt.belegnummer} vom {formatDate(inhalt.belegdatum)}
        </dd>
        {inhalt.leistungsdatum ? (
          <>
            <dt className="text-ink-muted">Leistung</dt>
            <dd>{formatDate(inhalt.leistungsdatum)}</dd>
          </>
        ) : null}
        <dt className="text-ink-muted">Bezahlt</dt>
        <dd>
          {zahlungswege[inhalt.zahlungsweg]}
          {inhalt.zahlungsdatum ? ` am ${formatDate(inhalt.zahlungsdatum)}` : ' – noch nicht'}
        </dd>
        {inhalt.belegId ? (
          <>
            <dt className="text-ink-muted">Datei</dt>
            <dd className="[overflow-wrap:anywhere]">
              <Link to="/m/$mandantId/belege" params={{ mandantId }} search={{ beleg: inhalt.belegId }}>
                {inhalt.belegName ?? 'Beleg'}
              </Link>
            </dd>
          </>
        ) : null}
      </dl>

      <ul className="grid gap-2">
        {inhalt.positionen.map((position, index) => (
          <li key={index} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
            <span className="min-w-0 [overflow-wrap:anywhere]">
              {position.alteKategorieName ? (
                <>
                  <s className="text-ink-muted">{position.alteKategorieName}</s> → <strong>{position.kategorieName}</strong>
                </>
              ) : (
                <strong>{position.kategorieName}</strong>
              )}
              {position.bezeichnung ? <span className="text-ink-muted"> · {position.bezeichnung}</span> : null}
              {position.steuerschluessel ? <span className="text-ink-muted"> · {position.steuerschluessel}</span> : null}
            </span>
            {position.brutto !== null ? (
              <span className="text-sm">
                {anlegen && position.netto !== null && position.umsatzsteuer !== null ? (
                  <span className="text-ink-muted">
                    <Amount value={position.netto} /> + <Amount value={position.umsatzsteuer} /> ={' '}
                  </span>
                ) : null}
                <Amount value={position.brutto} className="font-semibold" />
              </span>
            ) : null}
          </li>
        ))}
      </ul>
      {inhalt.begruendung ? <p className="text-sm text-ink-muted">{inhalt.begruendung}</p> : null}

      {karte.stand === 'Offen' ? (
        <div className="flex flex-wrap items-center gap-3">
          <Button size="sm" disabled={schritt.isPending} onClick={() => ausfuehren('uebernahme')}>
            {anlegen ? 'In den Eingang legen' : 'Übernehmen'}
          </Button>
          <TextButton disabled={schritt.isPending} onClick={() => ausfuehren('verwerfen')}>
            Verwerfen
          </TextButton>
          <span className="text-xs text-ink-muted">
            {anlegen ? 'Im Eingang wird der Vorschlag wie jeder andere bestätigt.' : 'Die Buchung wird mit dieser Kategorie gespeichert.'}
          </span>
        </div>
      ) : (
        <p className="text-sm text-ink-muted">
          {kartenStaende[karte.stand]}
          {karte.erledigtVon ? ` von ${karte.erledigtVon}` : null}
          {karte.erledigtAm ? ` am ${formatDateTime(karte.erledigtAm)}` : null}
          {karte.grund ? `: ${karte.grund}` : '.'}{' '}
          {karte.stand === 'Uebernommen' && karte.ergebnisId ? (
            anlegen ? (
              <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: karte.ergebnisId }}>
                Im Eingang ansehen
              </Link>
            ) : (
              <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: karte.ergebnisId }}>
                Buchung ansehen
              </Link>
            )
          ) : null}
        </p>
      )}
      {fehler ? <Notice kind="error">{fehler}</Notice> : null}
    </article>
  )
}
