import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError } from '../api/client.ts'
import { gsvgAusnahmeQuery, type GsvgAusnahmeStand } from '../api/gsvg.ts'
import { errorText } from '../api/queries.ts'
import { kleinunternehmerQuery, type KleinunternehmerStand } from '../api/rechnungen.ts'
import { stammdatenQuery } from '../api/stammdaten.ts'
import { profileImJahr } from '../app/bereiche.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { Progress } from '../ui/Figures.tsx'
import { formatDate, formatEuro } from '../ui/format.ts'

// The Kleinunternehmer limit: how much turnover the year has against it. One calm line on the page
// of the invoices, and on request what the figures mean. Every figure is the server's.

const stufeText = {
  ImRahmen: 'im Rahmen',
  NaehertSich: 'nähert sich der Grenze',
  Ueberschritten: 'Grenze überschritten',
} as const

/**
 * Shown for a Mandant that is Kleinunternehmer in the year. Without a rule set for the year (422)
 * it says so calmly, if the Steuerprofil says Kleinunternehmer.
 */
function KleinunternehmerHinweis({ mandantId, jahr }: { mandantId: string; jahr: number }) {
  const stand = useQuery({
    ...kleinunternehmerQuery(mandantId, jahr),
    retry: false,
  })
  const profile = useQuery(stammdatenQuery(mandantId, 'steuerprofile'))
  const [offen, setOffen] = useState(false)

  if (stand.isError) {
    const letztes = profileImJahr(profile.data ?? [], jahr).at(-1)
    if (!(stand.error instanceof ApiError && stand.error.status === 422)) {
      // Not a missing rule set: something went wrong, and that is said instead of a line that silently vanishes.
      return (
        <Notice kind="error" className="mt-4">
          Der Stand der Kleinunternehmergrenze lässt sich gerade nicht laden. {errorText(stand.error)}{' '}
          <TextButton onClick={() => void stand.refetch()}>Noch einmal versuchen</TextButton>
        </Notice>
      )
    }
    if (letztes?.data['umsatzsteuer'] !== 'Kleinunternehmer') return null
    // The year has rules, but not its Kleinunternehmerregelung (2024): the server says why.
    if (stand.error.title === 'Kleinunternehmerregelung nicht abgebildet') return <Notice className="mt-4">{stand.error.message}</Notice>
    return (
      <Notice className="mt-4">
        Für {jahr} gibt es noch kein Regelwerk und damit keine Umsatzgrenze für Kleinunternehmer. Die Grenze zeigt sich hier, sobald das Regelwerk {jahr} da
        ist.
      </Notice>
    )
  }

  const daten = stand.data
  if (!daten) return null
  const betroffen = daten.umsatzsteuer === 'Kleinunternehmer' || daten.stufe !== 'ImRahmen' || daten.vorjahrUeberschritten
  if (!betroffen) return null

  const warnung = daten.stufe !== 'ImRahmen' || daten.vorjahrUeberschritten
  return (
    <>
      <Notice kind={warnung ? 'warning' : 'info'} className="mt-4">
        Umsatz {jahr} als Kleinunternehmer: {formatEuro(daten.umsatz)} von {formatEuro(daten.umsatzgrenze)} – {stufeText[daten.stufe]}. {folgeKurz(daten)}{' '}
        <TextButton onClick={() => setOffen(true)}>Was heißt das?</TextButton>
      </Notice>
      {offen ? <KleinunternehmerDialog daten={daten} onClose={() => setOffen(false)} /> : null}
    </>
  )
}

/**
 * The two limits of the year side by side on the page of the invoices: the Kleinunternehmer turnover, and – for a Mandant
 * exempt from the GSVG pension and health insurance in the year – income and turnover against the limits of that exemption.
 */
export function KleinunternehmerZeile({ mandantId, jahr }: { mandantId: string; jahr: number }) {
  return (
    <>
      <KleinunternehmerHinweis mandantId={mandantId} jahr={jahr} />
      <GsvgZeile mandantId={mandantId} jahr={jahr} />
    </>
  )
}

