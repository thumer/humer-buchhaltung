import { useQuery } from '@tanstack/react-query'
import { getRouteApi, Link } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import { useState } from 'react'
import { allgemeinerVerbrauchQuery, type UnterlagenOrt, type UnterlageView } from '../api/unterlagen.ts'
import { selectableYears, useJahr, useMandantId } from '../app/mandantContext.ts'
import { Button } from '../ui/Button.tsx'
import { SelectField } from '../ui/Field.tsx'
import { formatDate, formatNumber } from '../ui/format.ts'
import { PageHeader, Section } from '../ui/Layout.tsx'
import { useToast } from '../ui/Toast.tsx'
import { hinweisAblage } from './texte.ts'
import { UnterlageAnsicht } from './UnterlageAnsicht.tsx'
import { UnterlageDialog } from './UnterlageDialog.tsx'
import { UnterlagenListe } from './UnterlagenListe.tsx'

// The Unterlagen pages: at a Mandant under the Assistent (its own Unterlagen and notes to keep, the general ones to read),
// in the administration the general ones to keep. Each version opens with its sections word for word.

const allgemein: UnterlagenOrt = { bereich: 'Allgemein' }

/** The two places a citation of a Mandant's Assistent can lead to, as they stand in the address. */
export type UnterlagenBereichPfad = 'allgemein' | 'eigen'

export function MandantUnterlagenPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const eigen: UnterlagenOrt = { bereich: 'Mandant', mandantId }
  const [neu, setNeu] = useState(false)
  const toast = useToast()
  const link = (bereich: UnterlagenBereichPfad) => (unterlage: UnterlageView) => (
    <Link
      to="/m/$mandantId/assistent/unterlagen/$bereich/$unterlageId"
      params={{ mandantId, bereich, unterlageId: unterlage.id }}
      className="[overflow-wrap:anywhere]"
    >
      {unterlage.titel}
    </Link>
  )

  return (
    <div className="grid gap-2">
      <Link to="/m/$mandantId/assistent" params={{ mandantId }} className="inline-flex min-h-11 items-center gap-2 justify-self-start no-underline">
        <ArrowLeft aria-hidden="true" className="size-4" /> Zum Assistenten
      </Link>
      <PageHeader
        title="Unterlagen"
        lead={
          <>
            <strong className="font-semibold text-ink">Unterlagen haben Vorrang.</strong> {hinweisAblage}
          </>
        }
        actions={
          <Button variant="primary" onClick={() => setNeu(true)}>
            Notiz oder Unterlage hinzufügen
          </Button>
        }
      />
      <Section
        title="Eigene Unterlagen und Notizen"
        lead={`Bescheide und eigene Entscheidungen dieses Mandanten für ${jahr}; nur Personen mit Zugang zum Mandanten sehen sie.`}
      >
        <UnterlagenListe
          ort={eigen}
          jahr={jahr}
          bearbeitbar
          link={link('eigen')}
          leer={`Für ${jahr} gibt es noch keine eigenen Unterlagen. Eine Notiz hält etwa fest, wie etwas entschieden wurde und warum.`}
        />
      </Section>
      <Section title="Allgemeine Unterlagen" lead={`Für alle Mandanten hinterlegt; ändern kann sie die Verwaltung.`}>
        <UnterlagenListe
          ort={allgemein}
          jahr={jahr}
          bearbeitbar={false}
          link={link('allgemein')}
          leer={`Für ${jahr} sind keine allgemeinen Unterlagen hinterlegt.`}
        />
      </Section>
      {neu ? (
        <UnterlageDialog
          ort={eigen}
          auftrag={{ modus: 'neu' }}
          jahrVorgabe={jahr}
          onClose={() => setNeu(false)}
          onGespeichert={(_, text) => {
            setNeu(false)
            toast({ text })
          }}
        />
      ) : null}
    </div>
  )
}

const mandantUnterlageRoute = getRouteApi('/m/$mandantId/assistent/unterlagen/$bereich/$unterlageId')

