import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../api/client.ts'
import { errorText } from '../api/queries.ts'
import {
  offeneRechnungenQuery,
  rechnungenKeys,
  useStorno,
  useZahlung,
  useZahlungserinnerung,
  type RechnungView,
  type RechnungZahlungsweg,
  type StornoErgebnis,
} from '../api/rechnungen.ts'
import { Button } from '../ui/Button.tsx'
import { Dialog, DialogActions } from '../ui/Dialog.tsx'
import { Loading, Notice } from '../ui/Feedback.tsx'
import { CheckField, DateField, TextAreaField } from '../ui/Field.tsx'
import { formatCount, formatDate, formatEuro } from '../ui/format.ts'
import { Segmented } from '../ui/Segmented.tsx'
import { betragText } from './Pruefung.tsx'
import { heute } from './texte.ts'

/**
 * The server's sentence for a field, else its message: shown where the action is. Someone changed the
 * invoice meanwhile (409): the page reloads it, so that trying again works with what is there now.
 */
function useSatz() {
  const queryClient = useQueryClient()
  return (error: unknown, feld: string, mandantId: string): { feld?: string; allgemein?: string } => {
    if (error instanceof ApiError && error.fieldErrors[feld]) return { feld: error.fieldErrors[feld].join(' ') }
    if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) return { allgemein: Object.values(error.fieldErrors).flat().join(' ') }
    if (error instanceof ApiError && error.status === 409 && error.title === 'Inzwischen geändert') {
      void queryClient.invalidateQueries({ queryKey: rechnungenKeys.all(mandantId) })
      return {
        allgemein: 'Diese Rechnung wurde inzwischen an anderer Stelle geändert. Der neue Stand ist jetzt geladen; bitte noch einmal prüfen und bestätigen.',
      }
    }
    return { allgemein: errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.') }
  }
}

/**
 * Confirming that the money came in – for a Stornorechnung: that it went back to the customer. The
 * day goes into the Buchung, so that the books count it on the day it flowed.
 */