const gsvgStufeText = { ImRahmen: 'im Rahmen', NaehertSich: 'nähert sich der Grenze', Ueberschritten: 'Grenze überschritten' } as const

/** One calm line for the GSVG exemption, only with an exemption period in the year; on request what the figures mean. */
function GsvgZeile({ mandantId, jahr }: { mandantId: string; jahr: number }) {
  const stand = useQuery({ ...gsvgAusnahmeQuery(mandantId, jahr), retry: false })
  const [offen, setOffen] = useState(false)
  const daten = stand.data
  if (!daten?.ausgenommen || !daten.einkuenfte || !daten.umsatz || !daten.stufe) return null

  return (
    <>
      <Notice kind={daten.stufe === 'ImRahmen' ? 'info' : 'warning'} className="mt-3">
        Ausnahme von der Pflichtversicherung {jahr}: Einkünfte {formatEuro(daten.einkuenfte.betrag)} von {formatEuro(daten.einkuenfte.grenze)}, Umsatz{' '}
        {formatEuro(daten.umsatz.betrag)} von {formatEuro(daten.umsatz.grenze)} – {gsvgStufeText[daten.stufe]}.{' '}
        {daten.stufe === 'ImRahmen' ? '' : `${daten.hinweis ?? ''} `}
        <TextButton onClick={() => setOffen(true)}>Was heißt das?</TextButton>
      </Notice>
      {offen ? <GsvgDialog daten={daten} onClose={() => setOffen(false)} /> : null}
    </>
  )
}

function GsvgDialog({ daten, onClose }: { daten: GsvgAusnahmeStand; onClose: () => void }) {
  const einkuenfte = daten.einkuenfte!
  const umsatz = daten.umsatz!
  return (
    <Dialog
      size="lg"
      title={`Ausnahme von der Pflichtversicherung ${daten.jahr}`}
      description="Wer als kleiner Selbständiger von der Kranken- und Pensionsversicherung ausgenommen ist, bleibt es nur, solange im Kalenderjahr Einkünfte und Umsatz unter den Grenzen bleiben."
      onClose={onClose}
    >
      <div className="grid gap-5">
        <Progress
          label={`Einkünfte ${daten.jahr}`}
          value={einkuenfte.betrag}
          max={einkuenfte.grenze}
          valueText={`${formatEuro(einkuenfte.betrag)} von ${formatEuro(einkuenfte.grenze)}`}
        />
        <Progress label={`Umsatz ${daten.jahr}, brutto`} value={umsatz.betrag} max={umsatz.grenze} valueText={`${formatEuro(umsatz.betrag)} von ${formatEuro(umsatz.grenze)}`} />
        <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_1fr]">
          <dt className="text-ink-muted">Ausgenommen</dt>
          <dd>
            ab {daten.ausgenommenAb ? formatDate(daten.ausgenommenAb) : '–'}
            {daten.ausgenommenBis ? ` bis ${formatDate(daten.ausgenommenBis)}` : ''}
          </dd>
          <dt className="text-ink-muted">Einkünfte</dt>
          <dd>Ergebnis der Einnahmen-Ausgaben-Rechnung nach Grundfreibetrag; Warnung ab {formatEuro(einkuenfte.warngrenze)}.</dd>
          <dt className="text-ink-muted">Umsatz</dt>
          <dd>wie beim Kleinunternehmer-Zähler, ohne Toleranz; Warnung ab {formatEuro(umsatz.warngrenze)}.</dd>
        </dl>
        {daten.hinweis ? <Notice kind={daten.stufe === 'ImRahmen' ? 'info' : 'warning'}>{daten.hinweis}</Notice> : null}
        <p className="text-ink-muted">{daten.umfang}</p>
        {daten.vorlaeufig.map((text) => (
          <p key={text} className="text-ink-muted">
            {text}
          </p>
        ))}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}

