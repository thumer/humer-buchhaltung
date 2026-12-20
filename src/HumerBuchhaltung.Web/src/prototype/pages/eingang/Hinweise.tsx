import { Link } from '@tanstack/react-router'
import type { DuplicateHint } from '../../../api/belege.ts'
import type { VorschlagView } from '../../../api/vorschlaege.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { cx } from '../../../ui/cx.ts'
import { Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { dublettenText, gesperrtText, nachgeholtText } from './vorgang.ts'

/** What a person should know before confirming, one notice each; nothing when there is nothing. */
export function Hinweise({ vorschlag, className }: { vorschlag: VorschlagView; className?: string }) {
  const buchung = vorschlag.buchung
  const mandantId = useMandantId()
  // An older server sends no hints of the import; that counts as none.
  const uebernahmeHinweise: readonly string[] = (vorschlag as Partial<VorschlagView>).hinweise ?? []
  if (!buchung.gesperrt && !buchung.nachgeholtIn && vorschlag.regelverstoesse.length === 0 && vorschlag.dubletten.length === 0 && uebernahmeHinweise.length === 0) return null
  return (
    <div className={cx('grid gap-2', className)}>
      {uebernahmeHinweise.length > 0 ? (
        <Notice kind="info">
          <span className="block font-semibold">Hinweise der Übernahme</span>
          {uebernahmeHinweise.map((satz) => (
            <span key={satz} className="block">
              {satz}
            </span>
          ))}
        </Notice>
      ) : null}
      {buchung.nachgeholtIn ? <Notice>{nachgeholtText(buchung)}</Notice> : null}
      {buchung.gesperrt ? (
        <Notice kind="warning">
          {gesperrtText(buchung)} Hier lässt sich der Vorschlag deshalb nicht bestätigen: als Nachtrag auf der Seite{' '}
          <Link to="/m/$mandantId/uva" params={{ mandantId }}>
            UVA
          </Link>{' '}
          erfassen und mit einer Berichtigung melden, oder ablehnen.
        </Notice>
      ) : null}
      {vorschlag.regelverstoesse.map((satz) => (
        <Notice key={satz} kind="warning">
          {satz}
        </Notice>
      ))}
      {vorschlag.dubletten.map((hint) => (
        <Notice key={hint.buchungId} kind="warning">
          <DublettenSatz hint={hint} />
        </Notice>
      ))}
    </div>
  )
}

function DublettenSatz({ hint }: { hint: DuplicateHint }) {
  const mandantId = useMandantId()
  return (
    <>
      {dublettenText(hint)}{' '}
      {hint.status === 'Vorschlag' ? (
        <Link to="/m/$mandantId/eingang" params={{ mandantId }} search={{ vorgang: hint.buchungId }}>
          Diesen Vorschlag ansehen
        </Link>
      ) : (
        <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: hint.buchungId }}>
          Buchung {hint.belegnummer} vom {formatDate(hint.belegdatum)} ansehen
        </Link>
      )}
      . Ist es derselbe Geschäftsfall, bitte nicht noch einmal buchen.
    </>
  )
}
