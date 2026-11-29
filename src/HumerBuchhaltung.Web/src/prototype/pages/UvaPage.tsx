import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { Check } from 'lucide-react'
import { useRef, useState, type ComponentProps, type ReactNode } from 'react'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { Button } from '../../ui/Button.tsx'
import { EmptyState, Loading, Notice } from '../../ui/Feedback.tsx'
import { Stat } from '../../ui/Figures.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { PageHeader, Section } from '../../ui/Layout.tsx'
import { Segmented } from '../../ui/Segmented.tsx'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { EinzelpostenDialog } from '../components/EinzelpostenDialog.tsx'
import { PrototypeNotice } from '../components/PrototypeNotice.tsx'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { heute } from '../heute.ts'
import type { Einzelposten, Meldezeitraum, UvaAuswertung, UvaKennzahl } from '../model.ts'
import { belegpruefungQuery, eingangQuery, meldezeitraeumeQuery, offenePunkteQuery, useDatenstand, uvaQuery } from '../queries.ts'
import { prototypRoutes } from '../routes.ts'
import { KennzahlListe, type KennzahlTeil } from './uva/KennzahlListe.tsx'
import { Melden } from './uva/Melden.tsx'
import { NochOffen } from './uva/NochOffen.tsx'
import { belegeImZeitraum, faelligkeit, lageVon, postenImZeitraum, standardZeitraum, vorgaengeImZeitraum, type Lage } from './uva/uva.ts'

/**
 * The UVA of a quarter as an aid for filling in form U 30 in FinanzOnline: nothing is sent from
 * here. From top to bottom: the quarter, the result, what does not count yet, the figures to
 * type off in the order of the form, and at the end marking the quarter as reported.
 */
export function UvaPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = useNavigate()
  const { zeitraum: gewuenscht } = prototypRoutes.uva.useSearch()
  const zeitraeume = useQuery(meldezeitraeumeQuery(mandantId, jahr))
  const datenstand = useDatenstand()

  // A period of another year in the address (after switching the year) gives way to the default.
  const gewaehlt = zeitraeume.data ? (zeitraeume.data.find((zeitraum) => zeitraum.id === gewuenscht) ?? standardZeitraum(zeitraeume.data, heute)) : undefined

  return (
    <>
      <PrototypeNotice />
      <PageHeader
        title="UVA"
        lead="Umsatzsteuervoranmeldung (Formular U 30) je Quartal. Hier stehen die Werte zum Abtippen in FinanzOnline, in der Reihenfolge des Formulars; abgeschickt wird dort."
      />

      {zeitraeume.isPending ? (
        <Loading className="mt-8">Quartale werden geladen …</Loading>
      ) : zeitraeume.error ? (
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">{zeitraeume.error.message}</Notice>
          <Button onClick={() => void zeitraeume.refetch()}>Erneut versuchen</Button>
        </div>
      ) : !gewaehlt ? (
        <div className="mt-8">
          <EmptyState title={`Für ${jahr} gibt es keine Meldezeiträume`}>Im Entwurf sind nur für 2026 Buchungen erfunden. Das Jahr lässt sich oben rechts wechseln.</EmptyState>
        </div>
      ) : (
        <>
          <Segmented
            className="mt-8"
            label={`Quartal ${jahr}`}
            hideLabel
            value={gewaehlt.id}
            onValueChange={(id) => void navigate({ to: '/m/$mandantId/uva', params: { mandantId }, search: { zeitraum: id }, replace: true })}
            options={zeitraeume.data.map((zeitraum) => ({
              value: zeitraum.id,
              label: (
                <>
                  <span className="sm:hidden">Q{zeitraum.quartal}</span>
                  <span className="max-sm:hidden">{zeitraum.quartal}. Quartal</span>
                  {zeitraum.status === 'Gemeldet' ? <Check aria-hidden="true" className="size-4 text-ink-muted" /> : null}
                  <span className="sr-only">{zeitraum.status === 'Gemeldet' ? ', gemeldet' : ', offen'}</span>
                </>
              ),
            }))}
          />
          {/* The ticks belong to the data they were made on: a reset of the data drops them. */}
          <Quartal key={datenstand ?? 0} zeitraum={gewaehlt} />
        </>
      )}
    </>
  )
}

interface PostenAnsicht {
  title: string
  description: string
  posten: readonly Einzelposten[]
}

