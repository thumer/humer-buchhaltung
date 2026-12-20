import { useQuery } from '@tanstack/react-query'
import { FileText } from 'lucide-react'
import { useState } from 'react'
import { belegDateiUrl, type Beleg } from '../../api/belege.ts'
import { passendeBelegeQuery, type DoppeltGrund, type GeschaeftsfallStaerke } from '../../api/buchungen.ts'
import { BelegAnzeige } from '../../belege/BelegAnzeige.tsx'
import { belegName, istBild } from '../../belege/belegTexte.ts'
import { Button } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Loading, Notice } from '../../ui/Feedback.tsx'
import { TextField } from '../../ui/Field.tsx'
import { formatDate, formatEuro, parseAmount } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { einzigerSicherer, Gruende, StaerkeBadge } from './Passung.tsx'
import { fehlerText, gleicherBetrag } from './zahlungRegeln.ts'

/** Amount and Belegnummer of the Buchung, named in the description of the dialog. */
export interface BelegVergleich {
  brutto: number
  belegnummer: string
}

/** A waiting Beleg to choose, with how well it fits when the server named it. */
interface Kandidat {
  beleg: Beleg
  passung?: { staerke: GeschaeftsfallStaerke; gruende: DoppeltGrund[] }
}

/**
 * „Beleg verknüpfen“: the Belege that are noch nicht gebucht, each with a small preview, the day it arrived and what the
 * Belegerkennung read. For a stored Buchung the server names those that fit (`passendeBelegeQuery`, the rule of
 * docs/DOPPELTE.md): they come first in its order, with how sure and why in its words; then the others as the server lists
 * them. Exactly one sure match opens chosen, with a sentence saying so; nothing is linked without „Verknüpfen“. Choosing
 * one shows it large enough to read before it is linked.
 */
