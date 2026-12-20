import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useId, useMemo, useRef, useState } from 'react'
import { useLinkBeleg, type Beleg } from '../../../api/belege.ts'
import { buchungenJahrQuery, buchungenKeys, type BuchungView } from '../../../api/buchungen.ts'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegAnzeige } from '../../../belege/BelegAnzeige.tsx'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Badge, Loading, Notice } from '../../../ui/Feedback.tsx'
import { TextField } from '../../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { Segmented } from '../../../ui/Segmented.tsx'
import { useMediaQuery } from '../../../ui/useMediaQuery.ts'
import { zuBuchung } from '../../buchung/echteDaten.ts'
import { summeBuchung } from '../../calc.ts'
import { ordnen, passtZurSuche, type Kandidat } from './zuordnung.ts'

/** The most Buchungen listed at once, beside the Beleg on a desktop (the list scrolls) and below it on a phone; the search finds the others. */
const hoechstensBreit = 50
const hoechstensSchmal = 10

/**
 * For a Beleg whose Buchung is there already – from the bank, say, or booked before the invoice came:
 * lays the Beleg to that Buchung instead of booking it a second time. Lists the Buchungen of the year
 * chosen above and of the year before with date, partner, Belegnummer, amount and whether they have a
 * Beleg already. When the Belegerkennung read the Beleg, Buchungen with the same amount or the same
 * Belegnummer come first and say so; then those still without a Beleg, the newest first. A search
 * narrows the list by partner, number or amount. The Beleg stays in view beside the list to compare.
 */
