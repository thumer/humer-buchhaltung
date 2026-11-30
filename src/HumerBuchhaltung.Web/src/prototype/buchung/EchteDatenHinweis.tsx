/**
 * Stands on the screens that already run on the server (Buchungsliste, Buchung erfassen,
 * Belegprüfung) instead of the prototype notice: what they show is stored, while the Eingang they
 * lead to is still the prototype's.
 */
export function EchteDatenHinweis() {
  return (
    <div className="no-print mb-6 rounded-control border border-dashed border-line-strong px-3.5 py-2 text-sm text-ink-muted">
      <p>Buchungen, Belege und Vorlagen werden gespeichert. Der Eingang ist noch ein Entwurf mit erfundenen Daten.</p>
    </div>
  )
}
