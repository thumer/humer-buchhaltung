import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeftRight } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { ApiError } from '../api/client.ts'
import {
  buchungenKeys,
  useZusammenfuehren,
  zusammenfuehrenVorschauQuery,
  type BuchungView,
  type DoppeltesPaar,
  type Zusammengefuehrt,
  type ZusammenfuehrungFolgen,
} from '../api/buchungen.ts'
import { errorText } from '../api/queries.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { formatCount, formatDate, formatEuro } from '../ui/format.ts'
import { Amount } from '../ui/Layout.tsx'
import { BelegeDialog } from './BelegeDialog.tsx'
import { RolleBadge } from './BuchungSeite.tsx'
import { buchungName, dazuSatz, herkunftKurz, zahlungswegText, zeitraumText } from './texte.ts'

/** What went wrong when merging, and whether merging can be tried again from here. */
interface Fehler {
  text: string
  nochmal: boolean
}

/**
 * Before merging: what stays, what it receives from the other one, what disappears, and the Buchung as the server would
 * make it – everything from the preview of the server. „Die andere behalten“ asks the server again with the roles
 * swapped. Only „Zusammenführen“ changes anything; a refusal is shown as the server's sentence.
 */
export function ZusammenfuehrenDialog({
  mandantId,
  paar,
  onClose,
  onZusammengefuehrt,
}: {
  mandantId: string
  paar: DoppeltesPaar
  onClose: () => void
  /** Called once merged; the lists have reloaded by then. */
  onZusammengefuehrt: (ergebnis: Zusammengefuehrt) => void
}) {
  const queryClient = useQueryClient()
  const [getauscht, setGetauscht] = useState(false)
  const [fehler, setFehler] = useState<Fehler | null>(null)
  const [belegeVon, setBelegeVon] = useState<BuchungView | null>(null)
  const zusammenfuehren = useZusammenfuehren(mandantId)

  const bleibtId = getauscht ? paar.entfaellt.id : paar.bleibt.id
  const andereId = getauscht ? paar.bleibt.id : paar.entfaellt.id
  // While merging and after it the preview is not asked again: the Buchung that is deleted would answer „nicht gefunden“.
  const vorschau = useQuery({
    ...zusammenfuehrenVorschauQuery(mandantId, bleibtId, andereId),
    enabled: !zusammenfuehren.isPending && !zusammenfuehren.isSuccess,
    staleTime: 0,
  })
  const daten = vorschau.data

  function tauschen() {
    setFehler(null)
    setGetauscht((wert) => !wert)
  }

  function ausfuehren() {
    if (!daten || daten.ablehnung) return
    setFehler(null)
    zusammenfuehren
      .mutateAsync({ id: daten.bleibt.id, eingabe: { andereBuchungId: daten.entfaellt.id, version: daten.bleibt.version, andereVersion: daten.entfaellt.version } })
      .then(onZusammengefuehrt)
      .catch((error: unknown) => {
        // Whatever the refusal, the list and the preview show the current state again.
        void queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
        if (error instanceof ApiError && error.status === 409 && error.title === 'Inzwischen geändert') {
          setFehler({ text: 'Eine der beiden Buchungen wurde inzwischen an anderer Stelle geändert. Die Vorschau zeigt jetzt den neuen Stand – bitte noch einmal ansehen und dann zusammenführen.', nochmal: true })
        } else if (error instanceof ApiError && error.status === 404) {
          setFehler({ text: `Eine der beiden Buchungen gibt es nicht mehr, vielleicht wurde das Paar schon zusammengeführt. Die Liste ist neu geladen; bitte diesen Dialog schließen.`, nochmal: false })
        } else if (error instanceof ApiError && error.status === 409) {
          setFehler({ text: `${error.message} Es wurde nichts geändert.`, nochmal: false })
        } else {
          setFehler({ text: `${errorText(error)} Es wurde nichts geändert.`, nochmal: true })
        }
      })
  }

  const laeuft = zusammenfuehren.isPending || zusammenfuehren.isSuccess
  const bereit = daten !== undefined && !daten.ablehnung && daten.ergebnis !== null && (fehler === null || fehler.nochmal) && !vorschau.isFetching && !laeuft

  return (
    <Dialog
      title={`Zusammenführen: ${paar.bleibt.partnerName || 'Unbekannter Partner'} · ${formatEuro(paar.bleibt.brutto)}`}
      description="Aus zwei Buchungen wird eine. Was bleibt, was dazukommt und was entfällt, steht hier – geändert wird erst mit „Zusammenführen“."
      size="xl"
      onClose={onClose}
    >
      <div className="grid gap-5">
        <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 rounded-control bg-sunken px-4 py-3">
          <p className="min-w-0 flex-[1_1_16rem]">
            {getauscht
              ? 'Abweichend von der Empfehlung bleibt hier die andere Buchung.'
              : 'Empfohlen: Es bleibt die Buchung mit dem Beleg; die doppelte wird gelöscht.'}
          </p>
          <Button size="sm" onClick={tauschen} disabled={laeuft} className="max-sm:w-full">
            <ArrowLeftRight aria-hidden="true" className="size-4" />
            {getauscht ? 'Wieder wie empfohlen' : 'Die andere behalten'}
          </Button>
        </div>

        {vorschau.isPending ? (
          <Loading>Die Vorschau wird geladen …</Loading>
        ) : vorschau.error && !daten ? (
          <Notice kind="error">{errorText(vorschau.error)}</Notice>
        ) : daten ? (
          <>
            <div className="grid gap-3 lg:grid-cols-3">
              <Teil titel="Bleibt" rolle="bleibt">
                <Kurz buchung={daten.bleibt} />
                <p className="text-sm text-ink-muted">Mit ihrem Text, ihrer Kategorie und ihrer Beleg-Nr.</p>
                <BelegeZeile buchung={daten.bleibt} onAnsehen={() => setBelegeVon(daten.bleibt)} />
              </Teil>
              <Teil titel="Bekommt dazu">
                {daten.folgen ? <Dazu folgen={daten.folgen} entfaellt={daten.entfaellt} onBelegeAnsehen={() => setBelegeVon(daten.entfaellt)} /> : <p className="text-ink-muted">–</p>}
              </Teil>
              <Teil titel="Entfällt" rolle="entfaellt">
                <Kurz buchung={daten.entfaellt} />
                <p className="text-sm">
                  Wird gelöscht, nicht storniert – sie war nie richtig. Was an ihr hängt, geht auf die bleibende über; ihr Text und ihre Beleg-Nr. entfallen.
                </p>
              </Teil>
            </div>

            {daten.ablehnung ? (
              <Notice kind="warning">
                <span className="font-semibold">So geht es nicht.</span> {daten.ablehnung.satz}
              </Notice>
            ) : daten.ergebnis ? (
              <Ergebnis ergebnis={daten.ergebnis} betrag={paar.bleibt.brutto} folgen={daten.folgen} />
            ) : null}
          </>
        ) : null}

        {fehler ? <Notice kind="error">{fehler.text}</Notice> : null}

        <div>
          <p className="font-semibold">Das lässt sich nicht rückgängig machen.</p>
          <p className="text-ink-muted">Die gelöschte Buchung käme nur zurück, indem sie neu erfasst wird. Beleg und Bankzeile gehen nicht verloren.</p>
          <DialogActions className="mt-4">
            <Button onClick={onClose}>Abbrechen</Button>
            {/* Not `disabled` while it waits: a disabled button would lose the focus to the page. */}
            <Button
              variant="primary"
              onClick={() => {
                if (bereit) ausfuehren()
              }}
              aria-disabled={!bereit}
              className={bereit ? undefined : 'cursor-not-allowed opacity-55'}
            >
              {zusammenfuehren.isPending ? 'Wird zusammengeführt …' : 'Zusammenführen'}
            </Button>
          </DialogActions>
        </div>
      </div>

      {belegeVon ? (
        <BelegeDialog mandantId={mandantId} buchungId={belegeVon.id} titel={`Beleg von ${buchungName(belegeVon)}`} onClose={() => setBelegeVon(null)} />
      ) : null}
    </Dialog>
  )
}