export function ZuordnenDialog({
  beleg,
  jahr,
  onClose,
  onZugeordnet,
}: {
  beleg: Beleg
  jahr: number
  onClose: () => void
  onZugeordnet: (buchung: BuchungView) => void
}) {
  const mandantId = useMandantId()
  const queryClient = useQueryClient()
  const erkannt = beleg.erkannt
  const erkanntJahr = erkannt?.belegdatum ? Number(erkannt.belegdatum.slice(0, 4)) : undefined
  const [imJahr, setImJahr] = useState(erkanntJahr === jahr - 1 ? jahr - 1 : jahr)
  const buchungen = useQuery(buchungenJahrQuery(mandantId, imJahr))
  const link = useLinkBeleg(mandantId)
  const [suche, setSuche] = useState('')
  const [gewaehlt, setGewaehlt] = useState('')
  const [fehler, setFehler] = useState<string | null>(null)
  const listeId = useId()
  const hoechstens = useMediaQuery('(min-width: 64rem)') ? hoechstensBreit : hoechstensSchmal

  // The search takes the focus when it appears, not the first button of the dialog: the dialog's own focus
  // handling runs afterwards and leaves a focus that is inside already.
  const sucheFokussiert = useRef(false)
  function sucheFeld(element: HTMLInputElement | null) {
    if (!element || sucheFokussiert.current) return
    sucheFokussiert.current = true
    element.focus()
  }

  const alle = useMemo(
    () =>
      ordnen(
        (buchungen.data?.buchungen ?? [])
          .filter((buchung) => !buchung.stornoVonId && !buchung.storniertDurch)
          .map((buchung) => ({
            id: buchung.id,
            partnerName: buchung.partnerName,
            belegnummer: buchung.belegnummer,
            belegdatum: buchung.belegdatum,
            brutto: summeBuchung(zuBuchung(buchung)).brutto,
            mitBeleg: buchung.belegIds.length > 0,
            anzahlBelege: buchung.belegIds.length,
            art: buchung.art,
            buchung,
          })),
        erkannt,
      ),
    [buchungen.data, erkannt],
  )
  const gefunden = alle.filter((kandidat) => passtZurSuche(kandidat, suche))
  const gezeigt = gefunden.slice(0, hoechstens)
  const passende = alle.filter((kandidat) => kandidat.gruende.length > 0).length

  async function zuordnen() {
    const kandidat = alle.find((entry) => entry.id === gewaehlt)
    if (!kandidat) {
      setFehler('Bitte die Buchung wählen, zu der dieser Beleg gehört.')
      return
    }
    setFehler(null)
    try {
      await link.mutateAsync({ belegId: beleg.id, buchungId: kandidat.id })
      void queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
      onZugeordnet(kandidat.buchung)
    } catch (error) {
      setFehler(errorText(error, 'Das hat nicht geklappt. Bitte noch einmal versuchen.'))
    }
  }

  return (
    <Dialog
      size="xl"
      title="Zu bestehender Buchung legen"
      description="Für einen Beleg, dessen Buchung schon erfasst ist – etwa aus dem Bankimport. Er wird dann nicht noch einmal gebucht; die Beträge der Buchung bleiben, wie sie sind."
      onClose={onClose}
    >
      <div className="grid gap-6 lg:grid-cols-[2fr_3fr]">
        <section aria-label="Der Beleg zum Vergleichen" className="grid min-w-0 content-start gap-3">
          {erkannt ? <ErkanntZeile erkannt={erkannt} /> : null}
          <BelegAnzeige mandantId={mandantId} beleg={beleg} pdfInline hoehe="h-[min(60dvh,36rem)]" bildHoehe="max-h-[30dvh] lg:max-h-[60dvh]" />
        </section>

        <form
          noValidate
          className="grid min-w-0 content-start gap-5"
          onSubmit={(event) => {
            event.preventDefault()
            void zuordnen()
          }}
        >
          <Segmented<string>
            label="Jahr"
            value={String(imJahr)}
            onValueChange={(neu) => {
              setImJahr(Number(neu))
              setGewaehlt('')
              setFehler(null)
            }}
            options={[jahr - 1, jahr].map((option) => ({ value: String(option), label: String(option) }))}
          />
          <TextField
            ref={sucheFeld}
            type="search"
            label="Suchen"
            hint="Nach Partner, Belegnummer oder Betrag."
            autoComplete="off"
            aria-controls={listeId}
            value={suche}
            onChange={(event) => setSuche(event.target.value)}
          />

          {buchungen.isPending ? (
            <Loading />
          ) : buchungen.isError ? (
            <Notice kind="error">Die Buchungen lassen sich gerade nicht laden. Bitte den Dialog schließen und noch einmal öffnen.</Notice>
          ) : alle.length === 0 ? (
            <p className="text-ink-muted">Im Jahr {imJahr} gibt es keine Buchung, zu der sich dieser Beleg legen lässt. Er lässt sich nur buchen oder vorerst liegen lassen.</p>
          ) : (
            <fieldset className="grid min-w-0 gap-2" aria-describedby={fehler ? `${listeId}-fehler` : `${listeId}-hinweis`}>
              <legend className="text-[0.9375rem] font-semibold">Buchung aus {imJahr}</legend>
              <p id={`${listeId}-hinweis`} className="text-sm text-ink-muted" aria-live="polite">
                {reihenfolgeSatz(erkannt !== null && erkannt !== undefined, passende, gefunden.length, alle.length, suche)}
              </p>
              <div id={listeId} className="-m-1 grid gap-2 p-1 lg:max-h-[min(50dvh,30rem)] lg:overflow-y-auto">
                {gezeigt.map((kandidat) => (
                  <KandidatZeile
                    key={kandidat.id}
                    kandidat={kandidat}
                    name={`${listeId}-buchung`}
                    gewaehlt={gewaehlt === kandidat.id}
                    onWaehlen={() => {
                      setGewaehlt(kandidat.id)
                      setFehler(null)
                    }}
                  />
                ))}
              </div>
              {gefunden.length > gezeigt.length ? (
                <p className="text-sm text-ink-muted">Weitere {gefunden.length - gezeigt.length} Buchungen – bitte die Suche genauer fassen.</p>
              ) : null}
            </fieldset>
          )}

          {fehler ? (
            <p id={`${listeId}-fehler`} role="alert" className="text-sm text-danger">
              {fehler}
            </p>
          ) : null}

          <DialogActions>
            <Button onClick={onClose}>Abbrechen</Button>
            {alle.length > 0 ? (
              <Button type="submit" variant="primary" disabled={link.isPending} aria-busy={link.isPending}>
                {link.isPending ? 'Wird zugeordnet …' : 'Zur Buchung legen'}
              </Button>
            ) : null}
          </DialogActions>
        </form>
      </div>
    </Dialog>
  )
}