function folgeKurz(daten: KleinunternehmerStand): string {
  if (daten.vorjahrUeberschritten) return 'Im Vorjahr war die Grenze überschritten; die Befreiung gilt dann nicht.'
  switch (daten.folge) {
    case 'EndetMitJahresende':
      return `Die Befreiung gilt noch bis 31.12.${daten.jahr}, danach wird Umsatzsteuer verrechnet.`
    case 'EndetSofort':
      return 'Die Befreiung endet sofort: Ab dem Umsatz, der die Toleranz überschreitet, ist Umsatzsteuer zu verrechnen.'
    case 'Keine':
      return daten.stufe === 'NaehertSich' ? `Bis zur Grenze fehlen noch ${formatEuro(daten.bisZurGrenze)}.` : ''
  }
}

function KleinunternehmerDialog({ daten, onClose }: { daten: KleinunternehmerStand; onClose: () => void }) {
  return (
    <Dialog
      size="lg"
      title={`Kleinunternehmergrenze ${daten.jahr}`}
      description="Wer im Jahr nicht mehr als die Grenze umsetzt, verrechnet keine Umsatzsteuer und schreibt den Befreiungshinweis auf jede Rechnung."
      onClose={onClose}
    >
      <div className="grid gap-5">
        <Progress
          label={`Umsatz ${daten.jahr}, brutto`}
          value={daten.umsatz}
          max={daten.umsatzgrenze}
          valueText={`${formatEuro(daten.umsatz)} von ${formatEuro(daten.umsatzgrenze)}`}
        />
        <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_1fr]">
          <dt className="text-ink-muted">Grenze</dt>
          <dd>{formatEuro(daten.umsatzgrenze)} brutto im Kalenderjahr</dd>
          <dt className="text-ink-muted">Warnung ab</dt>
          <dd>{formatEuro(daten.warngrenze)}: ab hier sagt die Anwendung, dass sich der Umsatz der Grenze nähert.</dd>
          <dt className="text-ink-muted">Toleranz bis</dt>
          <dd>{formatEuro(daten.toleranzgrenze)}: Bis dahin gilt die Befreiung noch bis Jahresende, darüber endet sie sofort.</dd>
          <dt className="text-ink-muted">Vorjahr</dt>
          <dd>
            {formatEuro(daten.umsatzVorjahr)}
            {daten.vorjahrUeberschritten ? ' – überschritten; die Befreiung gilt dieses Jahr nicht.' : ''}
          </dd>
          {daten.grenzeUeberschrittenAm ? (
            <>
              <dt className="text-ink-muted">Grenze überschritten</dt>
              <dd>am {formatDate(daten.grenzeUeberschrittenAm)}</dd>
            </>
          ) : null}
          {daten.toleranzUeberschrittenAm ? (
            <>
              <dt className="text-ink-muted">Toleranz überschritten</dt>
              <dd>am {formatDate(daten.toleranzUeberschrittenAm)}</dd>
            </>
          ) : null}
          {daten.imEntwurf > 0 ? (
            <>
              <dt className="text-ink-muted">In Entwürfen</dt>
              <dd>{formatEuro(daten.imEntwurf)} – zählt erst, wenn die Rechnungen ausgestellt sind.</dd>
            </>
          ) : null}
        </dl>
        <p className="text-ink-muted">
          Gezählt werden alle Einnahmen nach dem Tag der Leistung, nicht nach der Zahlung. Hilfsgeschäfte, etwa der Verkauf eines Geräts aus dem Betrieb, zählen
          gesetzlich nicht mit; die Anwendung kann sie nicht erkennen und zählt sie trotzdem. Liegt der Umsatz nahe an der Grenze, bitte mit der Steuerberatung
          sprechen.
        </p>
        {daten.folge !== 'Keine' || daten.vorjahrUeberschritten ? (
          <Notice kind="warning">
            {folgeKurz(daten)} Dann im Steuerprofil des Mandanten ab dem richtigen Tag „Regelbesteuerung“ eintragen; die Rechnungen danach zeigen die
            Umsatzsteuer.
          </Notice>
        ) : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}
