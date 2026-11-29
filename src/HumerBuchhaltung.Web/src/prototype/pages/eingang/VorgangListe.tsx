import { TriangleAlert } from 'lucide-react'
import { useRef, type RefObject } from 'react'
import { Button, TextButton } from '../../../ui/Button.tsx'
import { cx } from '../../../ui/cx.ts'
import { Badge, Notice } from '../../../ui/Feedback.tsx'
import { CheckField } from '../../../ui/Field.tsx'
import { formatDate } from '../../../ui/format.ts'
import { Amount } from '../../../ui/Layout.tsx'
import { DataTable, type Column } from '../../../ui/Table.tsx'
import { SicherheitBadge } from '../../components/StatusBadge.tsx'
import type { Eingangsvorgang, PrototypStammdaten, Sicherheit } from '../../model.ts'
import { brauchtBlick, eingabeMitKorrektur, quellen, summeEingabe, type Fehler, type Korrektur } from './vorgang.ts'

const unsicher: Record<Sicherheit, string> = {
  Hoch: '',
  Mittel: 'Die Erkennung war sich nicht ganz sicher.',
  Niedrig: 'Die Erkennung war unsicher.',
}

/**
 * All waiting Vorgänge in two groups: what was recognised surely, and what needs a look.
 * Rows open with Enter or a click; Space or the boxes select several to act on together.
 */
