import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ScanText } from 'lucide-react'
import { useState } from 'react'
import type { Beleg } from '../api/belege.ts'
import {
  belegErkennungQuery,
  belegerkennungStatusQuery,
  istErsetzbar,
  useBelegErkennen,
  useWirdGelesen,
  type BelegErkennung,
  type ErkennungsSicherheit,
} from '../api/belegerkennung.ts'
import { errorText } from '../api/queries.ts'
import { Button, buttonLook, TextButton } from '../ui/Button.tsx'
import { Badge, Notice } from '../ui/Feedback.tsx'
import { formatDate, formatDateTime, formatEuro } from '../ui/format.ts'

const sicherheiten: Record<ErkennungsSicherheit, { label: string; tone: 'accent' | 'warning' | 'danger' }> = {
  Hoch: { label: 'Sicher erkannt', tone: 'accent' },
  Mittel: { label: 'Bitte prüfen', tone: 'warning' },
  Niedrig: { label: 'Unsicher', tone: 'danger' },
}

const rang: Record<ErkennungsSicherheit, number> = { Hoch: 0, Mittel: 1, Niedrig: 2 }

/** Where a Beleg stands with the recognition, as the list „Zuletzt geschickt“ says it. */
export function erkennungsStand(beleg: Pick<Beleg, 'zustand' | 'lohnzettel'>, ergebnis: BelegErkennung | null | undefined, liest: boolean): string {
  if (beleg.zustand === 'Verworfen') return 'verworfen'
  if (beleg.zustand === 'Zugeordnet' && beleg.lohnzettel) return `beim Lohnzettel ${beleg.lohnzettel.jahr}`
  if (liest) return 'wird gelesen …'
  if (ergebnis?.vorschlagOffen) return 'gelesen – Vorschlag im Eingang'
  if (beleg.zustand === 'Zugeordnet') return 'gebucht'
  if (ergebnis) return 'gelesen – Angaben fehlen'
  return 'nicht gelesen'
}

/**
 * The recognition on the phone, right after a Beleg is sent or in „Zuletzt geschickt“: one explicit
 * tap „Erkennen“ (it costs per page and sends the document to Azure, so never by itself), a quiet
 * state while it reads (seconds; the server finishes and keeps the result even when the page is
 * left), and the result in short – kind, partner, date, amount with how sure each is, what is
 * missing, and where it went. Nothing is edited here; that is for the desk.
 */
export function BelegErkennenKompakt({ mandantId, beleg }: { mandantId: string; beleg: Beleg }) {
  const status = useQuery(belegerkennungStatusQuery(mandantId))
  const ergebnis = useQuery(belegErkennungQuery(mandantId, beleg.id))
  const erkennen = useBelegErkennen(mandantId)
  const liest = useWirdGelesen(mandantId, beleg.id) || erkennen.isPending
  const [nachfragen, setNachfragen] = useState(false)

  if (status.data === undefined || ergebnis.isPending) return null
  if (!status.data.verfuegbar) {
    return <p className="text-[0.9375rem] text-ink-muted">Die Belegerkennung ist nicht eingerichtet. Die Angaben werden in der Belegprüfung erfasst.</p>
  }

  const daten = ergebnis.data
  // A discarded or booked Beleg is not read (again) from here.
  if (beleg.zustand === 'Verworfen' || (beleg.zustand === 'Zugeordnet' && !daten?.vorschlagOffen)) return null

  function starten(ersetzen: boolean) {
    setNachfragen(false)
    erkennen.mutate({ belegId: beleg.id, ersetzen })
  }

  return (
    <section aria-label="Belegerkennung" className="grid gap-3">
      {liest ? (
        <p role="status" className="flex items-center gap-3 rounded-card bg-sunken px-4 py-3 text-[0.9375rem]">
          <ScanText aria-hidden="true" className="size-5 shrink-0 animate-pulse text-ink-muted motion-reduce:animate-none" />
          Der Beleg wird gelesen – das dauert einige Sekunden. Die Seite darf dabei verlassen werden; das Ergebnis steht danach hier.
        </p>
      ) : daten ? (
        <Ergebnis mandantId={mandantId} ergebnis={daten} />
      ) : (
        <div className="grid gap-2">
          <Button size="md" className="max-sm:w-full" onClick={() => starten(false)}>
            <ScanText aria-hidden="true" className="size-5" />
            Erkennen
          </Button>
          <p className="text-sm text-ink-muted">Liest Partner, Datum und Betrag vom Beleg (über Azure, das je Seite abrechnet). Gebucht wird dabei nichts.</p>
        </div>
      )}

      {daten && !liest ? (
        nachfragen ? (
          <Notice kind="warning">
            <span className="grid gap-2">
              <span>Der Beleg wurde am {formatDateTime(daten.erkanntAm)} schon gelesen. Noch einmal lesen kostet wieder und ersetzt das Ergebnis.</span>
              <span className="flex flex-wrap gap-x-5 gap-y-2">
                <TextButton onClick={() => starten(true)}>Noch einmal lesen</TextButton>
                <TextButton onClick={() => setNachfragen(false)}>Abbrechen</TextButton>
              </span>
            </span>
          </Notice>
        ) : (
          <TextButton className="justify-self-start" onClick={() => setNachfragen(true)}>
            Neu erkennen …
          </TextButton>
        )
      ) : null}

      {erkennen.error && !istErsetzbar(erkennen.error) ? <Notice kind="error">{errorText(erkennen.error)}</Notice> : null}
      {istErsetzbar(erkennen.error) && !nachfragen ? <Notice kind="warning">{errorText(erkennen.error)}</Notice> : null}
    </section>
  )
}