/** Everything about the chosen quarter. Stays mounted while switching, so that ticks are kept per quarter. */
function Quartal({ zeitraum: ausListe }: { zeitraum: Meldezeitraum }) {
  const mandantId = useMandantId()
  const uva = useQuery(uvaQuery(mandantId, ausListe.id))
  const eingang = useQuery(eingangQuery(mandantId))
  const belege = useQuery(belegpruefungQuery(mandantId))
  const offenePunkte = useQuery(offenePunkteQuery(mandantId, ausListe.jahr))

  const [eingetragen, setEingetragen] = useState<Record<string, ReadonlySet<string>>>({})
  const [postenAnsicht, setPostenAnsicht] = useState<PostenAnsicht | null>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  const meldenRef = useRef<HTMLButtonElement>(null)
  const fokusDanach = useFokusDanach()

  // Once loaded, the period as the UVA reports it; before that, as the list of quarters has it.
  const zeitraum = uva.data?.meldezeitraum.id === ausListe.id ? uva.data.meldezeitraum : ausListe
  const lage = lageVon(zeitraum, heute)
  const gemeldet = zeitraum.status === 'Gemeldet'
  const frist = faelligkeit(zeitraum, heute)

  const vorgaenge = eingang.data ? vorgaengeImZeitraum(eingang.data, zeitraum).length : 0
  const offeneBelege = belege.data ? belegeImZeitraum(belege.data, zeitraum).length : 0
  const ohneBeleg = offenePunkte.data ? postenImZeitraum(offenePunkte.data.ohneBeleg, zeitraum) : []

  function zeigeKennzahl(kennzahl: UvaKennzahl, teil: KennzahlTeil) {
    if (teil === 'steuer') {
      setPostenAnsicht({
        title: `Steuer zu KZ ${kennzahl.nummer}, ${zeitraum.bezeichnung}`,
        description: `Die Umsatzsteuer auf die Einnahmen der Kennzahl ${kennzahl.nummer}, wie sie auf den Belegen steht. Ein Posten öffnet seine Buchung.`,
        posten: kennzahl.steuerPosten ?? [],
      })
      return
    }
    const steuer = kennzahl.steuer ? ` Die Steuer daneben, ${formatEuro(kennzahl.steuer)}, ist die Umsatzsteuer auf diese Posten.` : ''
    setPostenAnsicht({
      title: `KZ ${kennzahl.nummer} – ${kennzahl.label}, ${zeitraum.bezeichnung}`,
      description: `${kennzahl.erklaerung}${steuer} Ein Posten öffnet seine Buchung.`,
      posten: kennzahl.posten,
    })
  }

  return (
    <div className="max-w-3xl">
      <div className="mt-6">
        <h2 ref={headingRef} tabIndex={-1}>
          {zeitraum.bezeichnung}
        </h2>
        <p className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1 text-ink-muted">
          <StatusBadge status={zeitraum.status} />
          <span className="tabular-nums">
            {formatDate(zeitraum.von)} bis {formatDate(zeitraum.bis)}
          </span>
          {gemeldet ? (
            <span>gemeldet am {formatDate(zeitraum.gemeldetAm ?? zeitraum.bis)}</span>
          ) : (
            <span className={frist.warnen ? 'font-semibold text-warning' : undefined}>{frist.text}</span>
          )}
        </p>
      </div>

      {uva.isPending ? (
        <Loading className="mt-8">Werte werden berechnet …</Loading>
      ) : uva.error ? (
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">{uva.error.message}</Notice>
          <Button onClick={() => void uva.refetch()}>Erneut versuchen</Button>
        </div>
      ) : (
        <Auswertung
          auswertung={uva.data}
          lage={lage}
          onOpen={zeigeKennzahl}
          nochOffen={
            <NochOffen
              gemeldet={gemeldet}
              vorgaenge={vorgaenge}
              belege={offeneBelege}
              ohneBeleg={ohneBeleg}
              fehler={Boolean(eingang.error || belege.error || offenePunkte.error)}
              onOhneBeleg={() =>
                setPostenAnsicht({
                  title: `Buchungen ohne Beleg, ${zeitraum.bezeichnung}`,
                  description: 'Sie zählen in der UVA mit; der Beleg dazu fehlt noch. Ein Posten öffnet seine Buchung, dort lässt sich der Beleg anfügen.',
                  posten: ohneBeleg,
                })
              }
            />
          }
          abhaken={
            gemeldet || lage === 'kommend'
              ? undefined
              : {
                  eingetragen: eingetragen[zeitraum.id] ?? new Set(),
                  onChange: (next) => setEingetragen((current) => ({ ...current, [zeitraum.id]: next })),
                  // Only towards the main action: in a running quarter marking is not the next step.
                  onFertig: () => {
                    if (lage === 'abgeschlossen') meldenRef.current?.focus()
                  },
                }
          }
          melden={
            <Melden
              zeitraum={zeitraum}
              lage={lage}
              ergebnis={uva.data.ergebnis}
              wartend={{ vorgaenge, belege: offeneBelege }}
              buttonRef={meldenRef}
              // The button that had the focus is gone; the heading with the new state takes it.
              onGemeldet={() => fokusDanach(() => headingRef.current?.focus())}
            />
          }
        />
      )}

      {postenAnsicht ? (
        <EinzelpostenDialog title={postenAnsicht.title} description={postenAnsicht.description} posten={postenAnsicht.posten} onClose={() => setPostenAnsicht(null)} />
      ) : null}
    </div>
  )
}

