import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useId, useMemo, useRef, useState } from 'react'
import { passendeBuchungenQuery, useLinkBeleg, type Beleg, type BuchungArt } from '../../../api/belege.ts'
import { buchungenJahrQuery, buchungenKeys, type BuchungView, type DoppeltGrund, type GeschaeftsfallStaerke } from '../../../api/buchungen.ts'
import { errorText } from '../../../api/queries.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegAnzeige } from '../../../belege/BelegAnzeige.tsx'
import { Button } from '../../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../../ui/Dialog.tsx'
import { Loading, Notice } from '../../../ui/Feedback.tsx'
import { TextField } from '../../../ui/Field.tsx'
import { formatDate, formatEuro } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { Segmented } from '../../../ui/Segmented.tsx'
import { useMediaQuery } from '../../../ui/useMediaQuery.ts'
import { zuBuchung } from '../../buchung/echteDaten.ts'
import { einzigerSicherer, Gruende, StaerkeBadge } from '../../buchung/Passung.tsx'
import { summeBuchung } from '../../calc.ts'
import { passtZurSuche, restOrdnen, type Kandidat } from './zuordnung.ts'

/** The most Buchungen of the year listed at once, beside the Beleg on a desktop (the list scrolls) and below it on a phone; the search finds the others. */
const hoechstensBreit = 50
const hoechstensSchmal = 10

/** A row to choose: a Buchung with how many Belege it has, and – when the server named it – how well it fits. */
interface Zeile extends Kandidat {
  art: BuchungArt
  anzahlBelege: number
  passung?: { staerke: GeschaeftsfallStaerke; gruende: DoppeltGrund[] }
}

/** What the page needs of the Buchung the Beleg was laid to. */
export type ZugeordneteBuchung = Pick<BuchungView, 'id' | 'belegnummer' | 'partnerName'>

