import { FileText, Image as ImageIcon } from 'lucide-react'
import { useEffect, useRef, useState, type RefObject } from 'react'
import { belegDateiUrl, type Beleg } from '../../../api/belege.ts'
import { useMandantId } from '../../../app/mandantContext.ts'
import { BelegLoeschen } from '../../../belege/BelegLoeschen.tsx'
import { belegHerkunft, belegName, istBild } from '../../../belege/belegTexte.ts'
import { useBelegVerwerfen } from '../../../belege/useBelegVerwerfen.ts'
import { Button } from '../../../ui/Button.tsx'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable, type Column } from '../../../ui/Table.tsx'
import { formatDate } from '../../../ui/format.ts'
import { useToast } from '../../../ui/Toast.tsx'
import { useMediaQuery } from '../../../ui/useMediaQuery.ts'

/**
 * All Belege that are not booked yet, oldest first, as the server sends them: a table on a wide
 * screen, cards on a phone. Each shows what the Belegerkennung read, if it was read, and offers
 * „Prüfen“ (the single view), „Verwerfen“ (at once, with „Rückgängig“) and, where it can work,
 * „Löschen …“ with its confirmation. After a row goes, the focus moves to the next row's „Prüfen“.
 */
export function WartendeBelege({
  belege,
  headingRef,
  onPruefen,
}: {
  belege: readonly Beleg[]
  headingRef: RefObject<HTMLHeadingElement | null>
  onPruefen: (beleg: Beleg) => void
}) {
  const mandantId = useMandantId()
  // Five columns with three actions need the width of a desktop; below it cards.
  const breit = useMediaQuery('(min-width: 64rem)')
  const { verwerfen, beschaeftigt } = useBelegVerwerfen(mandantId)
  const toast = useToast()

  // The „Prüfen“ of each row, so that the focus has somewhere to go when a row leaves the list.
  const pruefenKnoepfe = useRef(new Map<string, HTMLButtonElement>())
  // The row just discarded or deleted, and the one whose „Prüfen“ takes the focus once it is gone from the list.
  const weg = useRef<{ id: string; danach: string | undefined } | null>(null)

  useEffect(() => {
    const gegangen = weg.current
    if (!gegangen || belege.some((beleg) => beleg.id === gegangen.id)) return
    weg.current = null
    const ziel = (gegangen.danach ? pruefenKnoepfe.current.get(gegangen.danach) : undefined) ?? headingRef.current
    ziel?.focus()
  })

  function gehtWeg(beleg: Beleg) {
    const index = belege.findIndex((entry) => entry.id === beleg.id)
    weg.current = { id: beleg.id, danach: (belege[index + 1] ?? belege[index - 1])?.id }
  }

  async function wegwerfen(beleg: Beleg) {
    if (await verwerfen(beleg)) gehtWeg(beleg)
  }

  function geloescht(beleg: Beleg) {
    toast({ text: `„${belegName(beleg)}“ ist endgültig gelöscht.` })
    gehtWeg(beleg)
  }

  function aktionen(beleg: Beleg, size: 'sm' | 'md') {
    const name = belegName(beleg)
    return (
      <>
        <Button
          ref={(element) => {
            if (element) pruefenKnoepfe.current.set(beleg.id, element)
            else pruefenKnoepfe.current.delete(beleg.id)
          }}
          size={size}
          aria-label={`Prüfen: ${name}`}
          onClick={() => onPruefen(beleg)}
        >
          Prüfen
        </Button>
        <Button size={size} variant="ghost" disabled={beschaeftigt} aria-label={`Verwerfen: ${name}`} onClick={() => void wegwerfen(beleg)}>
          Verwerfen
        </Button>
        <BelegLoeschen mandantId={mandantId} beleg={beleg} knopf={{ size, label: `Löschen: ${name}` }} disabled={beschaeftigt} onGeloescht={geloescht} />
      </>
    )
  }

  const columns: Column<Beleg>[] = [
    { key: 'vorschau', header: <span className="sr-only">Vorschau</span>, cell: (beleg) => <Vorschau mandantId={mandantId} beleg={beleg} /> },
    {
      key: 'beleg',
      header: 'Beleg',
      cell: (beleg) => (
        <span className="grid min-w-0 gap-0.5">
          <span className="font-semibold [overflow-wrap:anywhere]">{belegName(beleg)}</span>
          {/* A Beleg from the mailbox names its mail; long addresses and subjects wrap. */}
          <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{belegHerkunft(beleg)}</span>
          <PostfachHinweis beleg={beleg} />
        </span>
      ),
    },
    { key: 'erkannt', header: 'Laut Belegerkennung', cell: (beleg) => <ErkanntPartner beleg={beleg} /> },
    { key: 'betrag', header: 'Betrag', align: 'right', cell: (beleg) => (beleg.erkannt?.brutto != null ? <Amount value={beleg.erkannt.brutto} /> : <Leer />) },
    {
      key: 'aktionen',
      header: <span className="sr-only">Aktionen</span>,
      cell: (beleg) => <span className="flex flex-wrap justify-end gap-1.5">{aktionen(beleg, 'sm')}</span>,
    },
  ]

  return (
    <section aria-labelledby="belege-wartend" className="mt-8 grid gap-4">
      <div className="grid gap-1">
        <h2
          id="belege-wartend"
          ref={headingRef}
          tabIndex={-1}
          className="scroll-mt-24"
        >
          Noch nicht gebucht <span className="text-ink-muted tabular-nums">({belege.length})</span>
        </h2>
        <p className="max-w-prose text-ink-muted">
          Partner, Datum und Betrag stammen aus der Belegerkennung, soweit der Beleg gelesen wurde. Was davon stimmt, zeigt erst das Prüfen.
        </p>
      </div>

      {breit ? (
        <DataTable columns={columns} rows={[...belege]} rowKey={(beleg) => beleg.id} caption="Belege, die noch nicht gebucht sind, die ältesten zuerst" />
      ) : (
        <ul aria-label="Belege, die noch nicht gebucht sind" className="grid gap-3 sm:grid-cols-2">
          {belege.map((beleg) => (
            <li key={beleg.id} className="grid content-start gap-3 rounded-card border border-line bg-surface px-4 py-4">
              <div className="flex min-w-0 items-start gap-3">
                <Vorschau mandantId={mandantId} beleg={beleg} />
                <span className="grid min-w-0 gap-0.5">
                  <span className="font-semibold [overflow-wrap:anywhere]">{belegName(beleg)}</span>
                  <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{belegHerkunft(beleg)}</span>
                  <PostfachHinweis beleg={beleg} />
                </span>
              </div>
              <ErkanntKurz beleg={beleg} />
              {/* „Prüfen“ takes the whole width, the two quieter ones share the row below. */}
              <div className="grid grid-cols-2 gap-2 [&>button:first-child]:col-span-2">{aktionen(beleg, 'md')}</div>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function Leer() {
  return (
    <span className="text-ink-faint">
      <span aria-hidden="true">–</span>
      <span className="sr-only">nicht erkannt</span>
    </span>
  )
}

const artText = { Einnahme: 'Einnahme', Ausgabe: 'Ausgabe' } as const

/** The server's hint that a Beleg from the mailbox may belong to another Mandant, as one quiet line; the actions are in „Prüfen“. */
function PostfachHinweis({ beleg }: { beleg: Beleg }) {
  const hinweis = beleg.postfach?.hinweis
  return hinweis ? <span className="text-sm text-warning [overflow-wrap:anywhere]">{hinweis}</span> : null
}

/** The partner the recognition found or read, with the kind; or that the Beleg was not read. */
function ErkanntPartner({ beleg }: { beleg: Beleg }) {
  const erkannt = beleg.erkannt
  if (!erkannt) return <span className="text-ink-muted">Nicht gelesen</span>
  return (
    <span className="grid min-w-0 gap-0.5">
      {erkannt.partnerName ? <span className="[overflow-wrap:anywhere]">{erkannt.partnerName}</span> : <span className="text-ink-muted">Partner nicht erkannt</span>}
      {erkannt.art || erkannt.belegnummer || erkannt.belegdatum ? (
        <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
          {[
            erkannt.art ? artText[erkannt.art] : null,
            erkannt.belegnummer ? `Nr. ${erkannt.belegnummer}` : null,
            erkannt.belegdatum ? `vom ${formatDate(erkannt.belegdatum)}` : null,
          ]
            .filter(Boolean)
            .join(' · ')}
        </span>
      ) : null}
    </span>
  )
}

/** On a phone card: what was read, in two lines, the amount at the right. */
function ErkanntKurz({ beleg }: { beleg: Beleg }) {
  const erkannt = beleg.erkannt
  if (!erkannt) return <p className="text-[0.9375rem] text-ink-muted">Noch nicht gelesen – Partner und Betrag zeigt das Original.</p>
  const datum = erkannt.belegdatum ? `vom ${formatDate(erkannt.belegdatum)}` : null
  return (
    <div className="flex items-start justify-between gap-4 rounded-control bg-sunken px-3 py-2 text-[0.9375rem]">
      <span className="grid min-w-0 gap-0.5">
        <span className="text-sm text-ink-muted">Laut Erkennung</span>
        <span className="[overflow-wrap:anywhere]">{erkannt.partnerName ?? 'Partner nicht erkannt'}</span>
        {datum || erkannt.belegnummer ? (
          <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">{[erkannt.belegnummer ? `Nr. ${erkannt.belegnummer}` : null, datum].filter(Boolean).join(' · ')}</span>
        ) : null}
      </span>
      {erkannt.brutto != null ? <Amount value={erkannt.brutto} className="shrink-0 pt-5" /> : null}
    </div>
  )
}

/** A small picture of a photo (loaded only when it comes into view), or the sign of a PDF. */
function Vorschau({ mandantId, beleg }: { mandantId: string; beleg: Beleg }) {
  const [fehler, setFehler] = useState(false)
  const rahmen = 'grid size-14 shrink-0 place-items-center overflow-hidden rounded-control border border-line bg-sunken text-ink-muted'
  if (istBild(beleg) && !fehler) {
    return (
      <span className={rahmen}>
        <img src={belegDateiUrl(mandantId, beleg.id)} alt="" loading="lazy" decoding="async" onError={() => setFehler(true)} className="size-full object-contain" />
      </span>
    )
  }
  const Icon = istBild(beleg) ? ImageIcon : FileText
  return (
    <span className={rahmen}>
      <Icon aria-hidden="true" className="size-6" />
    </span>
  )
}
