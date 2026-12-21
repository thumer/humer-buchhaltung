import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ChevronLeft } from 'lucide-react'
import type { ReactNode, Ref } from 'react'
import { belegQuery } from '../../../api/belege.ts'
import type { BuchungEingabe } from '../../../api/buchungen.ts'
import type { VorschlagView } from '../../../api/vorschlaege.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegAnzeige } from '../../../belege/BelegAnzeige.tsx'
import { belegName } from '../../../belege/belegTexte.ts'
import { BelegHinweis } from '../../../postfach/BelegVerschieben.tsx'
import { BottomBar } from '../../../ui/BottomBar.tsx'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { EmptyState, Loading, Notice } from '../../../ui/Feedback.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Kbd, keyShortcuts } from '../../../ui/Keyboard.tsx'
import { Amount, SplitView } from '../../../ui/Layout.tsx'
import { useToast } from '../../../ui/Toast.tsx'
import type { PrototypStammdaten } from '../../model.ts'
import { BuchungAnsicht, type BetragFokus } from './BuchungAnsicht.tsx'
import { Hinweise } from './Hinweise.tsx'
import { bruttoVon, herkuenfte, korrekturSchema, titelVon, type Fehler, type Korrektur } from './vorgang.ts'

export type Aktion = 'bestaetigen' | 'gruppe' | 'ablehnen'

/**
 * One waiting Vorschlag: what it is, where it came from, the hints, the actions, and its Beleg next
 * to the prepared Buchung for comparing. Wide: the actions stand under the heading. Narrow: they
 * stand at the bottom of the screen, within reach of the thumb.
 */
