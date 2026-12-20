import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Lock } from 'lucide-react'
import { useRef, useState } from 'react'
import { jahresabschlussQuery, type JahresabschlussStand } from '../api/jahresabschluss.ts'
import { errorText } from '../api/queries.ts'
import { useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button, buttonLook } from '../ui/Button.tsx'
import { Badge, Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate, formatDateTime } from '../ui/format.ts'
import { Card, PageHeader, Section } from '../ui/Layout.tsx'
import { AbschliessenDialog } from './AbschliessenDialog.tsx'
import { Checkliste } from './Checkliste.tsx'
import { UvaUnterschiede } from './UvaUnterschiede.tsx'

/**
 * Closing a year: where it stands, the checklist with the way to each place where something is done, the recommendation to
 * download the Jahresmappe first, and one main action. A closed year shows who closed it and when, how long to keep it,
 * and what can still be done.
 */
export function JahresabschlussPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const stand = useQuery(jahresabschlussQuery(mandantId, jahr))

  return (
    <>
      <PageHeader
        title="Jahr abschließen"
        lead={`Sind die Erklärungen für ${jahr} abgegeben, wird das Jahr hier abgeschlossen: Seine Buchungen werden festgeschrieben, und nichts davon ändert sich mehr. Ein anderes Jahr ist oben rechts zu wählen.`}
      />
      {stand.isPending ? (
        <Loading className="mt-6">Der Stand des Jahres wird geprüft …</Loading>
      ) : stand.error ? (
        <Notice kind="error" className="mt-6">
          {errorText(stand.error)}
        </Notice>
      ) : (
        <Inhalt key={`${mandantId}-${jahr}`} mandantId={mandantId} stand={stand.data} />
      )}
    </>
  )
}

