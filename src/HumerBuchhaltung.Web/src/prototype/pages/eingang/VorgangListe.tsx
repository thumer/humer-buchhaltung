import { TriangleAlert } from 'lucide-react'
import { useRef, type RefObject } from 'react'
import type { VorschlagView } from '../../../api/vorschlaege.ts'
import { BottomBar } from '../../../ui/BottomBar.tsx'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { Badge, Notice } from '../../../ui/Feedback.tsx'
import { CheckField } from '../../../ui/Field.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable, type Column } from '../../../ui/Table.tsx'
import { brauchtBlick, bruttoVon, herkuenfte, hinweisTexte, korrekturSchema, titelVon, type Fehler, type Korrektur } from './vorgang.ts'

/**
 * All waiting Vorschläge in two groups: those with nothing to look at, and those that need a look.
 * Rows open with Enter or a click; Space or the boxes select several to act on together.
 */
export function VorgangListe({
  order,
  korrekturen,
  aktuellId,
  breit,
  auswahl,
  mitBlick,
  fehler,
  laufend,
  headingRef,
  onAuswahl,
  onMitBlick,
  onOeffnen,
  onBestaetigen,
  onAblehnen,
  onEntscheiden,
}: {
  order: readonly VorschlagView[]
  korrekturen: Readonly<Record<string, Korrektur>>
  /** The Vorschlag shown above the list. */
  aktuellId?: string
  breit: boolean
  auswahl: ReadonlySet<string>
  /** Whether the person chose to confirm selected Vorschläge with hints as well. */
  mitBlick: boolean
  fehler?: Fehler
  laufend?: 'bestaetigen' | 'ablehnen'
  headingRef: RefObject<HTMLHeadingElement | null>
  onAuswahl: (auswahl: Set<string>) => void
  onMitBlick: (mitBlick: boolean) => void
  onOeffnen: (vorschlag: VorschlagView) => void
  onBestaetigen: (ids: string[]) => void
  onAblehnen: (ids: string[]) => void
  /** After a stop „schon gebucht“ of the selection, once its decision was closed without a choice: opens it again. */
  onEntscheiden: () => void
}) {
  const ohneBlick = order.filter((vorschlag) => !brauchtBlick(vorschlag))
  const ansehen = order.filter(brauchtBlick)
  const ausgewaehlt = order.filter((vorschlag) => auswahl.has(vorschlag.buchung.id))
  const mitHinweis = ausgewaehlt.filter(brauchtBlick)
  const zuBestaetigen = mitBlick ? ausgewaehlt : ausgewaehlt.filter((vorschlag) => !brauchtBlick(vorschlag))
  // With several at once the server names every Vorschlag it refused; offer to leave them out.
  const abgelehnte = fehler ? ausgewaehlt.filter((vorschlag) => fehler.vorschlagIds.includes(vorschlag.buchung.id)) : []
  const beschaeftigt = laufend !== undefined
  const bestaetigenButton = useRef<HTMLButtonElement>(null)

  const columns: Column<VorschlagView>[] = [
    {
      key: 'vorschlag',
      header: 'Vorschlag',
      cell: (vorschlag) => {
        const buchung = vorschlag.buchung
        return (
          <span className="grid gap-1">
            <span className="font-semibold [overflow-wrap:anywhere]">{titelVon(vorschlag)}</span>
            <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
              {buchung.partnerName} · {buchung.belegnummer} · {herkuenfte[buchung.herkunft].kurz}
              <span className="sm:hidden"> · {formatDate(gezeigt(vorschlag, korrekturen).datum)}</span>
            </span>
            {hinweisTexte(vorschlag).map((hinweis) => (
              <span key={hinweis} className="flex gap-1.5 text-sm text-warning">
                <TriangleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
                {hinweis}
              </span>
            ))}
            {korrekturen[buchung.id] ? (
              <span className="flex flex-wrap gap-2">
                <Badge>Korrigiert</Badge>
              </span>
            ) : null}
          </span>
        )
      },
    },
    { key: 'datum', header: 'Belegdatum', hideOnPhone: true, cell: (vorschlag) => formatDate(gezeigt(vorschlag, korrekturen).datum) },
    {
      key: 'betrag',
      header: 'Betrag',
      align: 'right',
      cell: (vorschlag) => (
        <span className="grid justify-items-end">
          <Amount value={gezeigt(vorschlag, korrekturen).brutto} className="font-semibold" />
          <span className="text-sm text-ink-muted">{vorschlag.buchung.art}</span>
        </span>
      ),
    },
  ]

  const tabelle = (rows: VorschlagView[], caption: string) => (
    <DataTable
      caption={caption}
      columns={columns}
      rows={rows}
      rowKey={(vorschlag) => vorschlag.buchung.id}
      current={aktuellId}
      onOpen={onOeffnen}
      selection={{ selected: auswahl, onSelectedChange: onAuswahl, rowLabel: titelVon }}
    />
  )

  const auswahlLeiste = (
    <div className="grid gap-3">
      <p className="font-semibold">{ausgewaehlt.length === 1 ? '1 Vorschlag ausgewählt' : `${ausgewaehlt.length} Vorschläge ausgewählt`}</p>

      {mitHinweis.length > 0 ? (
        <div className="grid gap-2 rounded-control bg-warning-soft px-3.5 py-3">
          <p>{mitHinweis.length === 1 ? 'Einer davon braucht einen Blick:' : `${mitHinweis.length} davon brauchen einen Blick:`}</p>
          <ul className="grid gap-1.5 pl-5 [list-style:disc]">
            {mitHinweis.map((vorschlag) => (
              <li key={vorschlag.buchung.id}>
                <span className="font-semibold">{titelVon(vorschlag)}</span>: {hinweisTexte(vorschlag).join(' ')}{' '}
                <TextButton onClick={() => onOeffnen(vorschlag)}>Ansehen</TextButton>
              </li>
            ))}
          </ul>
          <CheckField
            label={mitHinweis.length === 1 ? 'Hinweis gelesen – diesen auch bestätigen' : 'Hinweise gelesen – diese auch bestätigen'}
            checked={mitBlick}
            onChange={(event) => onMitBlick(event.target.checked)}
          />
        </div>
      ) : null}

      {fehler ? (
        <Notice kind="error">
          <span className="block font-semibold">Nichts gebucht.</span>
          <span className="block">{fehler.message}</span>
          {fehler.details.map((detail) => (
            <span key={detail} className="block">
              {detail}
            </span>
          ))}
          {fehler.doppelt ? (
            <TextButton data-entscheiden className="mr-4" onClick={onEntscheiden}>
              Vergleichen und entscheiden
            </TextButton>
          ) : null}
          {abgelehnte.length > 0 ? (
            <TextButton
              onClick={() => {
                const next = new Set(auswahl)
                abgelehnte.forEach((vorschlag) => next.delete(vorschlag.buchung.id))
                onAuswahl(next)
                // The button disappears with the refusal; the way on is confirming the rest.
                bestaetigenButton.current?.focus()
              }}
            >
              {abgelehnte.length === 1 ? `„${titelVon(abgelehnte[0]!)}“ abwählen` : `Diese ${abgelehnte.length} abwählen`}
            </TextButton>
          ) : null}
        </Notice>
      ) : null}

      <div className={cx('flex flex-wrap items-center gap-2', !breit && 'grid grid-cols-2')}>
        <Button
          ref={bestaetigenButton}
          variant={breit ? 'secondary' : 'primary'}
          disabled={zuBestaetigen.length === 0 || beschaeftigt}
          onClick={() => onBestaetigen(zuBestaetigen.map((vorschlag) => vorschlag.buchung.id))}
        >
          {laufend === 'bestaetigen' ? 'Wird gebucht …' : zuBestaetigen.length > 0 ? `${zuBestaetigen.length} bestätigen` : 'Bestätigen'}
        </Button>
        <Button disabled={beschaeftigt} onClick={() => onAblehnen(ausgewaehlt.map((vorschlag) => vorschlag.buchung.id))} className={cx(!breit && '-order-1')}>
          {laufend === 'ablehnen' ? 'Wird abgelehnt …' : `${ausgewaehlt.length} ablehnen`}
        </Button>
        <TextButton
          onClick={() => {
            onAuswahl(new Set())
            // The whole selection bar goes away; the focus goes back to the list.
            headingRef.current?.focus()
          }}
          className={cx(breit ? 'ml-2' : 'col-span-2 justify-self-center py-1')}
        >
          Auswahl aufheben
        </TextButton>
      </div>
      {mitHinweis.length > 0 && !mitBlick && zuBestaetigen.length > 0 ? (
        <p className="text-sm text-ink-muted">Bestätigt werden nur die ohne Hinweis; die anderen bleiben offen.</p>
      ) : null}
    </div>
  )

  return (
    <section aria-labelledby="eingang-liste">
      <h2 id="eingang-liste" ref={headingRef} tabIndex={-1} className="scroll-mt-24">
        Alle wartenden Vorschläge
      </h2>
      <p className="mt-1 max-w-prose text-ink-muted">
        {breit
          ? 'Mit Enter oder einem Klick öffnen. Mehrere gleichzeitig erledigen: mit der Leertaste oder dem Kästchen auswählen.'
          : 'Antippen zum Ansehen. Mehrere gleichzeitig erledigen: die Kästchen antippen.'}
      </p>

      {ausgewaehlt.length > 0 && breit ? (
        <div role="region" aria-label="Auswahl" className="mt-5 rounded-card border border-line-strong bg-surface px-5 py-4">
          {auswahlLeiste}
        </div>
      ) : null}

      {ohneBlick.length > 0 ? (
        <div className="mt-6">
          <h3>Nichts aufgefallen</h3>
          <p className="mt-1 mb-3 text-sm text-ink-muted">Vollständig und im offenen Zeitraum, kein ähnlicher Beleg gebucht. Diese lassen sich auch gemeinsam bestätigen.</p>
          {tabelle(ohneBlick, 'Vorschläge ohne Hinweis')}
        </div>
      ) : null}
      {ansehen.length > 0 ? (
        <div className="mt-8">
          <h3>Bitte ansehen</h3>
          <p className="mt-1 mb-3 text-sm text-ink-muted">Hier ist etwas aufgefallen: ein ähnlicher Beleg, ein gemeldeter Zeitraum oder eine Angabe, die so nicht gebucht wird. Am besten einzeln öffnen.</p>
          {tabelle(ansehen, 'Vorschläge, die einen Blick brauchen')}
        </div>
      ) : null}

      {ausgewaehlt.length > 0 && !breit ? <BottomBar label="Auswahl">{auswahlLeiste}</BottomBar> : null}
    </section>
  )
}

/** Date and gross total as the list shows them: with the correction once it is complete. */
function gezeigt(vorschlag: VorschlagView, korrekturen: Readonly<Record<string, Korrektur>>): { datum: string; brutto: number } {
  const korrektur = korrekturen[vorschlag.buchung.id]
  const geprueft = korrektur ? korrekturSchema.safeParse(korrektur) : undefined
  return geprueft?.success
    ? { datum: geprueft.data.belegdatum, brutto: bruttoVon(geprueft.data.positionen) }
    : { datum: vorschlag.buchung.belegdatum, brutto: bruttoVon(vorschlag.buchung.positionen) }
}