export function VorgangDetail({
  vorschlag,
  nummer,
  anzahl,
  breit,
  stammdaten,
  gruppe,
  korrektur,
  betragFokus,
  fehler,
  laufend,
  headingRef,
  onBestaetigen,
  onEntscheiden,
  onGruppeBestaetigen,
  onAblehnen,
  onKorrigieren,
  onKorrekturChange,
  onVerwerfen,
  onZurListe,
}: {
  vorschlag: VorschlagView
  /** Place in the order of the waiting Vorschläge, from 1. */
  nummer: number
  anzahl: number
  breit: boolean
  stammdaten: PrototypStammdaten
  /** The alike Vorschläge that can be confirmed together with this one, itself included. */
  gruppe: readonly VorschlagView[]
  korrektur?: Korrektur
  betragFokus?: BetragFokus
  fehler?: Fehler
  /** What is being done right now; all actions wait meanwhile. */
  laufend?: Aktion
  headingRef: Ref<HTMLHeadingElement>
  /** With `eingabe` when confirmed from the correction form. */
  onBestaetigen: (eingabe?: BuchungEingabe) => void
  /** After the stop „schon gebucht“, once its decision was closed without a choice: opens it again. */
  onEntscheiden: () => void
  onGruppeBestaetigen: () => void
  onAblehnen: () => void
  onKorrigieren: (betrag?: boolean) => void
  onKorrekturChange: (korrektur: Korrektur) => void
  onVerwerfen: () => void
  onZurListe: () => void
}) {
  const mandantId = useMandantId()
  const toast = useToast()
  const buchung = vorschlag.buchung
  const id = buchung.id
  const belegId = buchung.belegIds[0]
  const beleg = useQuery({ ...belegQuery(mandantId, belegId ?? ''), enabled: belegId !== undefined })
  const herkunft = herkuenfte[buchung.herkunft]
  const HerkunftIcon = herkunft.icon
  const titel = titelVon(vorschlag)
  const korrigiert = korrektur ? korrekturSchema.safeParse(korrektur) : undefined
  const brutto = korrigiert?.success ? bruttoVon(korrigiert.data.positionen) : bruttoVon(buchung.positionen)
  const datum = korrigiert?.success ? korrigiert.data.belegdatum : buchung.belegdatum
  const formId = `korrektur-${id}`
  const beschaeftigt = laufend !== undefined

  const imFormular = (
    <Link to="/m/$mandantId/buchungen/neu" params={{ mandantId }} search={{ vorgang: id }}>
      Im vollständigen Formular bearbeiten
    </Link>
  )

  const bestaetigen = (
    <Button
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
        disabled={beschaeftigt}
        aria-keyshortcuts={keyShortcuts('Shift+Enter')}
        onClick={onGruppeBestaetigen}
        className={cx(!breit && 'col-span-2')}
      >
        {laufend === 'gruppe' ? 'Wird gebucht …' : `Alle ${gruppe.length} gleichartigen bestätigen`} <Kbd combo="Shift+Enter" />
      </Button>
    ) : null
  const ablehnen = (
    <Button disabled={beschaeftigt} onClick={onAblehnen}>
      {laufend === 'ablehnen' ? 'Wird abgelehnt …' : 'Ablehnen'}
    </Button>
  )

  return (
    <section aria-labelledby={`${id}-titel`}>
      {breit ? null : (
        // Looks like the way back on the other pages; a button, because it stays on this page.
        <p className="mb-3">
          <TextButton onClick={onZurListe} className="-ml-1 inline-flex min-h-11 items-center gap-1 pr-2 no-underline hover:underline">
            <ChevronLeft aria-hidden="true" className="size-5" />
            Alle wartenden Vorschläge
          </TextButton>
        </p>
      )}

      <div className="flex flex-wrap items-start justify-between gap-x-8 gap-y-4">
        <div className="min-w-0 flex-1 basis-80">
          <p className="text-sm text-ink-muted tabular-nums">
            Vorschlag {nummer} von {anzahl}
          </p>
          <h2 id={`${id}-titel`} ref={headingRef} tabIndex={-1} className="mt-1 scroll-mt-24 [overflow-wrap:anywhere]">
            {titel}
          </h2>
          <p className="mt-1 flex flex-wrap items-center gap-x-2 text-ink-muted">
            <span>{buchung.partnerName}</span>
            <span aria-hidden="true">·</span>
            <span>{buchung.belegnummer}</span>
          </p>
          <p className="mt-1 inline-flex flex-wrap items-center gap-x-1.5 text-sm text-ink-muted">
            <HerkunftIcon aria-hidden="true" className="size-4" />
            Eingegangen am {formatDate(vorschlag.eingegangenAm)} {herkunft.label}
            {vorschlag.bezeichnung ? <span className="[overflow-wrap:anywhere]">„{vorschlag.bezeichnung}“</span> : null}
          </p>
          {korrektur ? <p className="mt-2 text-sm text-ink-muted">Wird mit der Korrektur gebucht.</p> : null}
        </div>
        <div className={cx('grid', breit ? 'justify-items-end text-right' : 'justify-items-start')}>
          <span className="text-sm text-ink-muted">
            {buchung.art} vom {formatDate(datum)}
          </span>
          <Amount value={brutto} emphasis />
        </div>
      </div>

      {fehler ? null : <Hinweise vorschlag={vorschlag} className="mt-5" />}

      {fehler ? (
        <Notice kind="error" className="mt-5">
          <span className="block font-semibold">Nicht gebucht.</span>
          <span className="block">{fehler.message}</span>
          {fehler.details.map((detail) => (
            <span key={detail} className="block">
              {detail}
            </span>
          ))}
          <WasTun
            fehler={fehler}
            imFormular={imFormular}
            korrektur={korrektur !== undefined}
            onAblehnen={onAblehnen}
            onKorrigieren={() => onKorrigieren()}
            onEntscheiden={onEntscheiden}
          />
        </Notice>
      ) : null}

      {breit ? (
        <div className="mt-6">
          <div className="flex flex-wrap items-center gap-2">
            {bestaetigen}
            {alleBestaetigen}
            {ablehnen}
          </div>
          <p className="mt-3 max-w-prose text-sm text-ink-muted">
            Bestätigen bucht den Vorschlag. Ablehnen legt ihn ohne Buchung beiseite, etwa wenn er schon gebucht ist; ein Beleg dazu wartet dann in der Belegprüfung. Beides lässt sich gleich danach
            rückgängig machen.
          </p>
        </div>
      ) : null}

      {/* From a shared mailbox folder, or looking like a Beleg of another Mandant: the firm deserves a look before confirming. */}
      {beleg.data?.postfach?.hinweis ? (
        <div className="mt-6 max-w-prose">
          <BelegHinweis
            key={beleg.data.id}
            mandantId={mandantId}
            beleg={beleg.data}
            disabled={laufend !== undefined}
            onVerschoben={({ beleg: verschoben, ziel }) => {
              toast({ text: `„${belegName(verschoben)}“ liegt jetzt bei ${ziel.name}. Der Vorschlag hier ist abgelehnt.` })
              onZurListe()
            }}
          />
        </div>
      ) : null}

      <div className="mt-8">
        <SplitView
          first={
            belegId === undefined ? (
              <EmptyState title="Kein Beleg">
                Dieser Vorschlag kam {herkunft.label}, ohne Beleg. Er lässt sich trotzdem bestätigen; der Beleg kann später bei der Buchung angehängt werden.
              </EmptyState>
            ) : beleg.data ? (
              <BelegAnzeige mandantId={mandantId} beleg={beleg.data} pdfInline={breit} hoehe="h-[min(70dvh,52rem)]" />
            ) : beleg.isError ? (
              <Notice kind="error">Der Beleg lässt sich gerade nicht anzeigen. Bitte die Seite neu laden.</Notice>
            ) : (
              <Loading>Beleg wird geladen …</Loading>
            )
          }
          second={
            <div className="grid gap-4">
              <BuchungAnsicht
                vorschlag={vorschlag}
                stammdaten={stammdaten}
                korrektur={korrektur}
                formId={formId}
                betragFokus={betragFokus}
                onKorrigieren={() => onKorrigieren()}
                onKorrekturChange={onKorrekturChange}
                onVerwerfen={onVerwerfen}
                onBestaetigen={(eingabe) => onBestaetigen(eingabe)}
              />
              <p className="text-sm text-ink-muted">Stimmt mehr nicht als Betrag, Datum, Nummer oder Kategorie? {imFormular}; gespeichert ist der Vorschlag damit gebucht.</p>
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
            <Kbd combo="j" /> nächster Vorschlag
          </span>
          <span className="inline-flex items-center gap-2">
            <Kbd combo="k" /> vorheriger
          </span>
        </p>
      ) : (
        <BottomBar label="Aktionen zu diesem Vorschlag">
          <div className="mx-auto grid max-w-lg grid-cols-2 gap-2">
            {alleBestaetigen}
            {ablehnen}
            {bestaetigen}
          </div>
        </BottomBar>
      )}
    </section>
  )
}