function Ergebnis({ mandantId, ergebnis }: { mandantId: string; ergebnis: BelegErkennung }) {
  const feld = (name: string) => ergebnis.felder.find((entry) => entry.feld === name)
  const brutto = ergebnis.buchung.positionen.every((position) => position.brutto !== null)
    ? ergebnis.buchung.positionen.reduce((summe, position) => summe + Math.round((position.brutto ?? 0) * 100), 0) / 100
    : null
  const betragsFelder = ergebnis.felder.filter((entry) => /^positionen\.\d+\.brutto$/.test(entry.feld))
  const betragSicherheit = betragsFelder.length === 0 ? undefined : betragsFelder.reduce((a, b) => (rang[b.sicherheit] > rang[a.sicherheit] ? b : a)).sicherheit

  const zeilen: { label: string; wert: string | null; sicherheit?: ErkennungsSicherheit }[] = [
    { label: 'Art', wert: feld('art')?.text ?? null, sicherheit: feld('art')?.sicherheit },
    { label: 'Partner', wert: feld('partnerId')?.text ?? null, sicherheit: feld('partnerId')?.sicherheit },
    { label: 'Datum', wert: ergebnis.buchung.belegdatum ? formatDate(ergebnis.buchung.belegdatum) : null, sicherheit: feld('belegdatum')?.sicherheit },
    { label: 'Betrag', wert: brutto === null || brutto === 0 ? null : formatEuro(brutto), sicherheit: betragSicherheit },
  ]

  return (
    <div className="grid gap-3">
      <dl className="grid gap-2 text-[0.9375rem]">
        {zeilen.map((zeile) => (
          <div key={zeile.label} className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
            <dt className="text-ink-muted">{zeile.label}</dt>
            <dd className="flex min-w-0 flex-wrap items-baseline justify-end gap-x-2 gap-y-1 text-right">
              <span className="min-w-0 [overflow-wrap:anywhere]">{zeile.wert ?? 'nicht gefunden'}</span>
              {zeile.wert && zeile.sicherheit ? <Badge tone={sicherheiten[zeile.sicherheit].tone}>{sicherheiten[zeile.sicherheit].label}</Badge> : null}
            </dd>
          </div>
        ))}
      </dl>
      {ergebnis.vorschlagOffen && ergebnis.vorschlagId ? (
        <p className="grid gap-2">
          <span>Liegt als Vorschlag im Eingang – dort wird er geprüft und bestätigt.</span>
          <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: ergebnis.vorschlagId }} className={buttonLook({ size: 'md' })}>
            Im Eingang ansehen
          </Link>
        </p>
      ) : (
        <p className="grid gap-2">
          <span>
            Braucht noch Angaben{ergebnis.fehltFuerVorschlag.length > 0 ? ` (${ergebnis.fehltFuerVorschlag.join(', ')})` : ''} – das geht in der Belegprüfung.
          </span>
          <Link to="/m/$mandantId/belege" params={{ mandantId }} search={{ beleg: ergebnis.belegId }} className={buttonLook({ size: 'md' })}>
            In der Belegprüfung öffnen
          </Link>
        </p>
      )}
    </div>
  )
}
