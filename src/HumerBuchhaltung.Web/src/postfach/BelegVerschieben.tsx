import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowRightLeft } from 'lucide-react'
import { useState } from 'react'
import { belegeKeys, type Beleg } from '../api/belege.ts'
import { belegErkennungQuery, belegerkennungKeys } from '../api/belegerkennung.ts'
import { ApiError } from '../api/client.ts'
import type { Mandant } from '../api/mandanten.ts'
import { usePostfachBelegVerschieben, usePostfachHinweisErledigt, type PostfachVerschoben } from '../api/postfach.ts'
import { errorText, ownMandantenQuery } from '../api/queries.ts'
import { loeschbar } from '../belege/BelegLoeschen.tsx'
import { belegName } from '../belege/belegTexte.ts'
import { Button } from '../ui/Button.tsx'
import { ChoiceCards } from '../ui/ChoiceCards.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'

/** Where a Beleg went: the Mandant it lies in now, and its new identity there. */
export interface Verschiebung {
  beleg: Beleg
  ziel: Mandant
  verschoben: PostfachVerschoben
}

/**
 * „Zu anderem Mandanten verschieben …“ for a Beleg that came by e-mail and landed in the wrong Mandant (the mail lay in the
 * wrong folder). Offered only where the person has another Mandant and the Beleg could still be deleted for good – the
 * server decides anyway and says why it refuses. When the recognition made a Vorschlag of it, the person is asked first
 * whether it is rejected along, as when deleting.
 */
export function BelegVerschieben({
  mandantId,
  beleg,
  disabled,
  className,
  onVerschoben,
}: {
  mandantId: string
  beleg: Beleg
  disabled?: boolean
  className?: string
  onVerschoben: (verschiebung: Verschiebung) => void
}) {
  const [fragen, setFragen] = useState(false)
  const { ziele, mitVorschlag, moeglich } = useVerschiebbar(mandantId, beleg)
  // An open question stays while the Beleg is loaded anew (after the server named a Vorschlag, say).
  if (!fragen && !moeglich) return null

  return (
    <>
      <Button variant="ghost" className={className} disabled={disabled} onClick={() => setFragen(true)}>
        <ArrowRightLeft aria-hidden="true" className="size-4" />
        Zu anderem Mandanten verschieben …
      </Button>
      {fragen ? (
        <VerschiebenDialog
          mandantId={mandantId}
          beleg={beleg}
          ziele={ziele}
          mitVorschlag={mitVorschlag}
          onClose={() => setFragen(false)}
          onVerschoben={(verschiebung) => {
            setFragen(false)
            onVerschoben(verschiebung)
          }}
        />
      ) : null}
    </>
  )
}

/**
 * Where a Beleg from the mailbox could go, and whether it can go at all: it came by e-mail, the person has another
 * Mandant, and it could still be deleted for good. `mitVorschlag`: the recognition made a Vorschlag of it, rejected along.
 */
function useVerschiebbar(mandantId: string, beleg: Beleg) {
  const eigene = useQuery(ownMandantenQuery)
  const erkennung = useQuery({ ...belegErkennungQuery(mandantId, beleg.id), enabled: beleg.herkunft === 'Email' && beleg.zustand === 'Zugeordnet' })
  const mitVorschlag = beleg.zustand === 'Zugeordnet' && erkennung.data?.vorschlagOffen === true
  const ziele = (eigene.data ?? []).filter((mandant) => mandant.id !== mandantId)
  return { ziele, mitVorschlag, moeglich: beleg.herkunft === 'Email' && ziele.length > 0 && loeschbar(beleg, mitVorschlag) }
}

/**
 * The server's hint that a Beleg from the mailbox may belong to another Mandant (it lay in the folder of this one, but the
 * language model read another firm in it): „Verschieben …“ – with that Mandant chosen when the hint names one of the
 * person's – and „Passt hier“, which settles the hint. „Verschieben …“ is offered only where moving can work at all.
 */
export function BelegHinweis({
  mandantId,
  beleg,
  disabled,
  onVerschoben,
}: {
  mandantId: string
  beleg: Beleg
  disabled?: boolean
  onVerschoben: (verschiebung: Verschiebung) => void
}) {
  const [fragen, setFragen] = useState(false)
  const { ziele, mitVorschlag, moeglich } = useVerschiebbar(mandantId, beleg)
  const erledigt = usePostfachHinweisErledigt(mandantId)
  const hinweis = beleg.postfach?.hinweis
  if (!hinweis && !fragen) return null

  return (
    <div className="grid gap-2">
      {hinweis ? <Notice>{hinweis}</Notice> : null}
      {erledigt.error ? <Notice kind="error">{errorText(erledigt.error)}</Notice> : null}
      <div className="grid gap-2 sm:flex sm:flex-wrap">
        {moeglich || fragen ? (
          <Button size="sm" disabled={disabled || erledigt.isPending} className="max-sm:w-full" onClick={() => setFragen(true)}>
            <ArrowRightLeft aria-hidden="true" className="size-4" />
            Verschieben …
          </Button>
        ) : null}
        <Button
          size="sm"
          variant="ghost"
          disabled={disabled || erledigt.isPending}
          aria-busy={erledigt.isPending}
          className="max-sm:w-full"
          onClick={() => erledigt.mutate(beleg.id)}
        >
          {erledigt.isPending ? 'Wird gespeichert …' : 'Passt hier'}
        </Button>
      </div>
      {fragen ? (
        <VerschiebenDialog
          mandantId={mandantId}
          beleg={beleg}
          ziele={ziele}
          vorgewaehlt={beleg.postfach?.hinweisMandantId ?? null}
          mitVorschlag={mitVorschlag}
          onClose={() => setFragen(false)}
          onVerschoben={(verschiebung) => {
            setFragen(false)
            onVerschoben(verschiebung)
          }}
        />
      ) : null}
    </div>
  )
}

