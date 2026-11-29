import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import type { ReactNode, Ref } from 'react'
import { useMandantId } from '../../../app/mandantContext.ts'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { EmptyState, Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Kbd, keyShortcuts } from '../../../ui/Keyboard.tsx'
import { Amount, SplitView } from '../../../ui/Layout.tsx'
import { BelegPreview } from '../../components/BelegPreview.tsx'
import { SicherheitBadge } from '../../components/StatusBadge.tsx'
import type { Buchung, BuchungEingabe, Eingangsvorgang, Meldezeitraum, PrototypStammdaten } from '../../model.ts'
import { belegQuery } from '../../queries.ts'
import { BuchungAnsicht, type BetragFokus } from './BuchungAnsicht.tsx'
import { bestehendeBuchung, eingabeMitKorrektur, feldSicherheit, quellen, summeEingabe, type Fehler, type Korrektur } from './vorgang.ts'

export type Aktion = 'bestaetigen' | 'gruppe' | 'ablehnen'

/**
 * One waiting Vorgang: what it is, the hints, the actions, and the Beleg next to the prepared
 * Buchung for comparing. Wide: the actions stand under the heading. Narrow: they stand at the
 * bottom of the screen, within reach of the thumb.
 */
export function VorgangDetail({
  vorgang,
  nummer,
  anzahl,
  breit,
  stammdaten,
  meldezeitraeume,
  buchungen,
  gruppe,
  korrektur,
  betragFokus,
  fehler,
  laufend,
  headingRef,
  onBestaetigen,
  onGruppeBestaetigen,
  onAblehnen,
  onKorrigieren,
  onKorrekturChange,
  onVerwerfen,
  onZurListe,
}: {
  vorgang: Eingangsvorgang
  /** Place in the order of the waiting Vorgänge, from 1. */
  nummer: number
  anzahl: number
  breit: boolean
  stammdaten: PrototypStammdaten
  meldezeitraeume: readonly Meldezeitraum[]
  /** Buchungen of the year of the Vorgang, to find the one it may duplicate. */
  buchungen: readonly Buchung[]
  /** The alike Vorgänge that can be confirmed together with this one, itself included. */
  gruppe: readonly Eingangsvorgang[]
  korrektur?: Korrektur
  betragFokus?: BetragFokus
  fehler?: Fehler
  /** What is being done right now; all actions wait meanwhile. */
  laufend?: Aktion
  headingRef: Ref<HTMLHeadingElement>
  /** With `eingabe` when confirmed from the correction form. */
  onBestaetigen: (eingabe?: BuchungEingabe) => void
  onGruppeBestaetigen: () => void
  onAblehnen: () => void
  onKorrigieren: (betrag?: boolean) => void
  onKorrekturChange: (korrektur: Korrektur) => void
  onVerwerfen: () => void
  onZurListe: () => void
}) {
  const mandantId = useMandantId()
  const belegId = vorgang.belegId
  const beleg = useQuery({ ...belegQuery(mandantId, belegId ?? ''), enabled: belegId !== undefined })
  const vorschlag = vorgang.vorschlag
  const partner = stammdaten.partner.find((entry) => entry.id === vorschlag.partnerId)
  const quelle = quellen[vorgang.quelle]
  const QuelleIcon = quelle.icon
  const gezeigt = (korrektur && eingabeMitKorrektur(vorschlag, korrektur)) || vorschlag
  const betragUnsicher = feldSicherheit(beleg.data).betrag !== 'Hoch'
  const vorhanden = bestehendeBuchung(vorschlag, buchungen)
  const formId = `korrektur-${vorgang.id}`
  const beschaeftigt = laufend !== undefined

  const zurBuchung = vorhanden ? (
    <Link to="/m/$mandantId/buchungen/$buchungId" params={{ mandantId, buchungId: vorhanden.id }}>
      Gebuchte Rechnung {vorhanden.belegnummer} ansehen
    </Link>
  ) : null

  const bestaetigen = (
    <Button
      key="bestaetigen"
      variant="primary"
      type={korrektur ? 'submit' : 'button'}
      form={korrektur ? formId : undefined}
      disabled={beschaeftigt}
      aria-keyshortcuts={keyShortcuts('Enter')}
      onClick={korrektur ? undefined : () => onBestaetigen()}
    >
      {laufend === 'bestaetigen' ? 'Wird gebucht …' : 'Bestätigen'} <Kbd combo="Enter" />
    </Button>
  )
  const alleBestaetigen =
    gruppe.length > 1 ? (
      <Button
        key="gruppe"
        disabled={beschaeftigt}
        aria-keyshortcuts={keyShortcuts('Shift+Enter')}
        onClick={onGruppeBestaetigen}
        className={cx(!breit && 'col-span-2')}
      >
        {laufend === 'gruppe' ? 'Wird gebucht …' : `Alle ${gruppe.length} gleichartigen bestätigen`} <Kbd combo="Shift+Enter" />
      </Button>
    ) : null
  const ablehnen = (
    <Button key="ablehnen" disabled={beschaeftigt} onClick={onAblehnen}>
      {laufend === 'ablehnen' ? 'Wird abgelehnt …' : 'Ablehnen'}
    </Button>
  )

  return (
    <section aria-labelledby={`${vorgang.id}-titel`} className={cx(!breit && 'pb-40')}>
      {breit ? null : (
        <Button variant="ghost" size="sm" className="-ml-3 mb-3" onClick={onZurListe}>
          <ChevronLeft aria-hidden="true" className="size-4" /> Alle wartenden Vorgänge
        </Button>
      )}

      <div className="flex flex-wrap items-start justify-between gap-x-8 gap-y-4">
        <div className="min-w-0 flex-1 basis-80">
          <p className="text-sm text-ink-muted tabular-nums">
            Vorgang {nummer} von {anzahl}
          </p>
          <h2 id={`${vorgang.id}-titel`} ref={headingRef} tabIndex={-1} className="mt-1 scroll-mt-24 [overflow-wrap:anywhere]">
            {vorgang.titel}
          </h2>
          <p className="mt-1 flex flex-wrap items-center gap-x-2 text-ink-muted">
            <span>{partner?.name ?? 'Partner noch nicht erkannt'}</span>
            <span aria-hidden="true">·</span>
            <span className="inline-flex items-center gap-1.5">
              <QuelleIcon aria-hidden="true" className="size-4" />
              Eingegangen am {formatDate(vorgang.eingegangenAm)} {quelle.label}
            </span>
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            <SicherheitBadge sicherheit={vorgang.sicherheit} />
            {korrektur ? <span className="text-sm text-ink-muted">Wird mit der Korrektur gebucht.</span> : null}
          </div>
        </div>
        <div className={cx('grid', breit ? 'justify-items-end text-right' : 'justify-items-start')}>
          <span className="text-sm text-ink-muted">
            {vorschlag.art} vom {formatDate(gezeigt.belegdatum)}
          </span>
          <Amount value={summeEingabe(gezeigt).brutto} emphasis />
        </div>
      </div>

      {vorgang.hinweise.length > 0 || vorhanden ? (
        <div className="mt-5 grid gap-2">
          {vorgang.hinweise.map((hinweis) => (
            <Notice key={hinweis} kind="warning">
              {hinweis}
            </Notice>
          ))}
          {vorhanden && !fehler ? (
            <p className="text-ink-muted">
              Eine Dublette ist derselbe Beleg ein zweites Mal. Zum Vergleich: {zurBuchung}. Ist es dieselbe, diesen Vorgang ablehnen.
            </p>
          ) : null}
          {betragUnsicher && !korrektur ? (
            <p>
              <TextButton onClick={() => onKorrigieren(true)}>Betrag korrigieren</TextButton>
            </p>
          ) : null}
        </div>
      ) : null}

      {fehler ? (
        <Notice kind="error" className="mt-5">
          <span className="block font-semibold">Nicht gebucht.</span>
          <span className="block">{fehler.message}</span>
          {fehler.details.map((detail) => (
            <span key={detail} className="block">
              {detail}
            </span>
          ))}
          <WasTun fehler={fehler} vorhanden={zurBuchung} art={vorschlag.art} korrektur={korrektur !== undefined} onAblehnen={onAblehnen} onKorrigieren={() => onKorrigieren()} />
        </Notice>
      ) : null}

      <div className={cx(breit ? 'mt-6' : 'fixed inset-x-0 bottom-0 z-20 border-t border-line bg-surface px-4 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] shadow-xl')}>
        <div className={cx(breit ? 'flex flex-wrap items-center gap-2' : 'mx-auto grid max-w-lg grid-cols-2 gap-2')}>
          {breit ? [bestaetigen, alleBestaetigen, ablehnen] : [alleBestaetigen, ablehnen, bestaetigen]}
        </div>
        {breit ? (
          <p className="mt-3 max-w-prose text-sm text-ink-muted">
            Bestätigen bucht den Vorgang. Ablehnen legt ihn ohne Buchung beiseite, etwa wenn er schon gebucht ist. Beides lässt sich gleich danach rückgängig machen.
          </p>
        ) : null}
      </div>

      <div className="mt-8">
        <SplitView
          first={
            belegId === undefined ? (
              <EmptyState title="Kein Beleg">
                Dieser Vorgang kam {quelle.label}, ohne Beleg. Er lässt sich trotzdem bestätigen; der Beleg kann später unter „Belege“ angehängt werden.
              </EmptyState>
            ) : beleg.data ? (
              <BelegPreview beleg={beleg.data} />
            ) : beleg.isError ? (
              <Notice kind="error">Der Beleg lässt sich gerade nicht anzeigen. Bitte die Seite neu laden.</Notice>
            ) : (
              <Loading>Beleg wird geladen …</Loading>
            )
          }
          second={
            <div className="grid gap-4">
              <BuchungAnsicht
                vorgang={vorgang}
                stammdaten={stammdaten}
                beleg={beleg.data}
                meldezeitraeume={meldezeitraeume}
                korrektur={korrektur}
                formId={formId}
                betragFokus={betragFokus}
                onKorrigieren={() => onKorrigieren()}
                onKorrekturChange={onKorrekturChange}
                onVerwerfen={onVerwerfen}
                onBestaetigen={(eingabe) => onBestaetigen(eingabe)}
              />
              <p className="text-sm text-ink-muted">
                Stimmt mehr nicht als Betrag, Datum, Nummer oder Kategorie? Dann den Vorgang ablehnen und die Buchung selbst{' '}
                <Link to="/m/$mandantId/buchungen/neu" params={{ mandantId }} search={{ art: vorschlag.art }}>
                  erfassen
                </Link>
                .
              </p>
            </div>
          }
        />
      </div>

      {breit ? (
        <p className="mt-8 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm text-ink-muted pointer-coarse:hidden">
          <span className="inline-flex items-center gap-2">
            <Kbd combo="Enter" /> bestätigen
          </span>
          {gruppe.length > 1 ? (
            <span className="inline-flex items-center gap-2">
              <Kbd combo="Shift+Enter" /> alle gleichartigen
            </span>
          ) : null}
          <span className="inline-flex items-center gap-2">
            <Kbd combo="j" /> nächster Vorgang
          </span>
          <span className="inline-flex items-center gap-2">
            <Kbd combo="k" /> vorheriger
          </span>
        </p>
      ) : null}
    </section>
  )
}