export function VorgangListe({
  order,
  stammdaten,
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
}: {
  order: readonly Eingangsvorgang[]
  stammdaten: PrototypStammdaten
  korrekturen: Readonly<Record<string, Korrektur>>
  /** The Vorgang shown above the list. */
  aktuellId?: string
  breit: boolean
  auswahl: ReadonlySet<string>
  /** Whether the person chose to confirm selected Vorgänge with hints as well. */
  mitBlick: boolean
  fehler?: Fehler
  laufend?: 'bestaetigen' | 'ablehnen'
  headingRef: RefObject<HTMLHeadingElement | null>
  onAuswahl: (auswahl: Set<string>) => void
  onMitBlick: (mitBlick: boolean) => void
  onOeffnen: (vorgang: Eingangsvorgang) => void
  onBestaetigen: (ids: string[]) => void
  onAblehnen: (ids: string[]) => void
}) {
  const sicher = order.filter((vorgang) => !brauchtBlick(vorgang))
  const ansehen = order.filter(brauchtBlick)
  const ausgewaehlt = order.filter((vorgang) => auswahl.has(vorgang.id))
  const mitHinweis = ausgewaehlt.filter(brauchtBlick)
  const zuBestaetigen = mitBlick ? ausgewaehlt : ausgewaehlt.filter((vorgang) => !brauchtBlick(vorgang))
  // With several at once the store names the Vorgang it refused; offer to leave that one out.
  const abgelehnterVorgang = fehler ? ausgewaehlt.find((vorgang) => fehler.message.includes(`„${vorgang.titel}“`)) : undefined
  const beschaeftigt = laufend !== undefined
  const bestaetigenButton = useRef<HTMLButtonElement>(null)

  const columns: Column<Eingangsvorgang>[] = [
    {
      key: 'vorgang',
      header: 'Vorgang',
      cell: (vorgang) => {
        const eingabe = gezeigteEingabe(vorgang, korrekturen)
        const partner = stammdaten.partner.find((entry) => entry.id === eingabe.partnerId)
        return (
          <span className="grid gap-1">
            <span className="font-semibold [overflow-wrap:anywhere]">{vorgang.titel}</span>
            <span className="text-sm text-ink-muted [overflow-wrap:anywhere]">
              {partner?.name ?? 'Partner noch nicht erkannt'} · {quellen[vorgang.quelle].kurz}
              <span className="sm:hidden"> · {formatDate(eingabe.belegdatum)}</span>
            </span>
            {vorgang.hinweise.map((hinweis) => (
              <span key={hinweis} className="flex gap-1.5 text-sm text-warning">
                <TriangleAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
                {hinweis}
              </span>
            ))}
            <span className="flex flex-wrap gap-2">
              <SicherheitBadge sicherheit={vorgang.sicherheit} />
              {korrekturen[vorgang.id] ? <Badge>Korrigiert</Badge> : null}
            </span>
          </span>
        )
      },
    },
    { key: 'datum', header: 'Belegdatum', hideOnPhone: true, cell: (vorgang) => formatDate(gezeigteEingabe(vorgang, korrekturen).belegdatum) },
    {
      key: 'betrag',
      header: 'Betrag',
      align: 'right',
      cell: (vorgang) => {
        const eingabe = gezeigteEingabe(vorgang, korrekturen)
        return (
          <span className="grid justify-items-end">
            <Amount value={summeEingabe(eingabe).brutto} className="font-semibold" />
            <span className="text-sm text-ink-muted">{eingabe.art}</span>
          </span>
        )
      },
    },
  ]

  const tabelle = (rows: Eingangsvorgang[], caption: string) => (
    <DataTable
      caption={caption}
      columns={columns}
      rows={rows}
      rowKey={(vorgang) => vorgang.id}
      current={aktuellId}
      onOpen={onOeffnen}
      selection={{ selected: auswahl, onSelectedChange: onAuswahl, rowLabel: (vorgang) => vorgang.titel }}
    />
  )

  return (
    <section aria-labelledby="eingang-liste" className={cx(!breit && ausgewaehlt.length > 0 && 'pb-72')}>
      <h2 id="eingang-liste" ref={headingRef} tabIndex={-1} className="scroll-mt-24">
        Alle wartenden Vorgänge
      </h2>
      <p className="mt-1 max-w-prose text-ink-muted">
        {breit
          ? 'Mit Enter oder einem Klick öffnen. Mehrere gleichzeitig erledigen: mit der Leertaste oder dem Kästchen auswählen.'
          : 'Antippen zum Ansehen. Mehrere gleichzeitig erledigen: die Kästchen antippen.'}
      </p>

      {ausgewaehlt.length > 0 ? (
        <div
          role="region"
          aria-label="Auswahl"
          className={cx(
            breit
              ? 'mt-5 rounded-card border border-line-strong bg-surface px-5 py-4'
              : 'fixed inset-x-0 bottom-0 z-20 max-h-[70dvh] overflow-y-auto border-t border-line bg-surface px-4 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] shadow-xl',
          )}
        >
          <div className="mx-auto grid max-w-3xl gap-3">
            <p className="font-semibold">{ausgewaehlt.length === 1 ? '1 Vorgang ausgewählt' : `${ausgewaehlt.length} Vorgänge ausgewählt`}</p>

            {mitHinweis.length > 0 ? (
              <div className="grid gap-2 rounded-control bg-warning-soft px-3.5 py-3">
                <p>{mitHinweis.length === 1 ? 'Einer davon braucht einen Blick:' : `${mitHinweis.length} davon brauchen einen Blick:`}</p>
                <ul className="grid gap-1.5 pl-5 [list-style:disc]">
                  {mitHinweis.map((vorgang) => (
                    <li key={vorgang.id}>
                      <span className="font-semibold">{vorgang.titel}</span>: {vorgang.hinweise.join(' ') || unsicher[vorgang.sicherheit]}{' '}
                      <TextButton onClick={() => onOeffnen(vorgang)}>Ansehen</TextButton>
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
                {abgelehnterVorgang ? (
                  <TextButton
                    onClick={() => {
                      const next = new Set(auswahl)
                      next.delete(abgelehnterVorgang.id)
                      onAuswahl(next)
                      // The button disappears with the refusal; the way on is confirming the rest.
                      bestaetigenButton.current?.focus()
                    }}
                  >
                    „{abgelehnterVorgang.titel}“ abwählen
                  </TextButton>
                ) : null}
              </Notice>
            ) : null}

            <div className={cx('flex flex-wrap items-center gap-2', !breit && 'grid grid-cols-2')}>
              <Button ref={bestaetigenButton} variant={breit ? 'secondary' : 'primary'} disabled={zuBestaetigen.length === 0 || beschaeftigt} onClick={() => onBestaetigen(zuBestaetigen.map((vorgang) => vorgang.id))}>
                {laufend === 'bestaetigen' ? 'Wird gebucht …' : zuBestaetigen.length > 0 ? `${zuBestaetigen.length} bestätigen` : 'Bestätigen'}
              </Button>
              <Button disabled={beschaeftigt} onClick={() => onAblehnen(ausgewaehlt.map((vorgang) => vorgang.id))} className={cx(!breit && '-order-1')}>
                {laufend === 'ablehnen' ? 'Wird abgelehnt …' : `${ausgewaehlt.length} ablehnen`}
              </Button>
              <TextButton
                onClick={() => {
                  onAuswahl(new Set())
                  // The whole selection bar goes away; the focus goes back to the list.
                  headingRef.current?.focus()
                }}
                className={cx(breit ? 'ml-2' : 'col-span-2 justify-self-center py-1')}>
                Auswahl aufheben
              </TextButton>
            </div>
            {mitHinweis.length > 0 && !mitBlick && zuBestaetigen.length > 0 ? (
              <p className="text-sm text-ink-muted">Bestätigt werden nur die ohne Hinweis; die anderen bleiben offen.</p>
            ) : null}
          </div>
        </div>
      ) : null}

      {sicher.length > 0 ? (
        <div className="mt-6">
          <h3>Sicher erkannt</h3>
          <p className="mt-1 mb-3 text-sm text-ink-muted">Alles gelesen, nichts aufgefallen. Diese lassen sich auch gemeinsam bestätigen.</p>
          {tabelle(sicher, 'Sicher erkannte Vorgänge')}
        </div>
      ) : null}
      {ansehen.length > 0 ? (
        <div className="mt-8">
          <h3>Bitte ansehen</h3>
          <p className="mt-1 mb-3 text-sm text-ink-muted">Hier war die Erkennung unsicher oder hat etwas bemerkt. Am besten einzeln öffnen und mit dem Beleg vergleichen.</p>
          {tabelle(ansehen, 'Vorgänge, die einen Blick brauchen')}
        </div>
      ) : null}
    </section>
  )
}

function gezeigteEingabe(vorgang: Eingangsvorgang, korrekturen: Readonly<Record<string, Korrektur>>) {
  const korrektur = korrekturen[vorgang.id]
  return (korrektur && eingabeMitKorrektur(vorgang.vorschlag, korrektur)) || vorgang.vorschlag
}
