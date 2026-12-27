import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Mail, Paperclip } from 'lucide-react'
import { useRef, useState } from 'react'
import {
  postfachUebersichtQuery,
  usePostfachAbholen,
  usePostfachErledigt,
  usePostfachUebernehmen,
  type PostfachAnhangView,
  type PostfachNachrichtView,
} from '../api/postfach.ts'
import { errorText } from '../api/queries.ts'
import { uploadSatz } from '../belege/belegTexte.ts'
import { Button } from '../ui/Button.tsx'
import { Disclosure } from '../ui/Disclosure.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatBytes, formatDateTime } from '../ui/format.ts'
import { useToast } from '../ui/Toast.tsx'
import { mitHinweis, nichtsWartet, zuletztAbgeholt } from './texte.ts'
import { Zuordnen } from './Zuordnen.tsx'

/**
 * „Aus dem Postfach“ on the page of the Belege that are not booked yet: from which folder mails are fetched and when last,
 * „Jetzt abholen“, and what of the fetched mails was not taken over, each with the server's reason, „Doch übernehmen“
 * where that works and „Erledigt“ to tick a mail off. Shown only when the Mandant has a folder. A quiet section: the page
 * keeps its own main action.
 */
export function AusDemPostfach({ mandantId }: { mandantId: string }) {
  const uebersicht = useQuery(postfachUebersichtQuery(mandantId))
  const abholen = usePostfachAbholen(mandantId)
  const [zuletztOffen, setZuletztOffen] = useState(false)
  const heading = useRef<HTMLHeadingElement>(null)

  const daten = uebersicht.data
  // Without a folder, or while the overview cannot be read, the page stays as it is without the Postfachimport.
  if (!daten?.eingerichtet) return null

  const ergebnis = abholen.data

  return (
    <section aria-labelledby="aus-dem-postfach" className="mt-10 grid gap-4 border-t border-line pt-6">
      <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-3">
        <div className="grid min-w-0 flex-[1_1_18rem] gap-1">
          <h2 id="aus-dem-postfach" ref={heading} tabIndex={-1} className="scroll-mt-24">
            Aus dem Postfach
          </h2>
          <ul className="grid gap-0.5 text-sm text-ink-muted">
            {daten.ordner.map((ordner) => (
              <li key={ordner.id} className="[overflow-wrap:anywhere]">
                <span className="font-medium text-ink">{ordner.pfad}</span>
                {ordner.gemeinsam ? ' (gemeinsam)' : ''} · {ordner.konto} · {zuletztAbgeholt(ordner.letzterAbrufAm)}
                {ordner.hinweis ? <span className="block text-warning">{ordner.hinweis}</span> : null}
              </li>
            ))}
          </ul>
        </div>
        <Button disabled={abholen.isPending} aria-busy={abholen.isPending} onClick={() => abholen.mutate()} className="max-sm:w-full">
          <Mail aria-hidden="true" className="size-4" />
          {abholen.isPending ? 'Wird abgeholt …' : 'Jetzt abholen'}
        </Button>
      </div>

      {/* Always there, so that the result of „Jetzt abholen“ is read out when it arrives. */}
      <p aria-live="polite" className={ergebnis ? 'rounded-control bg-sunken px-3.5 py-3' : 'sr-only'}>
        {ergebnis ? mitHinweis(ergebnis.text, ergebnis.hinweis) : ''}
      </p>
      {abholen.error ? <Notice kind="error">{errorText(abholen.error, 'Das Abholen hat nicht geklappt. Bitte später noch einmal versuchen.')}</Notice> : null}
      {daten.hinweis ? <Notice kind="warning">{daten.hinweis}</Notice> : null}

      {/* What waits for someone working in all firms of a shared folder is said by the server's hint above. */}
      {daten.zuordnen.length > 0 ? (
        <Zuordnen mandantId={mandantId} eintraege={daten.zuordnen} onErledigt={() => heading.current?.focus()} />
      ) : null}

      {daten.zuKlaeren.length > 0 ? (
        <div className="grid gap-3">
          <h3 className="text-lg">
            Nicht übernommen <span className="text-ink-muted tabular-nums">({daten.zuKlaeren.length})</span>
          </h3>
          <p className="max-w-prose text-ink-muted">Aus diesen E-Mails ist nicht alles ein Beleg geworden. Was stimmt, mit „Erledigt“ abhaken.</p>
          <ul className="grid gap-3" aria-label="E-Mails mit Anhängen, die nicht übernommen wurden">
            {daten.zuKlaeren.map((nachricht) => (
              <Nachricht key={nachricht.id} mandantId={mandantId} nachricht={nachricht} abhakbar onAbgehakt={() => heading.current?.focus()} />
            ))}
          </ul>
        </div>
      ) : null}

      {daten.zuletztAbgeholt.length > 0 ? (
        <Disclosure
          label={`Zuletzt abgeholt (${daten.zuletztAbgeholt.length})`}
          summary="Die zuletzt abgeholten E-Mails und was aus ihren Anhängen wurde."
          open={zuletztOffen}
          onOpenChange={setZuletztOffen}
        >
          <ul className="grid gap-3" aria-label="Zuletzt abgeholte E-Mails">
            {daten.zuletztAbgeholt.map((nachricht) => (
              <Nachricht key={nachricht.id} mandantId={mandantId} nachricht={nachricht} />
            ))}
          </ul>
        </Disclosure>
      ) : daten.zuKlaeren.length === 0 && daten.zuordnen.length === 0 && daten.zuordnenVerborgen === 0 ? (
        <p className="max-w-prose text-ink-muted">{nichtsWartet(daten.ordner)}</p>
      ) : null}
    </section>
  )
}