/** The server's answer that a Vorschlag of the recognition goes with the Beleg and is rejected only on request. */
function istVorschlagAntwort(error: unknown): boolean {
  return error instanceof ApiError && error.status === 409 && error.extensions.vorschlag === true
}

function VerschiebenDialog({
  mandantId,
  beleg,
  ziele,
  vorgewaehlt,
  mitVorschlag: mitVorschlagBekannt,
  onClose,
  onVerschoben,
}: {
  mandantId: string
  beleg: Beleg
  ziele: Mandant[]
  /** The Mandant to choose first (the one a hint names), when it is one of `ziele`. */
  vorgewaehlt?: string | null
  mitVorschlag: boolean
  onClose: () => void
  onVerschoben: (verschiebung: Verschiebung) => void
}) {
  const client = useQueryClient()
  const verschieben = usePostfachBelegVerschieben(mandantId)
  const [zielId, setZielId] = useState(() =>
    ziele.some((mandant) => mandant.id === vorgewaehlt) ? (vorgewaehlt ?? '') : ziele.length === 1 ? (ziele[0]?.id ?? '') : '',
  )
  const [ohneZiel, setOhneZiel] = useState(false)
  // As when deleting: the server says when a Vorschlag of the recognition came meanwhile; the dialog then says so, and the
  // next confirmation takes it along.
  const [vorschlagGemeldet, setVorschlagGemeldet] = useState(false)
  const mitVorschlag = mitVorschlagBekannt || vorschlagGemeldet
  const fehler = istVorschlagAntwort(verschieben.error) ? null : verschieben.error
  const ziel = ziele.find((mandant) => mandant.id === zielId)

  async function bestaetigen() {
    if (!ziel) {
      setOhneZiel(true)
      return
    }
    let verschoben: PostfachVerschoben
    try {
      verschoben = await verschieben.mutateAsync({ belegId: beleg.id, zielMandantId: ziel.id, version: beleg.version, mitVorschlag })
    } catch (error) {
      if (istVorschlagAntwort(error)) {
        setVorschlagGemeldet(true)
        void client.invalidateQueries({ queryKey: belegerkennungKeys.ergebnis(mandantId, beleg.id) })
      }
      // Anything else is shown in the dialog, in words.
      return
    }
    onVerschoben({ beleg, ziel, verschoben })
  }

  // The lists learn of the Vorschlag when the dialog closes, so that the open dialog does not lose its Beleg meanwhile.
  function abbrechen() {
    if (vorschlagGemeldet) void client.invalidateQueries({ queryKey: belegeKeys.all(mandantId) })
    onClose()
  }

  return (
    <Dialog title="Zu anderem Mandanten verschieben" description={`„${belegName(beleg)}“ kam per E-Mail und gehört zu einem anderen Mandanten.`} onClose={abbrechen}>
      <div className="grid gap-4">
        <ChoiceCards
          legend="Wohin?"
          value={zielId}
          disabled={verschieben.isPending}
          error={ohneZiel && !ziel ? 'Bitte den Mandanten wählen, zu dem der Beleg gehört.' : undefined}
          onChange={(id) => {
            setZielId(id)
            setOhneZiel(false)
          }}
          options={ziele.map((mandant) => ({ value: mandant.id, title: mandant.name, description: mandant.type }))}
        />
        <p>
          Der Beleg wird bei {ziel ? ziel.name : 'diesem Mandanten'} abgelegt und hier entfernt. Die Erkennung läuft dort nicht von selbst neu.
        </p>
        {vorschlagGemeldet && !mitVorschlagBekannt ? (
          <Notice>Inzwischen liegt aus diesem Beleg ein Vorschlag der Belegerkennung im Eingang. „Verschieben“ lehnt ihn hier mit ab.</Notice>
        ) : mitVorschlag ? (
          <p>Der Vorschlag im Eingang, den die Belegerkennung aus diesem Beleg gemacht hat, wird dabei abgelehnt.</p>
        ) : null}
        {fehler ? <Notice kind="error">{errorText(fehler)}</Notice> : null}
      </div>
      <DialogActions>
        <Button onClick={abbrechen}>Abbrechen</Button>
        <Button variant="primary" disabled={verschieben.isPending} aria-busy={verschieben.isPending} onClick={() => void bestaetigen()}>
          <ArrowRightLeft aria-hidden="true" className="size-4" />
          {verschieben.isPending ? 'Wird verschoben …' : 'Verschieben'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