/**
 * For a Beleg whose Buchung is there already – from the bank, say, or booked before the invoice came: lays the Beleg to
 * that Buchung instead of booking it a second time. First the Buchungen the server takes for the same business case by
 * what the Belegerkennung read (`passendeBuchungenQuery`, any year, in the server's order: those without a Beleg first),
 * each with how sure and why in the server's words; exactly one sure match is chosen beforehand, and still nothing is
 * linked without „Zur Buchung legen“. Then the other Buchungen of the year chosen (or the year before), those without a
 * Beleg first, then the newest. A search narrows both by partner, number or amount. The Beleg stays in view to compare.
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
  onZugeordnet: (buchung: ZugeordneteBuchung) => void
}) {
  const mandantId = useMandantId()
  const queryClient = useQueryClient()
  const erkannt = beleg.erkannt
  const erkanntJahr = erkannt?.belegdatum ? Number(erkannt.belegdatum.slice(0, 4)) : undefined
  const [imJahr, setImJahr] = useState(erkanntJahr === jahr - 1 ? jahr - 1 : jahr)
  const passende = useQuery(passendeBuchungenQuery(mandantId, beleg.id))
  const buchungen = useQuery(buchungenJahrQuery(mandantId, imJahr))
  const link = useLinkBeleg(mandantId)
  const [suche, setSuche] = useState('')
  // Null while the person has not chosen: then the one sure match of the server counts as chosen.
  const [gewaehlt, setGewaehlt] = useState<string | null>(null)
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

  const treffer: Zeile[] = useMemo(
    () =>
      (passende.data ?? []).map(({ buchung, staerke, gruende }) => ({
        id: buchung.id,
        partnerName: buchung.partnerName,
        belegnummer: buchung.belegnummer,
        belegdatum: buchung.belegdatum,
        brutto: buchung.brutto,
        mitBeleg: buchung.hatBeleg,
        anzahlBelege: buchung.belegIds.length,
        art: buchung.art,
        passung: { staerke, gruende },
      })),
    [passende.data],
  )
  const rest: Zeile[] = useMemo(() => {
    const genannt = new Set(treffer.map((zeile) => zeile.id))
    return restOrdnen(
      (buchungen.data?.buchungen ?? [])
        .filter((buchung) => !buchung.stornoVonId && !buchung.storniertDurch && !genannt.has(buchung.id))
        .map((buchung) => ({
          id: buchung.id,
          partnerName: buchung.partnerName,
          belegnummer: buchung.belegnummer,
          belegdatum: buchung.belegdatum,
          brutto: summeBuchung(zuBuchung(buchung)).brutto,
          mitBeleg: buchung.belegIds.length > 0,
          anzahlBelege: buchung.belegIds.length,
          art: buchung.art,
        })),
    )
  }, [buchungen.data, treffer])

  const sicher = einzigerSicherer(passende.data ?? [])
  const aktiv = gewaehlt ?? sicher?.buchung.id ?? ''
  const gefundeneTreffer = treffer.filter((zeile) => passtZurSuche(zeile, suche))
  const gefundenerRest = rest.filter((zeile) => passtZurSuche(zeile, suche))
  const gezeigterRest = gefundenerRest.slice(0, hoechstens)
  const nichts = !passende.isPending && !buchungen.isPending && treffer.length === 0 && rest.length === 0
  const waehlen = (id: string) => {
    setGewaehlt(id)
    setFehler(null)
  }

  async function zuordnen() {
    const zeile = [...treffer, ...rest].find((entry) => entry.id === aktiv)
    if (!zeile) {
      setFehler('Bitte die Buchung wählen, zu der dieser Beleg gehört.')
      return
    }
    setFehler(null)
    try {
      await link.mutateAsync({ belegId: beleg.id, buchungId: zeile.id })
      void queryClient.invalidateQueries({ queryKey: buchungenKeys.all(mandantId) })
      onZugeordnet({ id: zeile.id, belegnummer: zeile.belegnummer, partnerName: zeile.partnerName })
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
          aria-describedby={fehler ? `${listeId}-fehler` : undefined}
          onSubmit={(event) => {
            event.preventDefault()
            void zuordnen()
          }}
        >
          <TextField
            ref={sucheFeld}
            type="search"
            label="Suchen"
            hint="Nach Partner, Belegnummer oder Betrag – in beiden Listen."
            autoComplete="off"
            aria-controls={`${listeId}-treffer ${listeId}-rest`}
            value={suche}
            onChange={(event) => setSuche(event.target.value)}
            // Enter in the search only searches: a Buchung chosen beforehand is laid only with „Zur Buchung legen“.
            onKeyDown={(event) => {
              if (event.key === 'Enter') event.preventDefault()
            }}
          />
          {suche.trim() !== '' ? (
            <p className="text-sm text-ink-muted" aria-live="polite">
              {suchSatz(gefundeneTreffer.length + gefundenerRest.length, suche)}
            </p>
          ) : null}

          {/* What the server takes for the same business case; any year. */}
          {!erkannt ? (
            <p className="text-sm text-ink-muted">Der Beleg wurde nicht gelesen, deshalb kann nichts vorgeschlagen werden – bitte nach Partner, Nummer oder Betrag suchen.</p>
          ) : passende.isPending ? (
            <Loading>Passende Buchungen werden gesucht …</Loading>
          ) : passende.isError ? (
            <Notice kind="warning">Welche Buchungen passen, lässt sich gerade nicht ermitteln. Die Buchungen des Jahres stehen trotzdem unten.</Notice>
          ) : treffer.length === 0 ? (
            <p className="text-sm text-ink-muted">Zu dem, was die Belegerkennung gelesen hat, passt keine bestehende Buchung.</p>
          ) : (
            <fieldset className="grid min-w-0 gap-2">
              <legend className="text-[0.9375rem] font-semibold">Passt zu diesem Beleg</legend>
              <p className="text-sm text-ink-muted">
                {sicher && gewaehlt === null
                  ? `${sicher.buchung.belegnummer} von ${sicher.buchung.partnerName} passt sicher und ist schon gewählt; zugeordnet wird erst mit „Zur Buchung legen“.`
                  : 'Nach dem, was die Belegerkennung gelesen hat, aus allen Jahren; die ohne Beleg zuerst.'}
              </p>
              <div id={`${listeId}-treffer`} className="grid gap-2">
                {gefundeneTreffer.length === 0 ? (
                  <p className="text-sm text-ink-muted">Keine davon passt zur Suche.</p>
                ) : (
                  gefundeneTreffer.map((zeile) => (
                    <KandidatZeile key={zeile.id} zeile={zeile} name={`${listeId}-buchung`} gewaehlt={aktiv === zeile.id} onWaehlen={() => waehlen(zeile.id)} />
                  ))
                )}
              </div>
            </fieldset>
          )}

          <Segmented<string>
            label="Weitere Buchungen aus"
            value={String(imJahr)}
            onValueChange={(neu) => {
              setImJahr(Number(neu))
              // A Buchung the server named stays chosen; one of the other year's list does not.
              if (gewaehlt !== null && !treffer.some((zeile) => zeile.id === gewaehlt)) setGewaehlt(null)
              setFehler(null)
            }}
            options={[jahr - 1, jahr].map((option) => ({ value: String(option), label: String(option) }))}
          />

          {buchungen.isPending ? (
            <Loading />
          ) : buchungen.isError ? (
            <Notice kind="error">Die Buchungen lassen sich gerade nicht laden. Bitte den Dialog schließen und noch einmal öffnen.</Notice>
          ) : nichts ? (
            <p className="text-ink-muted">Im Jahr {imJahr} gibt es keine Buchung, zu der sich dieser Beleg legen lässt. Er lässt sich nur buchen oder vorerst liegen lassen.</p>
          ) : (
            <fieldset className="grid min-w-0 gap-2">
              <legend className="text-[0.9375rem] font-semibold">
                {treffer.length > 0 ? 'Weitere' : 'Buchungen'} aus {imJahr}
              </legend>
              <p className="text-sm text-ink-muted">
                {rest.length === 0
                  ? `Im Jahr ${imJahr} gibt es keine weitere Buchung.`
                  : `${rest.length === 1 ? 'Eine Buchung' : `${rest.length} Buchungen`}; die ohne Beleg zuerst, dann die neuesten.`}
              </p>
              <div id={`${listeId}-rest`} className="-m-1 grid gap-2 p-1 lg:max-h-[min(50dvh,30rem)] lg:overflow-y-auto">
                {gezeigterRest.map((zeile) => (
                  <KandidatZeile key={zeile.id} zeile={zeile} name={`${listeId}-buchung`} gewaehlt={aktiv === zeile.id} onWaehlen={() => waehlen(zeile.id)} />
                ))}
              </div>
              {gefundenerRest.length > gezeigterRest.length ? (
                <p className="text-sm text-ink-muted">Weitere {gefundenerRest.length - gezeigterRest.length} Buchungen – bitte die Suche genauer fassen.</p>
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
            {!nichts ? (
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

/** How many Buchungen the search found, in both lists. */
function suchSatz(gefunden: number, suche: string): string {
  if (gefunden === 0) return `Keine Buchung passt zu „${suche.trim()}“.`
  return gefunden === 1 ? 'Eine Buchung passt zur Suche.' : `${gefunden} Buchungen passen zur Suche.`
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

/** „noch ohne Beleg“, „hat schon einen Beleg“; the Buchung of an invoice of the application has it without a file. */
function belegeText(zeile: Zeile): string {
  if (!zeile.mitBeleg) return 'noch ohne Beleg'
  if (zeile.anzahlBelege === 0) return 'Buchung einer Rechnung'
  return zeile.anzahlBelege === 1 ? 'hat schon einen Beleg' : `hat schon ${zeile.anzahlBelege} Belege`
}

function KandidatZeile({ zeile, name, gewaehlt, onWaehlen }: { zeile: Zeile; name: string; gewaehlt: boolean; onWaehlen: () => void }) {
  return (
    <label className="flex cursor-pointer items-start gap-3 rounded-control border border-line px-3 py-2.5 hover:bg-sunken has-[:checked]:border-accent has-[:checked]:bg-accent-soft">
      <input type="radio" name={name} value={zeile.id} checked={gewaehlt} onChange={onWaehlen} className="mt-1 size-5 shrink-0 accent-accent" />
      <span className="grid min-w-0 flex-1 gap-1">
        <span className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
          <span className="min-w-0 font-semibold [overflow-wrap:anywhere]">{zeile.partnerName}</span>
          <Amount value={zeile.brutto} />
        </span>
        <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {formatDate(zeile.belegdatum)} · {zeile.art} · Nr. {zeile.belegnummer} · {belegeText(zeile)}
        </span>
        {zeile.passung ? (
          <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
            <StaerkeBadge staerke={zeile.passung.staerke} />
            <Gruende gruende={zeile.passung.gruende} />
          </span>
        ) : null}
      </span>
    </label>
  )
}