/** One fetched mail: when, from whom, its subject, the server's sentence about it, and its attachments. */
function Nachricht({
  mandantId,
  nachricht,
  abhakbar,
  onAbgehakt,
}: {
  mandantId: string
  nachricht: PostfachNachrichtView
  /** Offers „Erledigt“ (in the list of what was not taken over). */
  abhakbar?: boolean
  onAbgehakt?: () => void
}) {
  const erledigt = usePostfachErledigt(mandantId)
  const toast = useToast()
  const betreff = nachricht.betreff ?? '(ohne Betreff)'

  return (
    <li className="grid gap-3 rounded-card border border-line bg-surface px-4 py-3.5">
      <div className="grid min-w-0 gap-0.5">
        <p className="font-semibold [overflow-wrap:anywhere]">{betreff}</p>
        <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {nachricht.absender ?? 'Absender unbekannt'} · eingegangen am {formatDateTime(nachricht.empfangenAm)}
        </p>
      </div>
      {nachricht.hinweis ? <p className="text-[0.9375rem]">{nachricht.hinweis}</p> : null}
      {nachricht.anhaenge.length > 0 ? (
        <ul className="grid gap-2" aria-label={`Anhänge von „${betreff}“`}>
          {nachricht.anhaenge.map((anhang) => (
            <Anhang key={anhang.id} mandantId={mandantId} anhang={anhang} />
          ))}
        </ul>
      ) : null}
      {erledigt.error ? <Notice kind="error">{errorText(erledigt.error)}</Notice> : null}
      {abhakbar && !nachricht.erledigt ? (
        <div className="flex max-sm:[&>button]:flex-1">
          <Button
            size="sm"
            variant="ghost"
            disabled={erledigt.isPending}
            aria-label={`Erledigt: ${betreff}`}
            onClick={() =>
              erledigt.mutate(nachricht.id, {
                onSuccess: () => {
                  toast({ text: `„${betreff}“ ist abgehakt.` })
                  onAbgehakt?.()
                },
              })
            }
          >
            {erledigt.isPending ? 'Wird abgehakt …' : 'Erledigt'}
          </Button>
        </div>
      ) : null}
    </li>
  )
}

/** One attachment: its name and size, the server's sentence, and the ways on – to its Beleg, or „Doch übernehmen“. */
function Anhang({ mandantId, anhang }: { mandantId: string; anhang: PostfachAnhangView }) {
  const uebernehmen = usePostfachUebernehmen(mandantId)
  const toast = useToast()
  const name = anhang.dateiname ?? `Anhang ${anhang.nr}`

  return (
    <li className="grid gap-1.5 rounded-control bg-sunken px-3 py-2.5">
      <p className="flex min-w-0 items-start gap-2">
        <Paperclip aria-hidden="true" className="mt-1 size-4 shrink-0 text-ink-muted" />
        <span className="min-w-0 [overflow-wrap:anywhere]">
          <span className="font-medium">{name}</span> <span className="text-sm whitespace-nowrap text-ink-muted">({formatBytes(anhang.groesse)})</span>
        </span>
      </p>
      <p className="text-sm text-ink-muted">{anhang.text}</p>
      {uebernehmen.error ? <Notice kind="error">{errorText(uebernehmen.error)}</Notice> : null}
      {anhang.belegId || anhang.kannUebernommenWerden ? (
        <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
          {anhang.belegId ? (
            <Link to="/m/$mandantId/belege" params={{ mandantId }} search={{ beleg: anhang.belegId }} aria-label={`Beleg ansehen: ${name}`}>
              Beleg ansehen
            </Link>
          ) : null}
          {anhang.kannUebernommenWerden ? (
            <Button
              size="sm"
              disabled={uebernehmen.isPending}
              aria-busy={uebernehmen.isPending}
              aria-label={`Doch übernehmen: ${name}`}
              onClick={() => uebernehmen.mutate(anhang.id, { onSuccess: (beleg) => toast({ text: uploadSatz({ beleg, duplicate: false }) }) })}
              className="max-sm:w-full"
            >
              {uebernehmen.isPending ? 'Wird übernommen …' : 'Doch übernehmen'}
            </Button>
          ) : null}
        </div>
      ) : null}
    </li>
  )
}