/** What to do after a refusal, in the words of the case and with the way to do it. */
function WasTun({
  fehler,
  vorhanden,
  art,
  korrektur,
  onAblehnen,
  onKorrigieren,
}: {
  fehler: Fehler
  vorhanden: ReactNode
  art: Eingangsvorgang['vorschlag']['art']
  korrektur: boolean
  onAblehnen: () => void
  onKorrigieren: () => void
}) {
  const mandantId = useMandantId()
  if (fehler.status === 400) {
    return (
      <span className="mt-2 block">
        {korrektur ? (
          'Bitte die markierten Angaben in der Buchung ergänzen und noch einmal bestätigen.'
        ) : (
          <>
            Die Angaben ergänzen: <TextButton onClick={onKorrigieren}>Korrigieren</TextButton>
          </>
        )}
      </span>
    )
  }
  if (fehler.status === 409) {
    return (
      <span className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2">
        <span className="basis-full">
          {vorhanden
            ? 'Was tun: Ist es dieselbe Rechnung wie die schon gebuchte, diesen Vorgang ablehnen.'
            : 'Was tun: Diesen Vorgang ablehnen und die Buchung, falls nötig, im laufenden Zeitraum neu erfassen.'}
        </span>
        <TextButton onClick={onAblehnen}>Vorgang ablehnen</TextButton>
        {vorhanden ?? (
          <Link to="/m/$mandantId/buchungen/neu" params={{ mandantId }} search={{ art }}>
            Buchung erfassen
          </Link>
        )}
      </span>
    )
  }
  return null
}
