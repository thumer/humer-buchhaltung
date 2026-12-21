import { useNavigate } from '@tanstack/react-router'
import { ExternalLink, Paperclip } from 'lucide-react'
import { useState } from 'react'
import { usePostfachZuordnen, usePostfachZuordnungVerwerfen, zuordnungDateiUrl, type PostfachZuordnungView } from '../api/postfach.ts'
import { errorText } from '../api/queries.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { formatBytes, formatDateTime } from '../ui/format.ts'
import { useToast } from '../ui/Toast.tsx'

/**
 * The list „Zuordnen“: attachments from a shared folder whose Mandant the language model could not name for certain. The
 * server sends it only to a person who works in every Mandant of that folder. Each gets a Mandant chosen – then it is a
 * Beleg there – or „Kein Beleg“, and is not stored at all.
 */
export function Zuordnen({ mandantId, eintraege, onErledigt }: { mandantId: string; eintraege: PostfachZuordnungView[]; onErledigt: () => void }) {
  return (
    <div className="grid gap-3">
      <h3 className="text-lg">
        Zuordnen <span className="text-ink-muted tabular-nums">({eintraege.length})</span>
      </h3>
      <p className="max-w-prose text-ink-muted">
        Diese Anhänge kamen über den gemeinsamen Ordner. Bitte wählen, zu welcher Firma sie gehören, oder „Kein Beleg“.
      </p>
      <ul className="grid gap-3" aria-label="Anhänge, die auf eine Zuordnung warten">
        {eintraege.map((eintrag) => (
          <Eintrag key={eintrag.id} mandantId={mandantId} eintrag={eintrag} onErledigt={onErledigt} />
        ))}
      </ul>
    </div>
  )
}

function Eintrag({ mandantId, eintrag, onErledigt }: { mandantId: string; eintrag: PostfachZuordnungView; onErledigt: () => void }) {
  const zuordnen = usePostfachZuordnen(mandantId)
  const [verwerfen, setVerwerfen] = useState(false)
  const toast = useToast()
  const navigate = useNavigate()
  const name = eintrag.dateiname ?? 'Anhang ohne Namen'
  const betreff = eintrag.betreff ?? '(ohne Betreff)'
  // The Mandant the language model leans to comes first; the others keep the server's order.
  const mandanten = [
    ...eintrag.mandanten.filter((mandant) => mandant.mandantId === eintrag.vorschlagMandantId),
    ...eintrag.mandanten.filter((mandant) => mandant.mandantId !== eintrag.vorschlagMandantId),
  ]
  const ziel = zuordnen.isPending ? zuordnen.variables.zielMandantId : null

  return (
    <li className="grid gap-3 rounded-card border border-line bg-surface px-4 py-3.5">
      <div className="grid min-w-0 gap-0.5">
        <p className="flex min-w-0 items-start gap-2">
          <Paperclip aria-hidden="true" className="mt-1 size-4 shrink-0 text-ink-muted" />
          <span className="min-w-0 [overflow-wrap:anywhere]">
            <span className="font-semibold">{name}</span> <span className="text-sm whitespace-nowrap text-ink-muted">({formatBytes(eintrag.groesse)})</span>
          </span>
        </p>
        <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {betreff} · {eintrag.absender ?? 'Absender unbekannt'} · eingegangen am {formatDateTime(eintrag.empfangenAm)}
        </p>
      </div>
      <p className="text-[0.9375rem] [overflow-wrap:anywhere]">{eintrag.text}</p>
      <p>
        <a href={zuordnungDateiUrl(mandantId, eintrag.id)} target="_blank" rel="noopener" className="inline-flex items-center gap-1.5" aria-label={`Ansehen: ${name}`}>
          <ExternalLink aria-hidden="true" className="size-4" />
          Ansehen
        </a>
      </p>
      {zuordnen.error ? <Notice kind="error">{errorText(zuordnen.error, 'Das Zuordnen hat nicht geklappt. Bitte noch einmal versuchen.')}</Notice> : null}
      <div className="grid gap-2 sm:flex sm:flex-wrap">
        {mandanten.map((mandant) => {
          const vorschlag = mandant.mandantId === eintrag.vorschlagMandantId
          return (
            <Button
              key={mandant.mandantId}
              size="sm"
              disabled={zuordnen.isPending}
              aria-busy={ziel === mandant.mandantId}
              aria-label={`${name} zu ${mandant.name}${vorschlag ? ' (Vorschlag)' : ''}`}
              className="max-sm:w-full [overflow-wrap:anywhere]"
              onClick={() =>
                zuordnen.mutate(
                  { zuordnungId: eintrag.id, zielMandantId: mandant.mandantId },
                  {
                    onSuccess: (zugeordnet) => {
                      const dort = eintrag.mandanten.find((entry) => entry.mandantId === zugeordnet.mandantId)?.name ?? mandant.name
                      toast({
                        text: `„${name}“ liegt jetzt als Beleg bei ${dort}.`,
                        action: {
                          label: 'Ansehen',
                          onSelect: () =>
                            void navigate({ to: '/m/$mandantId/belege', params: { mandantId: zugeordnet.mandantId }, search: { beleg: zugeordnet.belegId } }),
                        },
                      })
                      onErledigt()
                    },
                  },
                )
              }
            >
              {ziel === mandant.mandantId ? 'Wird zugeordnet …' : `Zu ${mandant.name}`}
              {vorschlag && ziel !== mandant.mandantId ? <span className="font-normal text-ink-muted">· Vorschlag</span> : null}
            </Button>
          )
        })}
        <Button size="sm" variant="ghost" disabled={zuordnen.isPending} aria-label={`Kein Beleg: ${name}`} className="max-sm:w-full" onClick={() => setVerwerfen(true)}>
          Kein Beleg
        </Button>
      </div>
      {verwerfen ? (
        <VerwerfenDialog
          mandantId={mandantId}
          eintrag={eintrag}
          name={name}
          onClose={() => setVerwerfen(false)}
          onDone={() => {
            toast({ text: `„${name}“ ist kein Beleg und wurde nicht gespeichert.` })
            onErledigt()
          }}
        />
      ) : null}
    </li>
  )
}

function VerwerfenDialog({
  mandantId,
  eintrag,
  name,
  onClose,
  onDone,
}: {
  mandantId: string
  eintrag: PostfachZuordnungView
  name: string
  onClose: () => void
  onDone: () => void
}) {
  const verwerfen = usePostfachZuordnungVerwerfen(mandantId)

  return (
    <Dialog title={`„${name}“ ist kein Beleg?`} onClose={onClose}>
      <div className="grid gap-3">
        <p>Der Anhang wird nicht gespeichert und verschwindet aus dieser Liste.</p>
        {verwerfen.error ? <Notice kind="error">{errorText(verwerfen.error)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="danger" disabled={verwerfen.isPending} aria-busy={verwerfen.isPending} onClick={() => verwerfen.mutate(eintrag.id, { onSuccess: onDone })}>
          {verwerfen.isPending ? 'Wird verworfen …' : 'Kein Beleg'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