/** The sentence above the list: how it is ordered, and how many the search found. */
function reihenfolgeSatz(mitErkennung: boolean, passende: number, gefunden: number, alle: number, suche: string): string {
  if (suche.trim() !== '') return gefunden === 0 ? `Keine Buchung passt zu „${suche.trim()}“.` : gefunden === 1 ? 'Eine Buchung passt zur Suche.' : `${gefunden} Buchungen passen zur Suche.`
  const zahl = alle === 1 ? 'Eine Buchung' : `${alle} Buchungen`
  if (!mitErkennung) return `${zahl}; die ohne Beleg zuerst, dann die neuesten. Der Beleg wurde nicht gelesen – bitte nach Partner, Nummer oder Betrag suchen.`
  if (passende === 0) return `${zahl}; keine mit gleichem Betrag oder gleicher Nummer wie erkannt. Die ohne Beleg stehen zuerst.`
  return `${zahl}; oben ${passende === 1 ? 'die eine' : `die ${passende}`} mit gleichem Betrag oder gleicher Nummer wie erkannt, dann die ohne Beleg.`
}

/** What the recognition read, to compare with the rows. */
function ErkanntZeile({ erkannt }: { erkannt: NonNullable<Beleg['erkannt']> }) {
  const teile = [
    erkannt.partnerName,
    erkannt.belegnummer ? `Nr. ${erkannt.belegnummer}` : null,
    erkannt.belegdatum ? formatDate(erkannt.belegdatum) : null,
    erkannt.brutto != null ? formatEuro(erkannt.brutto) : null,
  ].filter((teil): teil is string => Boolean(teil))
  return (
    <p className="rounded-control bg-sunken px-3.5 py-2.5 text-[0.9375rem] [overflow-wrap:anywhere]">
      <span className="text-ink-muted">Laut Belegerkennung: </span>
      {teile.length > 0 ? teile.join(' · ') : 'nichts erkannt'}
    </p>
  )
}

function KandidatZeile({
  kandidat,
  name,
  gewaehlt,
  onWaehlen,
}: {
  kandidat: Kandidat & { gruende: string[]; anzahlBelege: number; art: BuchungView['art'] }
  name: string
  gewaehlt: boolean
  onWaehlen: () => void
}) {
  return (
    <label className="flex cursor-pointer items-start gap-3 rounded-control border border-line px-3 py-2.5 hover:bg-sunken has-[:checked]:border-accent has-[:checked]:bg-accent-soft">
      <input type="radio" name={name} value={kandidat.id} checked={gewaehlt} onChange={onWaehlen} className="mt-1 size-5 shrink-0 accent-accent" />
      <span className="grid min-w-0 flex-1 gap-1">
        <span className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
          <span className="min-w-0 font-semibold [overflow-wrap:anywhere]">{kandidat.partnerName}</span>
          <Amount value={kandidat.brutto} />
        </span>
        <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {formatDate(kandidat.belegdatum)} · {kandidat.art} · Nr. {kandidat.belegnummer} ·{' '}
          {kandidat.anzahlBelege === 0 ? 'noch ohne Beleg' : kandidat.anzahlBelege === 1 ? 'hat schon einen Beleg' : `hat schon ${kandidat.anzahlBelege} Belege`}
        </span>
        {kandidat.gruende.length > 0 ? (
          <span className="flex flex-wrap gap-1.5">
            {kandidat.gruende.map((grund) => (
              <Badge key={grund} tone="accent">
                {grund}
              </Badge>
            ))}
          </span>
        ) : null}
      </span>
    </label>
  )
}
