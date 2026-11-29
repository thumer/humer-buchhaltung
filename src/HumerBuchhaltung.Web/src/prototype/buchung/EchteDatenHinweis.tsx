/**
 * Stands on the screens that already run on the server (Buchungsliste, Buchung erfassen) instead
 * of the prototype notice: their Buchungen are stored, while Vorlagen, Belege and the Eingang
 * they touch are still the prototype's.
 */
export function EchteDatenHinweis() {
  return (
    <div className="no-print mb-6 rounded-control border border-dashed border-line-strong px-3.5 py-2 text-sm text-ink-muted">
      <p>Buchungen werden gespeichert. Vorlagen, Belege und Eingang sind noch ein Entwurf mit erfundenen Daten.</p>
    </div>
  )
}