export function ZahlungDialog({
  mandantId,
  rechnung,
  onClose,
  onBestaetigt,
}: {
  mandantId: string
  rechnung: RechnungView
  onClose: () => void
  onBestaetigt: (rechnung: RechnungView) => void
}) {
  const zahlung = useZahlung(mandantId)
  const satz = useSatz()
  const storno = rechnung.art === 'Stornorechnung'
  const [bezahltAm, setBezahltAm] = useState(heute())
  const [weg, setWeg] = useState<RechnungZahlungsweg>('Bank')
  const [fehler, setFehler] = useState<{
    feld?: string
    allgemein?: string
  } | null>(null)

  function senden(event: FormEvent) {
    event.preventDefault()
    setFehler(null)
    zahlung.mutate(
      {
        id: rechnung.id,
        eingabe: { bezahltAm, zahlungsweg: weg, version: rechnung.version },
      },
      {
        onSuccess: onBestaetigt,
        onError: (error) => setFehler(satz(error, 'bezahltAm', mandantId)),
      },
    )
  }

  return (
    <Dialog
      title={storno ? 'Zurückgezahlt am …' : 'Bezahlt am …'}
      description={
        storno
          ? `Wann ${betragText({ ...rechnung, summeBrutto: Math.abs(rechnung.summeBrutto ?? rechnung.summeNetto) })} an ${rechnung.empfaenger.name ?? 'den Kunden'} zurückgegangen sind.`
          : `Wann ${betragText(rechnung)} von ${rechnung.empfaenger.name ?? 'dem Kunden'} eingegangen sind. Teilzahlungen gibt es nicht: Bestätigt wird der volle Betrag.`
      }
      onClose={onClose}
    >
      <form onSubmit={senden} noValidate className="grid gap-5">
        <DateField
          label={storno ? 'Zurückgezahlt am' : 'Bezahlt am'}
          value={bezahltAm}
          max={heute()}
          onChange={(event) => setBezahltAm(event.target.value)}
          error={fehler?.feld}
          hint="Der Tag laut Kontoauszug; er bestimmt, in welchem Jahr und Zeitraum die Zahlung zählt."
          autoFocus
        />
        <Segmented<RechnungZahlungsweg>
          label="Zahlungsweg"
          value={weg}
          onValueChange={setWeg}
          options={[
            { value: 'Bank', label: 'Bank' },
            { value: 'Bar', label: 'Bar' },
          ]}
          hint={weg === 'Bank' ? 'Überweisung, auch auf ein privates Konto.' : 'In bar übergeben.'}
        />
        {fehler?.allgemein ? <Notice kind="error">{fehler.allgemein}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="primary" disabled={zahlung.isPending || !bezahltAm}>
            {zahlung.isPending ? 'Wird gespeichert …' : 'Bestätigen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/**
 * Cancelling with a Stornorechnung, or correcting: the same and a new draft at once. Each explained
 * in one sentence; for a paid invoice what happens with the money.
 */
export function StornoDialog({
  mandantId,
  rechnung,
  korrektur,
  onClose,
  onErledigt,
}: {
  mandantId: string
  rechnung: RechnungView
  korrektur: boolean
  onClose: () => void
  onErledigt: (ergebnis: StornoErgebnis) => void
}) {
  const storno = useStorno(mandantId)
  const satz = useSatz()
  const [datum, setDatum] = useState(heute())
  const [text, setText] = useState('')
  const [fehler, setFehler] = useState<{
    feld?: string
    allgemein?: string
  } | null>(null)
  const bezahlt = rechnung.status === 'Bezahlt'

  function senden(event: FormEvent) {
    event.preventDefault()
    setFehler(null)
    storno.mutate(
      {
        id: rechnung.id,
        eingabe: {
          datum,
          text: text.trim() || null,
          korrektur,
          version: rechnung.version,
        },
      },
      {
        onSuccess: onErledigt,
        onError: (error) => setFehler(satz(error, 'datum', mandantId)),
      },
    )
  }

  return (
    <Dialog
      wide
      title={korrektur ? `Rechnung ${rechnung.nummer} korrigieren` : `Rechnung ${rechnung.nummer} stornieren`}
      description={
        korrektur
          ? 'Korrigieren storniert die Rechnung und legt gleich einen neuen Entwurf mit ihren Angaben an; den ändern und neu ausstellen. Er bekommt eine neue Nummer.'
          : 'Stornieren hebt die Rechnung mit einer Stornorechnung auf: eigene Nummer, dieselben Beträge mit Minus. Die Rechnung bleibt sichtbar und heißt „storniert“.'
      }
      onClose={onClose}
    >
      <form onSubmit={senden} noValidate className="grid gap-5">
        <ul className="grid list-disc gap-1.5 pl-5">
          <li>Die Stornorechnung wird gebucht und als PDF abgelegt; sie geht wie die Rechnung an den Kunden.</li>
          {rechnung.positionen.some((position) => position.vermittlungsfallId) ? <li>Die Vermittlungsfälle der Rechnung sind danach wieder offen.</li> : null}
          {korrektur ? (
            <li>Der neue Entwurf öffnet sich gleich danach.</li>
          ) : (
            <li>Ändern lässt sich danach nichts mehr; für eine richtige Rechnung „Korrigieren“ wählen.</li>
          )}
        </ul>
        {bezahlt ? (
          <Notice kind="warning">
            Diese Rechnung ist bezahlt ({rechnung.bezahltAm ? `am ${formatDate(rechnung.bezahltAm)}` : 'bestätigt'}
            ).{' '}
            {korrektur
              ? 'Die Zahlung bleibt bei der stornierten Rechnung stehen. Gilt das Geld für die neue Rechnung, dort nach dem Ausstellen „bezahlt am“ bestätigen und bei der Stornorechnung die Rückzahlung mit demselben Tag; geht es zurück, nur bei der Stornorechnung.'
              : 'Die Rückzahlung an den Kunden ist ein eigener Schritt: Wenn das Geld zurückgegangen ist, bei der Stornorechnung „bezahlt am“ bestätigen.'}
          </Notice>
        ) : null}
        <DateField
          label="Datum der Stornorechnung"
          value={datum}
          max={heute()}
          min={rechnung.rechnungsdatum ?? undefined}
          onChange={(event) => setDatum(event.target.value)}
          error={fehler?.feld}
          hint="Vorgabe heute; nicht vor der Rechnung. Die Nummer kommt aus dem Jahr dieses Datums."
        />
        <TextAreaField
          label="Grund"
          rows={2}
          value={text}
          onChange={(event) => setText(event.target.value)}
          hint="Optional; steht auf der Stornorechnung, etwa „Falscher Leistungszeitraum“."
        />
        {fehler?.allgemein ? <Notice kind="error">{fehler.allgemein}</Notice> : null}
        <DialogActions>
          <Button onClick={onClose}>Abbrechen</Button>
          <Button type="submit" variant="danger" disabled={storno.isPending || !datum}>
            {storno.isPending ? 'Wird ausgestellt …' : korrektur ? 'Stornieren und neuen Entwurf anlegen' : 'Stornorechnung ausstellen'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}

/**
 * A calm reminder for the open invoices of one customer, as a PDF to send oneself. Overdue invoices
 * are chosen at first (or this one, when none is overdue). The day is noted on every invoice in it.
 */
export function ErinnerungDialog({
  mandantId,
  rechnung,
  onClose,
  onErstellt,
}: {
  mandantId: string
  rechnung: RechnungView
  onClose: () => void
  onErstellt: (datei: string) => void
}) {
  const offen = useQuery(offeneRechnungenQuery(mandantId))
  const erinnerung = useZahlungserinnerung(mandantId)
  const kundeId = rechnung.empfaenger.geschaeftspartnerId
  const desKunden = (offen.data?.rechnungen ?? []).filter((eintrag) => eintrag.empfaenger.geschaeftspartnerId === kundeId)
  const [gewaehlt, setGewaehlt] = useState<ReadonlySet<string> | null>(null)
  const vorgabe = new Set(desKunden.filter((eintrag) => (eintrag.ueberfaelligTage ?? 0) > 0).map((eintrag) => eintrag.id))
  if (vorgabe.size === 0) vorgabe.add(rechnung.id)
  const auswahl = gewaehlt ?? vorgabe
  const [fehler, setFehler] = useState<string | null>(null)

  function umschalten(id: string) {
    const neu = new Set(auswahl)
    if (neu.has(id)) neu.delete(id)
    else neu.add(id)
    setGewaehlt(neu)
  }

  function erstellen() {
    if (!kundeId) return
    setFehler(null)
    erinnerung.mutate(
      {
        geschaeftspartnerId: kundeId,
        rechnungIds: desKunden.filter((eintrag) => auswahl.has(eintrag.id)).map((eintrag) => eintrag.id),
      },
      {
        onSuccess: onErstellt,
        onError: (error) => setFehler(errorText(error, 'Die Zahlungserinnerung konnte nicht erstellt werden.')),
      },
    )
  }

  return (
    <Dialog
      wide
      title="Zahlungserinnerung"
      description={`Ein freundliches PDF an ${rechnung.empfaenger.name ?? 'den Kunden'} mit den gewählten offenen Rechnungen und dem Konto. Ohne Mahngebühren; verschickt wird es selbst.`}
      onClose={onClose}
    >
      {offen.isPending ? (
        <Loading />
      ) : offen.isError ? (
        <Notice kind="error">{errorText(offen.error)}</Notice>
      ) : (
        <fieldset className="grid gap-4">
          <legend className="mb-2 text-[0.9375rem] font-semibold">Offene Rechnungen dieses Kunden</legend>
          {desKunden.map((eintrag) => (
            <CheckField
              key={eintrag.id}
              checked={auswahl.has(eintrag.id)}
              onChange={() => umschalten(eintrag.id)}
              label={
                <span>
                  <span className="font-semibold">{eintrag.nummer}</span> vom {eintrag.rechnungsdatum ? formatDate(eintrag.rechnungsdatum) : '–'} über{' '}
                  {formatEuro(eintrag.summeBrutto ?? eintrag.summeNetto)}
                </span>
              }
              hint={[
                (eintrag.ueberfaelligTage ?? 0) > 0
                  ? `überfällig seit ${formatCount(eintrag.ueberfaelligTage ?? 0, 'Tag', 'Tagen')}`
                  : eintrag.faelligAm
                    ? `fällig am ${formatDate(eintrag.faelligAm)}`
                    : null,
                eintrag.letzteErinnerungAm ? `zuletzt erinnert am ${formatDate(eintrag.letzteErinnerungAm)}` : 'noch nicht erinnert',
              ]
                .filter(Boolean)
                .join(' · ')}
            />
          ))}
        </fieldset>
      )}
      {fehler ? (
        <Notice kind="error" className="mt-4">
          {fehler}
        </Notice>
      ) : null}
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button variant="primary" onClick={erstellen} disabled={erinnerung.isPending || auswahl.size === 0 || !kundeId}>
          {erinnerung.isPending ? 'Wird erstellt …' : 'PDF erstellen und herunterladen'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
