import { formatDateTime } from '../ui/format.ts'

// Words around the Postfachimport that are not a state of record: those sentences come from the server.

/** Today as an ISO day in this browser's time zone: the default and the latest day for „Abholen ab“. */
export function heute(): string {
  const jetzt = new Date()
  return `${jetzt.getFullYear()}-${String(jetzt.getMonth() + 1).padStart(2, '0')}-${String(jetzt.getDate()).padStart(2, '0')}`
}

/** „zuletzt abgeholt am 21.12.2026, 10:15“, or „noch nie abgeholt“. */
export function zuletztAbgeholt(zeitpunkt: string | null): string {
  return zeitpunkt ? `zuletzt abgeholt am ${formatDateTime(zeitpunkt)}` : 'noch nie abgeholt'
}

/** When nothing waits and nothing was taken over lately: nothing fetched yet, or looked at without a Beleg waiting. */
export function nichtsWartet(ordner: readonly { gemeinsam: boolean; letzterAbrufAm: string | null }[]): string {
  if (!ordner.some((eintrag) => eintrag.letzterAbrufAm)) return 'Noch keine E-Mail abgeholt.'
  return ordner.some((eintrag) => eintrag.gemeinsam)
    ? 'Zurzeit wartet hier nichts. Sicher erkannte Belege liegen gleich oben bei den Belegen; was kein Beleg ist, wird aus dem gemeinsamen Ordner nicht gezeigt.'
    : 'Zurzeit wartet hier nichts.'
}

/** For a shared folder, where the application looks at every mail: „zuletzt angesehen am 21.12.2026, 10:15“, or „noch nie angesehen“. */
export function zuletztAngesehen(zeitpunkt: string | null): string {
  return zeitpunkt ? `zuletzt angesehen am ${formatDateTime(zeitpunkt)}` : 'noch nie angesehen'
}

/** „3 Anhänge warten auf eine Zuordnung.“ – the count of the server in words. */
export function wartenAufZuordnung(anzahl: number): string {
  return anzahl === 1 ? 'Ein Anhang wartet auf eine Zuordnung.' : `${anzahl} Anhänge warten auf eine Zuordnung.`
}

/** The shared folder offered first when setting one up: the inbox, as Outlook and Gmail name it. */
export function istPosteingang(pfad: string): boolean {
  return /^(posteingang|inbox)$/i.test(pfad.trim())
}

/** How often the background run fetches, as the administration configured it. */
export function abholTakt(minuten: number): string {
  if (minuten <= 0) return 'Im Hintergrund wird nicht abgeholt.'
  return minuten === 1 ? 'Im Hintergrund wird jede Minute abgeholt.' : `Im Hintergrund wird alle ${minuten} Minuten abgeholt.`
}

/** The sentence and the hint of the server in one line, for a notice. */
export function mitHinweis(text: string, hinweis: string | null | undefined): string {
  return hinweis ? `${text} ${hinweis}` : text
}