function Auswertung({
  auswertung,
  lage,
  onOpen,
  nochOffen,
  abhaken,
  melden,
}: {
  auswertung: UvaAuswertung
  lage: Lage
  onOpen: (kennzahl: UvaKennzahl, teil: KennzahlTeil) => void
  nochOffen: ReactNode
  abhaken: ComponentProps<typeof KennzahlListe>['abhaken']
  melden: ReactNode
}) {
  const mandantId = useMandantId()
  const { meldezeitraum: zeitraum, ergebnis, kennzahlen } = auswertung
  const gemeldet = zeitraum.status === 'Gemeldet'
  const leer = kennzahlen.every((kennzahl) => kennzahl.posten.length === 0)
  const kz095 = kennzahlen.find((kennzahl) => kennzahl.nummer === '095')

  const bedeutung =
    ergebnis.betrag === 0
      ? 'Weder ist etwas zu zahlen, noch kommt etwas zurück.'
      : ergebnis.art === 'Guthaben'
        ? 'Bekommt die Firma vom Finanzamt zurück; zu zahlen ist nichts.'
        : gemeldet
          ? `War bis ${formatDate(zeitraum.faelligAm)} an das Finanzamt zu zahlen.`
          : `Ist bis ${formatDate(zeitraum.faelligAm)} an das Finanzamt zu überweisen.`
  const stand = lage === 'laufend' && !gemeldet ? ` Stand heute – bis ${formatDate(zeitraum.bis)} kann noch etwas dazukommen.` : ''

  const buchungsliste = (
    <Link to="/m/$mandantId/buchungen" params={{ mandantId }} search={{ zeitraum: zeitraum.id }}>
      Alle Buchungen dieses Quartals in der Buchungsliste
    </Link>
  )

  return (
    <>
      {leer ? (
        <div className="mt-6">
          <EmptyState title="In diesem Quartal ist nichts gebucht">
            Sobald Einnahmen oder Ausgaben mit Datum in diesem Quartal gebucht sind, stehen hier die Werte zum Eintragen.
          </EmptyState>
        </div>
      ) : (
        <Stat
          className="mt-6"
          size="lg"
          label={ergebnis.betrag === 0 ? 'Ergebnis' : ergebnis.art}
          amount={ergebnis.betrag}
          tone={ergebnis.art === 'Guthaben' && ergebnis.betrag > 0 ? 'accent' : 'neutral'}
          sub={`${bedeutung}${stand}`}
          onOpen={kz095 ? () => onOpen(kz095, 'betrag') : undefined}
          openHint="Zusammensetzung anzeigen"
        />
      )}

      {nochOffen}

      {leer ? null : (
        <Section
          title={gemeldet ? 'Gemeldete Werte' : 'In FinanzOnline eintragen'}
          lead={
            <>
              {gemeldet ? 'So wurden sie gemeldet, ' : 'Von oben nach unten, '}
              in der Reihenfolge des Formulars U 30. KZ ist die Kennzahl, die Nummer des Feldes dort. Jeder Betrag zeigt die Posten dahinter.
            </>
          }
        >
          <KennzahlListe kennzahlen={kennzahlen} abhaken={abhaken} onOpen={onOpen} />
          <p className="mt-4">{buchungsliste}</p>
        </Section>
      )}

      {leer ? <p className="mt-4">{buchungsliste}</p> : null}

      {melden}
    </>
  )
}
