import { useNavigate } from '@tanstack/react-router'
import { ChevronRight } from 'lucide-react'
import type { UvaNochOffen } from '../../../api/uva.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import type { PruefungZeile } from '../../../pruefung/PruefungStand.tsx'
import { Badge } from '../../../ui/Feedback.tsx'
import { formatCount } from '../../../ui/format.ts'
import { RowButton, RowList, RowTitle, Section } from '../../../ui/Layout.tsx'
import { anzahlBuchungen } from './uva.ts'

/**
 * What belongs to the period but does not count yet (Vorschläge, Belege waiting for the
 * Belegprüfung, unpaid Buchungen), and Buchungen that count but lack their Beleg. Shown so that
 * nobody reports too early; each row leads to where it is dealt with or shows the Buchungen.
 */
export function NochOffen({
  gemeldet,
  wort,
  offen,
  onOhneBeleg,
  onUnbezahlt,
  pruefung,
}: {
  gemeldet: boolean
  /** "Quartal" or "Monat". */
  wort: string
  offen: UvaNochOffen
  onOhneBeleg: () => void
  onUnbezahlt: () => void
  /** The open hints of the Prüfung of the period, when there are any (src/pruefung). */
  pruefung?: PruefungZeile
}) {
  const mandantId = useMandantId()
  const navigate = useNavigate()
  const { vorschlaege, belegeZuPruefen: belege, ohneBeleg, unbezahlt } = offen
  if (vorschlaege === 0 && belege === 0 && ohneBeleg.length === 0 && unbezahlt.length === 0 && !pruefung) return null

  const lead = gemeldet
    ? `Was im Eingang oder in der Belegprüfung wartet und was noch nicht bezahlt ist, steht nicht in den gemeldeten Werten. Gehört etwas davon in ${wort === 'Quartal' ? 'dieses Quartal' : 'diesen Monat'}, wird es ganz normal gebucht; danach zeigt diese Seite den Unterschied zur Meldung.`
    :'Was im Eingang oder in der Belegprüfung wartet und was noch nicht bezahlt ist, zählt noch nicht mit. Erst wenn es gebucht und bezahlt ist, stimmen die Werte unten.'

  const nichtDabei = gemeldet ? 'in den gemeldeten Werten nicht enthalten' : 'zählen noch nicht mit'
  const badge = gemeldet ? 'Nicht enthalten' : 'Zählt noch nicht'
  const unbezahlteBuchungen = anzahlBuchungen(unbezahlt)
  const ohneBelegBuchungen = anzahlBuchungen(ohneBeleg)

  return (
    <Section title={gemeldet ? `Zu diesem ${wort} noch zu erledigen` : 'Vor dem Melden erledigen'} lead={lead}>
      <RowList>
        {vorschlaege > 0 ? (
          <Zeile
            onClick={() => void navigate({ to: '/m/$mandantId/eingang', params: { mandantId } })}
            title={`${formatCount(vorschlaege, 'Vorschlag', 'Vorschläge')} im Eingang`}
            sub={`Mit Datum in diesem ${wort}, noch nicht bestätigt – ${nichtDabei}.`}
            badge={badge}
            tone="warning"
            text="Zum Eingang"
          />
        ) : null}
        {belege > 0 ? (
          <Zeile
            onClick={() => void navigate({ to: '/m/$mandantId/belege', params: { mandantId } })}
            title={`${formatCount(belege, 'Beleg', 'Belege')} zu prüfen`}
            sub={`In diesem ${wort} eingegangen, noch keiner Buchung zugeordnet – ${nichtDabei}.`}
            badge={badge}
            tone="warning"
            text="Zur Belegprüfung"
          />
        ) : null}
        {unbezahlteBuchungen > 0 ? (
          <Zeile
            onClick={onUnbezahlt}
            title={`${formatCount(unbezahlteBuchungen, 'Buchung', 'Buchungen')} noch nicht bezahlt`}
            sub={`Mit Belegdatum in diesem ${wort}. Bei der Ist-Besteuerung zählen sie erst im Zeitraum der Zahlung.`}
            badge={badge}
            tone="warning"
            text="Anzeigen"
          />
        ) : null}
        {ohneBelegBuchungen > 0 ? (
          <Zeile
            onClick={onOhneBeleg}
            title={`${formatCount(ohneBelegBuchungen, 'Buchung', 'Buchungen')} ohne Beleg`}
            sub="Zählen schon mit; die Rechnung dazu sollte noch nachgereicht werden."
            badge="Beleg fehlt"
            tone="neutral"
            text="Anzeigen"
          />
        ) : null}
        {pruefung ? (
          <Zeile
            onClick={pruefung.onClick}
            title={`Prüfung: ${formatCount(pruefung.anzahl, 'Hinweis', 'Hinweise')}`}
            sub="Was die festen Regeln in diesem Zeitraum gefunden haben und noch nicht entschieden ist."
            badge={pruefung.fehler > 0 ? formatCount(pruefung.fehler, 'Fehler', 'Fehler') : 'Ansehen'}
            tone={pruefung.fehler > 0 ? 'warning' : 'neutral'}
            text="Zur Prüfung"
          />
        ) : null}
      </RowList>
    </Section>
  )
}

function Zeile({
  onClick,
  title,
  sub,
  badge,
  tone,
  text,
}: {
  onClick: () => void
  title: string
  sub: string
  badge: string
  tone: 'warning' | 'neutral'
  text: string
}) {
  return (
    <RowButton onClick={onClick}>
      <RowTitle title={title} sub={sub} />
      <span className="ml-auto flex shrink-0 items-center gap-2 text-ink-muted">
        <Badge tone={tone}>{badge}</Badge>
        <span className="max-sm:sr-only">{text}</span>
        <ChevronRight aria-hidden="true" className="size-5" />
      </span>
    </RowButton>
  )
}
