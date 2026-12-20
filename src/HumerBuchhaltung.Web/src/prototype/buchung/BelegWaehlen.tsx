import { FileText } from 'lucide-react'
import { useState } from 'react'
import { belegDateiUrl, type Beleg } from '../../api/belege.ts'
import { BelegAnzeige } from '../../belege/BelegAnzeige.tsx'
import { belegName, istBild } from '../../belege/belegTexte.ts'
import { Button } from '../../ui/Button.tsx'
import { Dialog, DialogActions } from '../../ui/Dialog.tsx'
import { Badge, Notice } from '../../ui/Feedback.tsx'
import { TextField } from '../../ui/Field.tsx'
import { formatDate, formatEuro, parseAmount } from '../../ui/format.ts'
import { Amount } from '../../ui/Layout.tsx'
import { fehlerText, gleicherBetrag, vergleichsnummer } from './zahlungRegeln.ts'

/** What a waiting Beleg is compared with: the gross amount and Belegnummer of the Buchung, when it has them. */
export interface BelegVergleich {
  brutto: number
  belegnummer: string
}

interface Kandidat {
  beleg: Beleg
  betrag: boolean
  nummer: boolean
}

/**
 * „Beleg verknüpfen“: the Belege that are noch nicht gebucht, each with a small preview, the day it arrived and what the
 * Belegerkennung read; those with the Buchung's amount or number first. Choosing one shows it large enough to read before
 * it is linked.
 */
export function BelegWaehlen({
  mandantId,
  belege,
  vergleich,
  onVerknuepfen,
  onClose,
}: {
  mandantId: string
  /** The waiting Belege, as the server lists them (oldest first). */
  belege: readonly Beleg[]
  vergleich?: BelegVergleich
  /** Links the Beleg; refused with the server's sentence. */
  onVerknuepfen: (beleg: Beleg) => Promise<void>
  onClose: () => void
}) {
  const [suche, setSuche] = useState('')
  const [gewaehlt, setGewaehlt] = useState<Kandidat | null>(null)
  const [fehler, setFehler] = useState<string | null>(null)
  const [laeuft, setLaeuft] = useState(false)

  const nummer = vergleichsnummer(vergleich?.belegnummer)
  const kandidaten: Kandidat[] = belege
    .map((beleg) => ({
      beleg,
      betrag: vergleich !== undefined && vergleich.brutto !== 0 && beleg.erkannt?.brutto != null && gleicherBetrag(beleg.erkannt.brutto, vergleich.brutto),
      nummer: nummer !== '' && vergleichsnummer(beleg.erkannt?.belegnummer) === nummer,
    }))
    // Stable: the server's order (oldest first) stays within each group.
    .sort((a, b) => Number(b.betrag) + Number(b.nummer) - (Number(a.betrag) + Number(a.nummer)))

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

  return (
    <Dialog title="Beleg verknüpfen" description={vergleich ? `Belege, die noch nicht gebucht sind; passend zu ${belegVergleichText(vergleich)} zuerst.` : 'Belege, die noch nicht gebucht sind.'} size="xl" onClose={onClose}>
      {gewaehlt ? (
        <div className="grid gap-5">
          <div className="grid gap-1">
            <p className="flex flex-wrap items-center gap-2 font-semibold [overflow-wrap:anywhere]">
              {belegName(gewaehlt.beleg)}
              <Treffer kandidat={gewaehlt} />
            </p>
            <Erkannt beleg={gewaehlt.beleg} />
          </div>
          <BelegAnzeige mandantId={mandantId} beleg={gewaehlt.beleg} hoehe="h-[min(60dvh,40rem)]" />
          <p>Der Beleg gehört dann zu dieser Buchung und wartet nicht mehr unter „Belege“. „Beleg lösen“ macht das wieder rückgängig.</p>
          {fehler ? <Notice kind="error">{fehler}</Notice> : null}
          <DialogActions>
            <Button
              onClick={() => {
                setGewaehlt(null)
                setFehler(null)
              }}
            >
              Anderer Beleg
            </Button>
            <Button onClick={onClose}>Abbrechen</Button>
            <Button variant="primary" disabled={laeuft} onClick={() => verknuepfen(gewaehlt)} autoFocus>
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
                        <Treffer kandidat={kandidat} />
                      </span>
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

function Treffer({ kandidat }: { kandidat: Kandidat }) {
  return (
    <>
      {kandidat.betrag ? <Badge tone="accent">gleicher Betrag</Badge> : null}
      {kandidat.nummer ? <Badge tone="accent">gleiche Nummer</Badge> : null}
    </>
  )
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