function Inhalt({ mandantId, stand }: { mandantId: string; stand: JahresabschlussStand }) {
  const [dialog, setDialog] = useState(false)
  const [gerade, setGerade] = useState(false)
  const ueberschrift = useRef<HTMLHeadingElement>(null)
  const jahr = stand.jahr

  if (!stand.gewinnermittlung) {
    return <Notice className="mt-6">Dieser Mandant ermittelt {jahr} laut Steuerprofil keinen Gewinn. Ein Jahresabschluss ist hier nicht nötig.</Notice>
  }

  if (stand.abschluss) {
    const abschluss = stand.abschluss
    return (
      <>
        {gerade ? (
          <Notice kind="success" className="mt-6">
            Das Jahr {jahr} ist abgeschlossen.
          </Notice>
        ) : null}
        <Card className="mt-6 grid gap-4 p-4 sm:p-6">
          <div className="flex flex-wrap items-center gap-3">
            <Lock aria-hidden className="size-5 text-ink-muted" />
            <h2 ref={ueberschrift} tabIndex={-1} className="outline-none">
              {jahr} ist abgeschlossen
            </h2>
          </div>
          <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[max-content_1fr]">
            <dt className="text-ink-muted">Abgeschlossen</dt>
            <dd>
              am {formatDateTime(abschluss.abgeschlossenAm)}
              {abschluss.abgeschlossenVon ? ` von ${abschluss.abgeschlossenVon}` : null}
            </dd>
            <dt className="text-ink-muted">Festgeschrieben</dt>
            <dd>{formatCount(abschluss.festgeschrieben, 'Buchung', 'Buchungen')}</dd>
            {abschluss.notiz ? (
              <>
                <dt className="text-ink-muted">Notiz</dt>
                <dd className="whitespace-pre-line [overflow-wrap:anywhere]">{abschluss.notiz}</dd>
              </>
            ) : null}
            <dt className="text-ink-muted">Aufzubewahren</dt>
            <dd>
              mindestens bis {formatDate(stand.aufbewahrenBis)} (§ 132 BAO): Bücher, Belege und die Jahresmappe. Belege einer Buchung, die auch im Folgejahr zählt, ein Jahr
              länger; das zeigt jeder Beleg selbst.
            </dd>
          </dl>
        </Card>

        <Section title="Was jetzt noch geht">
          <ul className="grid list-disc gap-1.5 pl-5">
            <li>
              Von {jahr} lässt sich nichts mehr ändern. Ein Fehler wird mit einem Storno im offenen Jahr korrigiert, wo nötig mit einer neuen Buchung dazu; beides zählt
              in der UVA des offenen Jahres.
            </li>
            <li>Eine Rechnung aus {jahr} lässt sich heute mit einer Stornorechnung aufheben.</li>
            <li>Unbezahlte Buchungen aus {jahr} werden bezahlt, sobald das Geld fließt; sie zählen im Jahr der Zahlung.</li>
            <li>Ein fehlender Beleg lässt sich einer festgeschriebenen Buchung noch zuordnen, aber nicht mehr lösen.</li>
          </ul>
          <p className="mt-4">
            <Link to="/m/$mandantId/export" params={{ mandantId }} search={{ jahr }} className={buttonLook()}>
              Jahresmappe {jahr} herunterladen
            </Link>
          </p>
        </Section>
      </>
    )
  }

  const hindernisse = stand.punkte.filter((punkt) => punkt.stand === 'Hindert').length
  const hinweise = stand.punkte.filter((punkt) => punkt.stand === 'Hinweis').length
  const zusammenfassung = stand.abschliessbar
    ? `Nichts hindert mehr. ${hinweise > 0 ? `${formatCount(hinweise, 'Hinweis ist', 'Hinweise sind')} noch einen Blick wert. ` : ''}Abschließen schreibt ${formatCount(stand.festzuschreiben, 'Buchung', 'Buchungen')} fest.`
    : `Abschließen geht, sobald nichts mehr hindert${stand.heute < stand.fruehestensAm ? `, frühestens am ${formatDate(stand.fruehestensAm)}` : ''}. Jede Zeile der Liste führt an die Stelle, wo es erledigt wird.`

  return (
    <>
      <Card className="mt-6 grid gap-3 p-4 sm:p-6">
        <div className="flex flex-wrap items-center gap-3">
          <h2>{stand.abschliessbar ? `${jahr} kann abgeschlossen werden` : `${jahr} ist noch offen`}</h2>
          {stand.abschliessbar ? <Badge tone="accent">Bereit</Badge> : <Badge tone="warning">{formatCount(hindernisse, 'Punkt hindert', 'Punkte hindern')}</Badge>}
        </div>
        <p className="text-ink-muted">{zusammenfassung}</p>
      </Card>

      <Section title="Checkliste" lead="Vom Server geprüft, Stand jetzt.">
        <Checkliste mandantId={mandantId} jahr={jahr} punkte={stand.punkte} />
      </Section>

      <UvaUnterschiede mandantId={mandantId} stand={stand} />

      <Section title="Abschließen">
        <div className="grid justify-items-start gap-3">
          <p className="max-w-prose text-ink-muted">
            Zuerst die{' '}
            <Link to="/m/$mandantId/export" params={{ mandantId }} search={{ jahr }}>
              Jahresmappe {jahr}
            </Link>{' '}
            herunterladen und mit den Erklärungen ablegen. Danach lässt sich das Jahr abschließen; zurücknehmen lässt sich das nicht.
          </p>
          <Button variant="primary" disabled={!stand.abschliessbar} onClick={() => setDialog(true)}>
            Jahr {jahr} abschließen …
          </Button>
          {stand.abschliessbar ? null : <p className="text-sm text-ink-muted">Noch nicht möglich: Zuerst erledigen, was in der Checkliste den Abschluss hindert.</p>}
        </div>
      </Section>

      {dialog ? (
        <AbschliessenDialog
          mandantId={mandantId}
          stand={stand}
          onClose={() => setDialog(false)}
          onDone={() => {
            setDialog(false)
            setGerade(true)
            requestAnimationFrame(() => ueberschrift.current?.focus())
          }}
        />
      ) : null}
    </>
  )
}