function Teil({ titel, rolle, children }: { titel: string; rolle?: 'bleibt' | 'entfaellt'; children: ReactNode }) {
  return (
    <section aria-label={titel} className={rolle === 'bleibt' ? 'grid content-start gap-2 rounded-control border border-accent p-4' : 'grid content-start gap-2 rounded-control border border-line p-4'}>
      <h3 className="flex items-center gap-2">{rolle ? <RolleBadge rolle={rolle} /> : titel}</h3>
      {children}
    </section>
  )
}

/** A Buchung in three lines: number and date, where it came from, its positions. */
function Kurz({ buchung }: { buchung: BuchungView }) {
  const herkunft = herkunftKurz(buchung.herkunft)
  return (
    <div className="grid gap-1">
      <p className="font-semibold [overflow-wrap:anywhere]">{buchungName(buchung)}</p>
      <p className="text-sm text-ink-muted">
        {buchung.art}
        {herkunft ? `, ${herkunft}` : ''} · {zahlungText(buchung)}
      </p>
      <ul className="text-sm [overflow-wrap:anywhere]">
        {buchung.positionen.map((position) => (
          <li key={position.nr}>
            {position.bezeichnung || 'Ohne Text'} <span className="text-ink-muted">· {position.kategorieName}</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

function zahlungText(buchung: BuchungView): string {
  if (buchung.bankzeilen.length > 0) return `bezahlt am ${formatDate(buchung.zahlungsdatum ?? buchung.bankzeilen[0]?.buchungsdatum ?? '')}, mit Bankzeile`
  if (buchung.zahlungsdatum) return `bezahlt am ${formatDate(buchung.zahlungsdatum)} (${zahlungswegText(buchung)}), ohne Bankzeile`
  return buchung.zahlungsweg === 'Entnahme' ? 'Entnahme' : 'unbezahlt'
}

function BelegeZeile({ buchung, onAnsehen }: { buchung: BuchungView; onAnsehen: () => void }) {
  if (buchung.belegIds.length === 0) return <p className="text-sm">{buchung.rechnung ? `Rechnung ${buchung.rechnung.nummer ?? ''}` : 'Kein Beleg'}</p>
  return (
    <p className="text-sm">
      {buchung.belegIds.length === 1 ? 'Beleg' : formatCount(buchung.belegIds.length, 'Beleg', 'Belege')} –{' '}
      <TextButton onClick={onAnsehen}>
        ansehen<span className="sr-only">: Beleg von {buchungName(buchung)}</span>
      </TextButton>
    </p>
  )
}

/** What moves over, as the server's `folgen` say. */
function Dazu({ folgen, entfaellt, onBelegeAnsehen }: { folgen: ZusammenfuehrungFolgen; entfaellt: BuchungView; onBelegeAnsehen: () => void }) {
  return (
    <div className="grid gap-2">
      <p>{dazuSatz(folgen)}</p>
      <ul className="grid gap-2 text-sm">
        {folgen.belegeDazu.length > 0 ? (
          <li>
            {formatCount(folgen.belegeDazu.length, 'Beleg', 'Belege')} –{' '}
            <TextButton onClick={onBelegeAnsehen}>
              ansehen<span className="sr-only">: Beleg von {buchungName(entfaellt)}</span>
            </TextButton>
          </li>
        ) : null}
        {folgen.bankzeilenDazu.map((zeile) => (
          <li key={zeile.id} className="grid gap-0.5">
            <span>
              Bankzeile vom {formatDate(zeile.buchungsdatum)}, {zeile.bankkontoLabel}, <Amount value={zeile.betrag} />
            </span>
            <span className="line-clamp-2 text-ink-muted [overflow-wrap:anywhere]">{zeile.text}</span>
          </li>
        ))}
        {folgen.zahlung === 'Uebernommen' && folgen.zahlungsdatum ? (
          <li>
            Zahlung am {formatDate(folgen.zahlungsdatum)} ({zahlungswegText(folgen)})
          </li>
        ) : null}
      </ul>
    </div>
  )
}

/** The staying Buchung as the server would make it. */
function Ergebnis({ ergebnis, betrag, folgen }: { ergebnis: BuchungView; betrag: number; folgen: ZusammenfuehrungFolgen | null }) {
  return (
    <section aria-labelledby="ergebnis-titel" className="grid gap-3 rounded-control bg-accent-soft p-4">
      <h3 id="ergebnis-titel">So sieht die Buchung danach aus</h3>
      <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-2">
        <Wert term="Betrag">
          <Amount value={betrag} /> ({ergebnis.art})
        </Wert>
        <Wert term="Zählt am">
          {ergebnis.stichtagVorlaeufig ? `noch nicht – unbezahlt (Belegdatum ${formatDate(ergebnis.belegdatum)})` : formatDate(ergebnis.stichtag)}
        </Wert>
        <Wert term="Zeitraum">{ergebnis.zeitraum ? zeitraumText(ergebnis.zeitraum) : 'zählt erst mit der Zahlung'}</Wert>
        <Wert term="Zahlung">
          {ergebnis.zahlungsdatum ? `${formatDate(ergebnis.zahlungsdatum)} (${zahlungswegText(ergebnis)})` : ergebnis.zahlungsweg === 'Entnahme' ? 'Entnahme' : 'unbezahlt'}
        </Wert>
        <Wert term="Belege">{ergebnis.belegIds.length === 0 ? (ergebnis.rechnung ? `Rechnung ${ergebnis.rechnung.nummer ?? ''}` : 'keiner') : formatCount(ergebnis.belegIds.length, 'Beleg', 'Belege')}</Wert>
        <Wert term="Bankzeilen">
          {ergebnis.bankzeilen.length === 0
            ? 'keine'
            : ergebnis.bankzeilen.map((zeile) => `${formatDate(zeile.buchungsdatum)} (${zeile.bankkontoLabel})`).join(', ')}
        </Wert>
      </dl>
      {folgen ? <p>{folgen.satz}</p> : null}
    </section>
  )
}

function Wert({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="grid gap-0.5">
      <dt className="text-sm text-ink-muted">{term}</dt>
      <dd className="[overflow-wrap:anywhere]">{children}</dd>
    </div>
  )
}
