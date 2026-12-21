import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import type { StoredRecord } from '../api/stammdaten.ts'
import {
  useCreateVermittlungsfall,
  useDeleteVermittlungsfall,
  useGutschriftLoesen,
  useUpdateVermittlungsfall,
  wartetAufRechnung,
  type VermittlungsfallView,
} from '../api/vermittlungsfaelle.ts'
import { Button, TextButton } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Notice } from '../ui/Feedback.tsx'
import { TextAreaField } from '../ui/Field.tsx'
import { formatDate } from '../ui/format.ts'
import { eingabeAusWerten, FallFelder, fallSchema, feldVomServer, werteAus, type FallWerte } from './FallFelder.tsx'
import { RechnungLink } from './RechnungLink.tsx'
import { statusText } from './texte.ts'

export type FallErgebnis = {
  art: 'angelegt' | 'geaendert' | 'geloescht' | 'geloest'
  fall: VermittlungsfallView
  vorher?: VermittlungsfallView
}

/**
 * Entering a case once its order came through, or changing it. A new case can be followed by the next one at once
 * („Speichern und nächster“): installer, rate and day stay, the rest starts empty. A settled case keeps
 * everything but its note; the dialog says why and links to what settles it.
 */
export function FallDialog({
  mandantId,
  fall,
  partner,
  onDone,
  onGutschrift,
  onClose,
}: {
  mandantId: string
  /** null: a new case. */
  fall: VermittlungsfallView | null
  partner: readonly StoredRecord[]
  onDone: (ergebnis: FallErgebnis, weiter: boolean) => void
  /** Opens the choice of the installer's credit note for this case. */
  onGutschrift: (fall: VermittlungsfallView) => void
  onClose: () => void
}) {
  const create = useCreateVermittlungsfall(mandantId)
  const update = useUpdateVermittlungsfall(mandantId)
  const remove = useDeleteVermittlungsfall(mandantId)
  const loesen = useGutschriftLoesen(mandantId)
  const [fehler, setFehler] = useState<{
    text: string
    konflikt: boolean
  } | null>(null)
  const [angelegt, setAngelegt] = useState(0)
  const form = useForm<FallWerte>({
    defaultValues: werteAus(fall),
    resolver: zodResolver(fallSchema),
  })
  const {
    register,
    handleSubmit,
    reset,
    setError,
    setFocus,
    formState: { errors, isSubmitting, isDirty },
  } = form

  const abgerechnet = fall !== null && (fall.status === 'Abgerechnet' || fall.status === 'Bezahlt')
  const imEntwurf = fall?.entwuerfe[0]
  const beschaeftigt = isSubmitting || remove.isPending || loesen.isPending

  function zeigeFehler(error: unknown, standard: string) {
    const felder = error instanceof ApiError ? error.fieldErrors : {}
    const zugeordnet = Object.entries(felder).filter(([name]) => feldVomServer[name])
    zugeordnet.forEach(([name, messages]) => setError(feldVomServer[name]!, { message: messages.join(' ') }))
    if (zugeordnet.length === 0) {
      setFehler({
        text: errorText(error, standard),
        konflikt: error instanceof ApiError && error.status === 409 && error.title === 'Inzwischen geändert',
      })
    }
  }

  const speichern = (weiter: boolean) =>
    handleSubmit(async (werte) => {
      setFehler(null)
      try {
        if (fall) {
          onDone({ art: 'geaendert', fall: await aendern(fall, werte), vorher: fall }, false)
          return
        }
        const neu = await create.mutateAsync(eingabeAusWerten(werte))
        onDone({ art: 'angelegt', fall: neu }, weiter)
        if (weiter) {
          // Ready for the next case: who pays, the usual rate and the day stay.
          setAngelegt((anzahl) => anzahl + 1)
          reset(
            werteAus(null, {
              auftraggeberId: werte.auftraggeberId,
              provisionssatzProzent: werte.provisionssatzProzent,
              auftragsdatum: werte.auftragsdatum,
            }),
          )
          requestAnimationFrame(() => setFocus('bezeichnung'))
        }
      } catch (error) {
        zeigeFehler(error, 'Der Fall konnte nicht gespeichert werden.')
      }
    })

  /**
   * Saves a change. Of a settled case only the note may differ from what is stored. The view does not say whether an
   * amount equal to the calculation was set by hand, so the first try sends none; should the server answer that more
   * than the note changed, the second sends that amount as set.
   */
  async function aendern(vorher: VermittlungsfallView, werte: FallWerte): Promise<VermittlungsfallView> {
    const eingabe = eingabeAusWerten(werte, vorher.version)
    try {
      return await update.mutateAsync({ id: vorher.id, eingabe })
    } catch (error) {
      const nurNotiz = abgerechnet && !vorher.provisionUeberschrieben && vorher.provision !== null
      if (!nurNotiz || !(error instanceof ApiError && error.status === 409 && error.title === 'Schon abgerechnet')) throw error
      return await update.mutateAsync({ id: vorher.id, eingabe: { ...eingabe, provisionBetrag: vorher.provision } })
    }
  }

  function loeschen() {
    if (!fall) return
    setFehler(null)
    remove.mutate(
      { id: fall.id, version: fall.version },
      {
        onSuccess: (geloescht) => onDone({ art: 'geloescht', fall: geloescht }, false),
        onError: (error) => zeigeFehler(error, 'Der Fall konnte nicht gelöscht werden.'),
      },
    )
  }

  function gutschriftLoesen() {
    if (!fall) return
    setFehler(null)
    loesen.mutate(
      { id: fall.id, version: fall.version },
      {
        onSuccess: (offen) => onDone({ art: 'geloest', fall: offen, vorher: fall }, false),
        onError: (error) => zeigeFehler(error, 'Die Gutschrift konnte nicht gelöst werden.'),
      },
    )
  }

  return (
    <Dialog
      title={fall ? fall.bezeichnung : 'Neuer Vermittlungsfall'}
      description={
        fall?.status === 'Beraten'
          ? 'Noch ohne Angaben zum Auftrag. Mit Auftraggeber und Provision gespeichert, gilt der Fall als „Auftrag erteilt“.'
          : fall
            ? `${statusText[fall.status]}${fall.auftraggeberName ? ` · ${fall.auftraggeberName}` : ''}`
            : angelegt > 0
              ? `${angelegt === 1 ? 'Ein Fall' : `${angelegt} Fälle`} gespeichert. Weiter mit dem nächsten.`
              : 'Ein Auftrag, den ein Endkunde nach der Beratung beim Anlagenbauer erteilt hat, und die Provision dafür.'
      }
      size="lg"
      onClose={onClose}
    >
      <form onSubmit={(event) => void speichern(false)(event)} noValidate className="grid gap-4">
        {fall?.gutschrift?.storniert ? (
          <Notice kind="warning">
            Die Gutschrift {fall.gutschrift.belegnummer} des Auftraggebers wurde storniert und rechnet diesen Fall nicht mehr ab: Er ist wieder offen und wartet
            auf eine Rechnung oder eine neue Gutschrift.
          </Notice>
        ) : null}
        {abgerechnet && fall ? <Abgerechnet mandantId={mandantId} fall={fall} busy={beschaeftigt} onLoesen={gutschriftLoesen} /> : null}

        <FallFelder form={form} mandantId={mandantId} partner={partner} gesperrt={abgerechnet} autoFocus={!abgerechnet} />
        <TextAreaField label="Notiz" rows={2} autoFocus={abgerechnet} error={errors.notiz?.message} {...register('notiz')} />

        {imEntwurf && fall ? (
          <Notice>
            Dieser Fall steht im{' '}
            <RechnungLink mandantId={mandantId} rechnungId={imEntwurf.id}>
              Rechnungsentwurf
            </RechnungLink>
            . Bis die Rechnung ausgestellt ist, lässt er sich noch ändern; die Provision übernimmt der Entwurf.
          </Notice>
        ) : null}

        {fall && wartetAufRechnung(fall) ? (
          <p className="text-sm text-ink-muted">
            Schickt der Anlagenbauer selbst eine Gutschrift über die Provision, statt auf eine Rechnung zu warten:{' '}
            <TextButton onClick={() => onGutschrift(fall)} disabled={beschaeftigt || isDirty}>
              Mit Gutschrift des Auftraggebers abgerechnet …
            </TextButton>
            {isDirty ? ' (zuerst speichern)' : null}
          </p>
        ) : null}

        {fehler ? (
          <Notice kind="error">
            {fehler.text}
            {fehler.konflikt ? (
              <>
                {' '}
                <TextButton onClick={onClose}>Schließen und neu laden</TextButton>
              </>
            ) : null}
          </Notice>
        ) : null}

        <DialogActions className="mt-1 items-center sm:justify-between">
          {fall && !abgerechnet ? (
            <TextButton className="max-sm:order-last max-sm:w-full max-sm:py-2 max-sm:text-center" onClick={loeschen} disabled={beschaeftigt}>
              Fall löschen
            </TextButton>
          ) : (
            <span />
          )}
          <div className="flex flex-wrap justify-end gap-2 max-sm:w-full max-sm:[&>button]:flex-1">
            <Button onClick={onClose} disabled={beschaeftigt}>
              {fall ? 'Abbrechen' : angelegt > 0 ? 'Fertig' : 'Abbrechen'}
            </Button>
            {fall ? null : (
              <Button onClick={() => void speichern(true)()} disabled={beschaeftigt}>
                Speichern und nächster
              </Button>
            )}
            <Button type="submit" variant="primary" disabled={beschaeftigt || (fall !== null && !isDirty)}>
              {isSubmitting ? 'Wird gespeichert …' : 'Speichern'}
            </Button>
          </div>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/** What settles the case, and what can still be done: only the note changes; a credit note can be taken off again. */
function Abgerechnet({ mandantId, fall, busy, onLoesen }: { mandantId: string; fall: VermittlungsfallView; busy: boolean; onLoesen: () => void }) {
  if (fall.rechnung) {
    return (
      <Notice>
        Abgerechnet mit{' '}
        <RechnungLink mandantId={mandantId} rechnungId={fall.rechnung.id}>
          Rechnung {fall.rechnung.nummer}
        </RechnungLink>
        {fall.rechnung.rechnungsdatum ? ` vom ${formatDate(fall.rechnung.rechnungsdatum)}` : ''}
        {fall.status === 'Bezahlt' ? ', bezahlt' : ''}. Deshalb lässt sich nur noch die Notiz ändern. Ist die Rechnung falsch, wird sie dort storniert; dann ist
        der Fall wieder offen.
      </Notice>
    )
  }

  if (fall.gutschrift) {
    return (
      <Notice>
        Abgerechnet mit der Gutschrift {fall.gutschrift.belegnummer} des Auftraggebers vom {formatDate(fall.gutschrift.belegdatum)}
        {fall.gutschrift.zahlungsdatum ? `, bezahlt am ${formatDate(fall.gutschrift.zahlungsdatum)}` : ', noch nicht bezahlt'}. Deshalb lässt sich nur noch die
        Notiz ändern. War es die falsche Gutschrift:{' '}
        <TextButton onClick={onLoesen} disabled={busy}>
          Gutschrift lösen
        </TextButton>
      </Notice>
    )
  }

  return null
}