/** What to do after a refusal, in the words of the case and with the way to do it. */
function WasTun({
  fehler,
  imFormular,
  korrektur,
  onAblehnen,
  onKorrigieren,
  onEntscheiden,
}: {
  fehler: Fehler
  imFormular: ReactNode
  korrektur: boolean
  onAblehnen: () => void
  onKorrigieren: () => void
  onEntscheiden: () => void
}) {
  if (fehler.status === 400) {
    return (
      <span className="mt-2 block">
        {korrektur ? (
          'Bitte die markierten Angaben in der Buchung ergänzen und noch einmal bestätigen.'
        ) : (
          <>
            Die Angaben ändern: <TextButton onClick={onKorrigieren}>Korrigieren</TextButton> oder {imFormular}.
          </>
        )}
      </span>
    )
  }
  if (fehler.doppelt) {
    // The decision opened with the refusal; closed without a choice, this is the way back to it.
    return (
      <span className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2">
        <span className="basis-full">Was tun: Mit der bestehenden Buchung vergleichen und entscheiden, ob er dazugehört.</span>
        <TextButton data-entscheiden onClick={onEntscheiden}>
          Vergleichen und entscheiden
        </TextButton>
      </span>
    )
  }
  if (fehler.status === 409) {
    return (
      <span className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2">
        <span className="basis-full">
          Was tun: Die Seite neu laden und noch einmal ansehen, oder den Vorschlag ablehnen.
        </span>
        <TextButton onClick={onAblehnen}>Vorschlag ablehnen</TextButton>
        {imFormular}
      </span>
    )
  }
  return null
}
