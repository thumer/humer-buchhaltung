import type { EigenverbrauchJahr } from '../api/eigenverbrauch.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { formatEuro } from '../ui/format.ts'
import { artText, formatCent, formatKwh, mengeText } from './texte.ts'

export type Herleitung = 'menge' | 'preis' | 'betrag'

const titel: Record<Herleitung, string> = {
  menge: 'Woher die kWh kommen',
  preis: 'Woher der Preis je kWh kommt',
  betrag: 'Wie der Betrag entsteht',
}

/** Where a figure of the result comes from, step by step, with the figures the server calculated. */
export function HerleitungDialog({ daten, was, onClose }: { daten: EigenverbrauchJahr; was: Herleitung; onClose: () => void }) {
  const b = daten.berechnung
  const ergebnis = b.ergebnis
  const gewaehlt = (menge: 'Erzeugung' | 'Verkauf') => {
    const stand = b.mengen.find((entry) => entry.menge === menge)
    const quelle = stand?.quellen.find((entry) => entry.gewaehlt)
    return stand?.kwh != null && quelle ? `${formatKwh(stand.kwh)} (${artText[quelle.art]})` : 'noch keine gewählte Quelle'
  }

  return (
    <Dialog title={titel[was]} size="lg" onClose={onClose}>
      <dl className="grid gap-3 sm:grid-cols-[auto_1fr] sm:gap-x-6">
        {was === 'menge' ? (
          <>
            <dt className="text-ink-muted">{mengeText.Erzeugung.titel}</dt>
            <dd className="tabular-nums">{gewaehlt('Erzeugung')}</dd>
            <dt className="text-ink-muted">− {mengeText.Verkauf.titel}</dt>
            <dd className="tabular-nums">{gewaehlt('Verkauf')}</dd>
            <dt className="font-semibold">= Eigenverbrauch</dt>
            <dd className="font-semibold tabular-nums">{b.eigenverbrauchKwh !== null ? formatKwh(b.eigenverbrauchKwh) : '–'}</dd>
          </>
        ) : null}
        {was === 'preis' && b.methode === 'EigenerWert' ? (
          <>
            <dt className="text-ink-muted">Eigener Wert</dt>
            <dd className="tabular-nums">{b.eigenerWert ? formatCent(b.eigenerWert.cent / 100) : 'noch nicht eingetragen'}</dd>
            <dt className="text-ink-muted">Quelle</dt>
            <dd>{b.eigenerWert?.quelle ?? '–'}</dd>
            <dt className="font-semibold">gerechnet mit</dt>
            <dd className="font-semibold tabular-nums">{ergebnis ? formatCent(ergebnis.durchschnittspreis) : '–'}</dd>
          </>
        ) : null}
        {was === 'preis' && b.methode === 'Durchschnittspreis' ? (
          <>
            <dt className="text-ink-muted">Energiekosten netto, wie sie zählen</dt>
            <dd className="tabular-nums">{formatEuro(b.preis.kostenSumme)}</dd>
            <dt className="text-ink-muted">÷ gekaufte kWh, wie sie zählen</dt>
            <dd className="tabular-nums">{formatKwh(b.preis.kwhSumme)}</dd>
            <dt className="text-ink-muted">= genau</dt>
            <dd className="tabular-nums">{b.preis.exakt !== null ? formatCent(b.preis.exakt) : '–'}</dd>
            <dt className="font-semibold">gerundet</dt>
            <dd className="font-semibold tabular-nums">{b.preis.gerundet !== null ? formatCent(b.preis.gerundet) : '–'}</dd>
          </>
        ) : null}
        {was === 'betrag' && ergebnis ? (
          <>
            <dt className="text-ink-muted">Eigenverbrauch</dt>
            <dd className="tabular-nums">{formatKwh(ergebnis.kwh)}</dd>
            <dt className="text-ink-muted">× {b.methode === 'EigenerWert' ? 'eigener Wert' : 'Zukaufspreis'}</dt>
            <dd className="tabular-nums">{formatCent(ergebnis.durchschnittspreis)}</dd>
            <dt className="font-semibold">= netto</dt>
            <dd className="font-semibold tabular-nums">{formatEuro(ergebnis.betragNetto)}</dd>
            {b.umsatzsteuer === 'Umsatzsteuerpflichtig' ? (
              <>
                <dt className="text-ink-muted">+ Umsatzsteuer {b.umsatzsteuerSatzProzent} %</dt>
                <dd className="tabular-nums">{formatEuro(ergebnis.umsatzsteuer)}</dd>
                <dt className="font-semibold">= brutto</dt>
                <dd className="font-semibold tabular-nums">{formatEuro(ergebnis.betragBrutto)}</dd>
              </>
            ) : null}
          </>
        ) : null}
      </dl>
      <p className="mt-4 text-ink-muted">
        {was === 'menge'
          ? 'Erzeugt, aber nicht eingespeist: Diesen Strom hat der Haushalt selbst verbraucht. Gibt es für eine Menge mehrere Quellen, zählt die gewählte.'
          : was === 'preis'
            ? b.methode === 'EigenerWert'
              ? `${b.bewertung ?? ''} ${daten.rundungsregel}`
              : `Zukaufspreis: alle Rechnungen des Jahres zusammen, über einen Wechsel des Lieferanten hinweg. Eine Rechnung, die über das Jahr hinausreicht, zählt mit ihren Tagen im Jahr. ${daten.rundungsregel}`
            : b.methode === 'Durchschnittspreis' && b.betragMitExaktemPreis !== null && b.betragMitExaktemPreis !== ergebnis?.betragNetto
              ?`Mit dem ungerundeten Preis wären es ${formatEuro(b.betragMitExaktemPreis)} netto. ${daten.rundungsregel}`
              : daten.rundungsregel}
      </p>
      <DialogActions>
        <Button onClick={onClose}>Schließen</Button>
      </DialogActions>
    </Dialog>
  )
}