export function BelegWaehlen({
  mandantId,
  buchungId,
  belege,
  vergleich,
  onVerknuepfen,
  onClose,
}: {
  mandantId: string
  /** The stored Buchung the Beleg is for; without it (a Buchung being entered) nothing is proposed. */
  buchungId?: string
  /** The waiting Belege, as the server lists them (oldest first). */
  belege: readonly Beleg[]
  vergleich?: BelegVergleich
  /** Links the Beleg; refused with the server's sentence. */
  onVerknuepfen: (beleg: Beleg) => Promise<void>
  onClose: () => void
}) {
  const passende = useQuery({ ...passendeBelegeQuery(mandantId, buchungId ?? ''), enabled: buchungId !== undefined })
  const [suche, setSuche] = useState('')
  // Undefined while the person has not chosen: then the one sure match of the server is shown chosen. Null: the list.
  const [gewaehlt, setGewaehlt] = useState<Kandidat | null | undefined>(undefined)
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  // Only Belege that may still be chosen here; the server's matches first, in its order, then the rest in the list's order.
  const waehlbar = new Map(belege.map((beleg) => [beleg.id, beleg]))
  const treffer: Kandidat[] = (passende.data ?? []).flatMap(({ beleg, staerke, gruende }) =>
    waehlbar.has(beleg.id) ? [{ beleg: waehlbar.get(beleg.id) ?? beleg, passung: { staerke, gruende } }] : [],
  )
  const kandidaten: Kandidat[] = [...treffer, ...belege.filter((beleg) => !treffer.some((eintrag) => eintrag.beleg.id === beleg.id)).map((beleg) => ({ beleg }))]
  const sicher = einzigerSicherer(treffer.flatMap((eintrag) => (eintrag.passung ? [{ ...eintrag, staerke: eintrag.passung.staerke }] : [])))
  const vorgewaehlt = gewaehlt === undefined && sicher !== undefined
  const offen = gewaehlt === undefined ? sicher : gewaehlt
  const sucht = buchungId !== undefined && passende.isPending

  const text = suche.trim().toLocaleLowerCase('de-AT')
  const betrag = parseAmount(suche)
  const gefunden = text
    ? kandidaten.filter(({ beleg }) => {
        const erkannt = beleg.erkannt
        return (
          (betrag !== null && erkannt?.brutto != null && gleicherBetrag(erkannt.brutto, betrag)) ||
          [belegName(beleg), erkannt?.partnerName, erkannt?.belegnummer].some((teil) => teil?.toLocaleLowerCase('de-AT').includes(text))
        )
      })
    : kandidaten

  function verknuepfen(kandidat: Kandidat) {
    setLaeuft(true)
    setFehler(null)
    onVerknuepfen(kandidat.beleg)
      .catch((error: unknown) => setFehler(fehlerText(error)))
      .finally(() => setLaeuft(false))
  }

  const beschreibung = vergleich
    ? `Belege, die noch nicht gebucht sind, für die Buchung über ${belegVergleichText(vergleich)}; die passenden zuerst.`
    : 'Belege, die noch nicht gebucht sind.'

  return (
    <Dialog title="Beleg verknüpfen" description={beschreibung} size="xl" onClose={onClose}>
      {sucht ? (
        <div className="grid gap-5">
          <Loading>Passende Belege werden gesucht …</Loading>
          <DialogActions>
            <Button onClick={onClose}>Abbrechen</Button>
          </DialogActions>
        </div>
      ) : offen ? (
        <div className="grid gap-5">
          <div className="grid gap-1">
            <p className="flex flex-wrap items-center gap-2 font-semibold [overflow-wrap:anywhere]">
              {belegName(offen.beleg)}
              {offen.passung ? <StaerkeBadge staerke={offen.passung.staerke} /> : null}
            </p>
            {offen.passung ? <Gruende gruende={offen.passung.gruende} /> : null}
            <Erkannt beleg={offen.beleg} />
          </div>
          {vorgewaehlt ? <p>Dieser Beleg passt sicher zur Buchung und ist deshalb schon gewählt. Verknüpft wird er erst mit „Verknüpfen“.</p> : null}
          <BelegAnzeige mandantId={mandantId} beleg={offen.beleg} hoehe="h-[min(60dvh,40rem)]" />
          <p>Der Beleg gehört dann zu dieser Buchung und wartet nicht mehr unter „Belege“. „Beleg lösen“ macht das wieder rückgängig.</p>
          {fehler ? <Notice kind="error">{fehler}</Notice> : null}
          <DialogActions>
            <Button
              onClick={() => {
                setGewaehlt(null)
                setFehler(null)
              }}
            >
              {vorgewaehlt ? 'Alle Belege zeigen' : 'Anderer Beleg'}
            </Button>
            <Button onClick={onClose}>Abbrechen</Button>
            {/* The focus waits on „Verknüpfen“; chosen beforehand, the view stays at its top with the name and the reasons. */}
            <Button variant="primary" disabled={laeuft} onClick={() => verknuepfen(offen)} ref={vorgewaehlt ? fokusOhneScrollen : undefined} autoFocus={!vorgewaehlt}>
              {laeuft ? 'Wird verknüpft …' : 'Verknüpfen'}
            </Button>
          </DialogActions>
        </div>
      ) : (
        <div className="grid gap-5">
          <TextField
            label="Suchen"
            type="search"
            autoComplete="off"
            placeholder="Betrag, Partner, Nummer oder Dateiname"
            value={suche}
            onChange={(event) => setSuche(event.target.value)}
            autoFocus
          />
          {buchungId !== undefined ? (
            <p className="text-sm text-ink-muted" aria-live="polite">
              {passende.isError
                ? 'Welche Belege passen, lässt sich gerade nicht ermitteln; alle wartenden stehen unten.'
                : treffer.length === 0
                  ? 'Keiner der wartenden Belege passt nach dem, was die Belegerkennung gelesen hat, zu dieser Buchung.'
                  : `${treffer.length === 1 ? 'Ein Beleg passt' : `${treffer.length} Belege passen`} nach dem, was die Belegerkennung gelesen hat; ${treffer.length === 1 ? 'er steht' : 'sie stehen'} oben.`}
            </p>
          ) : null}
          {gefunden.length === 0 ? (
            <p className="text-ink-muted">{belege.length === 0 ? 'Gerade wartet kein Beleg.' : 'Kein wartender Beleg passt zur Suche.'}</p>
          ) : (
            <ul aria-label="Belege, noch nicht gebucht" className="max-h-[min(28rem,55dvh)] divide-y divide-line overflow-y-auto rounded-card border border-line">
              {gefunden.map((kandidat) => (
                <li key={kandidat.beleg.id}>
                  <button
                    type="button"
                    onClick={() => setGewaehlt(kandidat)}
                    className="flex w-full items-start gap-3 px-4 py-3 text-left hover:bg-sunken focus-visible:-outline-offset-2"
                  >
                    <Vorschau mandantId={mandantId} beleg={kandidat.beleg} />
                    <span className="grid min-w-0 flex-1 gap-0.5">
                      <span className="flex flex-wrap items-center gap-2">
                        <span className="font-semibold [overflow-wrap:anywhere]">{belegName(kandidat.beleg)}</span>
                        {kandidat.passung ? <StaerkeBadge staerke={kandidat.passung.staerke} /> : null}
                      </span>
                      {kandidat.passung ? <Gruende gruende={kandidat.passung.gruende} /> : null}
                      <span className="text-sm text-ink-muted">Eingegangen am {formatDate(kandidat.beleg.eingegangenAm)}</span>
                      <Erkannt beleg={kandidat.beleg} />
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
          <DialogActions>
            <Button onClick={onClose}>Abbrechen</Button>
          </DialogActions>
        </div>
      )}
    </Dialog>
  )
}

/** Takes the focus when the element appears, without scrolling to it. */
function fokusOhneScrollen(element: HTMLElement | null) {
  element?.focus({ preventScroll: true })
}

/** What the Belegerkennung read: partner, Belegdatum, amount; a calm word when it never read the Beleg. */
function Erkannt({ beleg }: { beleg: Beleg }) {
  const erkannt = beleg.erkannt
  const teile = [
    erkannt?.partnerName,
    erkannt?.belegnummer ? `Nr. ${erkannt.belegnummer}` : null,
    erkannt?.belegdatum ? `vom ${formatDate(erkannt.belegdatum)}` : null,
  ].filter((teil): teil is string => Boolean(teil))
  if (!erkannt || (teile.length === 0 && erkannt.brutto == null)) return <span className="text-sm text-ink-muted">Noch nicht gelesen.</span>
  return (
    <span className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5 text-sm">
      <span className="min-w-0 [overflow-wrap:anywhere]">{teile.join(' · ') || 'Erkannt'}</span>
      {erkannt.brutto != null ? <Amount value={erkannt.brutto} className="font-semibold" /> : null}
    </span>
  )
}

/** A picture as a small picture, a PDF as its sign. */
function Vorschau({ mandantId, beleg }: { mandantId: string; beleg: Beleg }) {
  return istBild(beleg) ? (
    <img src={belegDateiUrl(mandantId, beleg.id)} alt="" loading="lazy" className="size-16 shrink-0 rounded-control border border-line bg-sunken object-cover" />
  ) : (
    <span className="grid size-16 shrink-0 place-items-center rounded-control border border-line bg-sunken" aria-hidden="true">
      <FileText className="size-7 text-accent" />
    </span>
  )
}

const belegVergleichText = (vergleich: BelegVergleich) => `${formatEuro(Math.abs(vergleich.brutto))}${vergleich.belegnummer ? ` · Nr. ${vergleich.belegnummer}` : ''}`