export function MandantUnterlagePage() {
  const { mandantId, bereich, unterlageId } = mandantUnterlageRoute.useParams()
  const ort: UnterlagenOrt = bereich === 'allgemein' ? allgemein : { bereich: 'Mandant', mandantId }
  return (
    <UnterlageAnsicht
      key={unterlageId}
      ort={ort}
      id={unterlageId}
      zurueck={
        <Link to="/m/$mandantId/assistent/unterlagen" params={{ mandantId }} className="inline-flex min-h-11 items-center gap-2 justify-self-start no-underline">
          <ArrowLeft aria-hidden="true" className="size-4" /> Alle Unterlagen
        </Link>
      }
      neuere={(neuere) => (
        <Link to="/m/$mandantId/assistent/unterlagen/$bereich/$unterlageId" params={{ mandantId, bereich, unterlageId: neuere.id }}>
          {neuere.titel} (Stand {formatDate(neuere.stand)})
        </Link>
      )}
    />
  )
}

export function AdminUnterlagenPage() {
  const jahre = selectableYears()
  const [jahr, setJahr] = useState(() => new Date().getFullYear())
  const [neu, setNeu] = useState(false)
  const verbrauch = useQuery(allgemeinerVerbrauchQuery)
  const toast = useToast()
  return (
    <div className="grid gap-2">
      <PageHeader
        title="Unterlagen"
        lead={hinweisAblage}
        actions={
          <Button variant="primary" onClick={() => setNeu(true)}>
            Unterlage hinzufügen
          </Button>
        }
      />
      <Section
        title="Allgemeine Unterlagen"
        lead="Anleitungen, Steuerbücher und Richtlinien für alle Mandanten. Jede Person mit Zugang liest sie; nur die Verwaltung ändert sie."
        actions={
          <SelectField label="Veranlagungsjahr" value={String(jahr)} onChange={(event) => setJahr(Number(event.target.value))}>
            {[...new Set([...jahre, jahr])].sort().map((wert) => (
              <option key={wert} value={String(wert)}>
                {wert}
              </option>
            ))}
          </SelectField>
        }
      >
        <UnterlagenListe
          ort={allgemein}
          jahr={jahr}
          bearbeitbar
          link={(unterlage) => (
            <Link to="/verwaltung/unterlagen/$unterlageId" params={{ unterlageId: unterlage.id }} className="[overflow-wrap:anywhere]">
              {unterlage.titel}
            </Link>
          )}
          leer={`Für ${jahr} sind keine allgemeinen Unterlagen hinterlegt.`}
        />
      </Section>
      {verbrauch.data ? (
        <p className="mt-6 text-xs text-ink-muted">
          Vorbereitung allgemeiner Unterlagen diesen Monat ({verbrauch.data.monat.slice(5)}/{verbrauch.data.monat.slice(0, 4)}):{' '}
          {formatNumber(verbrauch.data.tokens)} von {formatNumber(verbrauch.data.limit)} Tokens
          {verbrauch.data.limitErreicht ? ' – Limit erreicht; neue Unterlagen werden bis zum nächsten Monat nach Wörtern durchsucht.' : null}
          <br />
          Texterkennung gescannter allgemeiner Unterlagen diesen Monat: {formatNumber(verbrauch.data.seiten)} von {formatNumber(verbrauch.data.seitenLimit)} Seiten
          {verbrauch.data.seitenLimitErreicht ? ' – Limit erreicht; Scans werden bis zum nächsten Monat nicht gelesen.' : null}
        </p>
      ) : null}
      {neu ? (
        <UnterlageDialog
          ort={allgemein}
          auftrag={{ modus: 'neu' }}
          jahrVorgabe={jahr}
          onClose={() => setNeu(false)}
          onGespeichert={(_, text) => {
            setNeu(false)
            toast({ text })
          }}
        />
      ) : null}
    </div>
  )
}

const adminUnterlageRoute = getRouteApi('/verwaltung/unterlagen/$unterlageId')

export function AdminUnterlagePage() {
  const { unterlageId } = adminUnterlageRoute.useParams()
  return (
    <UnterlageAnsicht
      key={unterlageId}
      ort={allgemein}
      id={unterlageId}
      zurueck={
        <Link to="/verwaltung/unterlagen" className="inline-flex min-h-11 items-center gap-2 justify-self-start no-underline">
          <ArrowLeft aria-hidden="true" className="size-4" /> Alle Unterlagen
        </Link>
      }
      neuere={(neuere) => (
        <Link to="/verwaltung/unterlagen/$unterlageId" params={{ unterlageId: neuere.id }}>
          {neuere.titel}
        </Link>
      )}
    />
  )
}
