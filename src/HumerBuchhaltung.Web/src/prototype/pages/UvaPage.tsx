import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { Check } from 'lucide-react'
import { useRef, useState, type RefObject } from 'react'
import { uvaJahrQuery, uvaQuery, type UvaAuswertung, type UvaErgebnis, type UvaKennzahl, type UvaMeldung, type UvaPosten, type UvaZeitraum } from '../../api/uva.ts'
import { useJahr, useMandantId } from '../../app/mandantContext.ts'
import { JahrAbgeschlossenHinweis } from '../../jahresabschluss/JahrAbgeschlossenHinweis.tsx'
import { Button } from '../../ui/Button.tsx'
import { Disclosure } from '../../ui/Disclosure.tsx'
import { EmptyState, Loading, Notice } from '../../ui/Feedback.tsx'
import { Stat } from '../../ui/Figures.tsx'
import { formatDate, formatEuro } from '../../ui/format.ts'
import { PageHeader, Section } from '../../ui/Layout.tsx'
import { Segmented } from '../../ui/Segmented.tsx'
import { useFokusDanach } from '../buchung/useFokusDanach.ts'
import { EinzelpostenDialog } from '../components/EinzelpostenDialog.tsx'
import { StatusBadge } from '../components/StatusBadge.tsx'
import { prototypRoutes } from '../routes.ts'
import { BerichtigungMelden, Verlauf } from './uva/Berichtigung.tsx'
import { JahrUeberblick } from './uva/Jahr.tsx'
import { KennzahlListe, type Abhaken, type KennzahlTeil } from './uva/KennzahlListe.tsx'
import { Melden } from './uva/Melden.tsx'
import { NochOffen } from './uva/NochOffen.tsx'
import { UnterschiedBuchungen, VergleichTabelle, VergleichZahlen } from './uva/Vergleich.tsx'
import { usePruefungZeile } from '../../pruefung/PruefungStand.tsx'
import { alsEinzelposten, ergebnisText, faelligkeit, kurzLabel, langLabel, standardZeitraum, zeitraumWort } from './uva/uva.ts'

/** The heading of the chosen period; choosing a period in the overview of the year moves the focus there. */
const zeitraumHeadingId = 'uva-zeitraum'

/**
 * The UVA of a quarter or month as an aid for filling in form U 30 in FinanzOnline: nothing is
 * sent from here. From top to bottom: the period, the result, what does not count yet, the
 * figures to type off in the order of the form, and at the end marking the period as reported.
 * A reported period shows what was reported against the books now (docs/AENDERN-STATT-STORNO.md):
 * Buchungen stay changeable until the year is closed, so a difference is no error; it shows per
 * Kennzahl with the Buchungen behind it, the figures for a Berichtigung and marking it. Below the
 * period, the overview of the year. Every figure comes from the server.
 */
export function UvaPage() {
  const mandantId = useMandantId()
  const jahr = useJahr()
  const navigate = useNavigate()
  const { zeitraum: gewuenscht } = prototypRoutes.uva.useSearch()
  const jahrDaten = useQuery(uvaJahrQuery(mandantId, jahr))
  const zeitraeume = jahrDaten.data?.zeitraeume ?? []

  // A period of another year in the address (after switching the year) gives way to the default.
  const gewaehlt = zeitraeume.find((zeitraum) => zeitraum.kennung === gewuenscht) ?? standardZeitraum(zeitraeume)
  const monatlich = zeitraeume[0]?.art === 'Monat'

  return (
    <>
      <PageHeader
        title="UVA"
        lead={`Umsatzsteuervoranmeldung (Formular U 30) je ${monatlich ? 'Monat' : 'Quartal'}. Hier stehen die Werte zum Abtippen in FinanzOnline, in der Reihenfolge des Formulars; abgeschickt wird dort.`}
      />
      <JahrAbgeschlossenHinweis mandantId={mandantId} jahr={jahr} className="mt-6" />

      {jahrDaten.isPending ? (
        <Loading className="mt-8">Meldezeiträume werden geladen …</Loading>
      ) : jahrDaten.error ? (
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">{jahrDaten.error.message}</Notice>
          <Button onClick={() => void jahrDaten.refetch()}>Erneut versuchen</Button>
        </div>
      ) : !gewaehlt ? (
        <div className="mt-8">
          <EmptyState title={`Für ${jahr} ist keine UVA abzugeben`}>
            Laut Steuerprofil meldet dieser Mandant in {jahr} keine Umsatzsteuervoranmeldung. Ob monatlich oder vierteljährlich gemeldet wird, steht im Steuerprofil unter
            Stammdaten.
          </EmptyState>
        </div>
      ) : (
        <>
          <Segmented
            className="mt-8"
            label={`${monatlich ? 'Monat' : 'Quartal'} ${jahr}`}
            hideLabel
            value={gewaehlt.kennung}
            onValueChange={(kennung) => void navigate({ to: '/m/$mandantId/uva', params: { mandantId }, search: { zeitraum: kennung }, replace: true })}
            options={zeitraeume.map((zeitraum) => ({
              value: zeitraum.kennung,
              label: (
                <>
                  <span className="sm:hidden">{kurzLabel(zeitraum)}</span>
                  <span className="max-sm:hidden">{langLabel(zeitraum)}</span>
                  {zeitraum.status !== 'Offen' ? <Check aria-hidden="true" className="size-4 text-ink-muted" /> : null}
                  <span className="sr-only">{zeitraum.status !== 'Offen' ? ', gemeldet' : ', nicht gemeldet'}</span>
                </>
              ),
            }))}
          />
          <Zeitraum zeitraum={gewaehlt} heute={jahrDaten.data.heute} />
          <div className="max-w-3xl">
            <JahrUeberblick
              daten={jahrDaten.data}
              onWaehlen={(kennung) => {
                void navigate({ to: '/m/$mandantId/uva', params: { mandantId }, search: { zeitraum: kennung }, replace: true })
                // The heading of the period takes the focus, which also brings it into view.
                requestAnimationFrame(() => document.getElementById(zeitraumHeadingId)?.focus())
              }}
            />
          </div>
        </>
      )}
    </>
  )
}

interface PostenAnsicht {
  title: string
  description: string
  posten: readonly UvaPosten[]
}

/** Everything about the chosen period. Stays mounted while switching, so that ticks are kept per period. */
function Zeitraum({ zeitraum: ausListe, heute }: { zeitraum: UvaZeitraum; heute: string }) {
  const mandantId = useMandantId()
  const uva = useQuery(uvaQuery(mandantId, ausListe.kennung))

  const [eingetragen, setEingetragen] = useState<Record<string, ReadonlySet<string>>>({})
  const [postenAnsicht, setPostenAnsicht] = useState<PostenAnsicht | null>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  const meldenRef = useRef<HTMLButtonElement>(null)
  const berichtigungRef = useRef<HTMLButtonElement>(null)
  const fokusDanach = useFokusDanach()

  // Once loaded, the period as the UVA reports it; before that, as the list of periods has it.
  const zeitraum = uva.data?.zeitraum.kennung === ausListe.kennung ? uva.data.zeitraum : ausListe
  const gemeldet = zeitraum.status !== 'Offen'
  const erste = uva.data?.meldungen[0]
  const frist = faelligkeit(zeitraum.faelligAm, heute)
  const amKopf = () => fokusDanach(() => headingRef.current?.focus())

  const berichtigungKey = `${zeitraum.kennung}|berichtigung`

  function zeigeKennzahl(kennzahl: UvaKennzahl, teil: KennzahlTeil, wie: string) {
    if (teil === 'steuer') {
      setPostenAnsicht({
        title: `Steuer zu KZ ${kennzahl.nummer}, ${zeitraum.bezeichnung}${wie}`,
        description: `Die Umsatzsteuer auf die Einnahmen der Kennzahl ${kennzahl.nummer}, wie sie auf den Belegen steht. Ein Posten öffnet seine Buchung.`,
        posten: kennzahl.steuerPosten,
      })
      return
    }
    const steuer = kennzahl.steuer ? ` Die Steuer daneben, ${formatEuro(kennzahl.steuer)}, ist die Umsatzsteuer auf diese Posten.` : ''
    setPostenAnsicht({
      title: `KZ ${kennzahl.nummer} – ${kennzahl.label}, ${zeitraum.bezeichnung}${wie}`,
      description: `${kennzahl.erklaerung}${steuer} Ein Posten öffnet seine Buchung.`,
      posten: kennzahl.posten,
    })
  }

  return (
    <div className="max-w-3xl">
      <div className="mt-6">
        <h2 ref={headingRef} id={zeitraumHeadingId} tabIndex={-1}>
          {zeitraum.bezeichnung}
        </h2>
        <p className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1 text-ink-muted">
          <StatusBadge status={gemeldet ? 'Gemeldet' : 'Offen'} />
          <span className="tabular-nums">
            {formatDate(zeitraum.von)} bis {formatDate(zeitraum.bis)}
          </span>
          {gemeldet && zeitraum.gemeldet ? (
            <span>
              gemeldet am {formatDate(erste?.gemeldetAm ?? zeitraum.gemeldet.gemeldetAm)}
              {zeitraum.status === 'Berichtigt' ? `, berichtigt am ${formatDate(zeitraum.gemeldet.gemeldetAm)}` : ''}
            </span>
          ) : zeitraum.vorDerAnwendung ? (
            <span>vor der Anwendung – außerhalb gemeldet, hier nicht fällig</span>
          ) : (
            <span className={frist.warnen ? 'font-semibold text-warning' : undefined}>{frist.text}</span>
          )}
        </p>
      </div>

      {/* Calmly, before the figures: what of the rule set of the year is still provisional (the form of the year not yet
          published), and how a negative figure of the period is reported or that it needs to be clarified. */}
      {[...(uva.data?.vorlaeufig ?? []), ...(uva.data?.hinweise ?? [])].map((text) => (
        <Notice key={text} className="mt-6">
          {text}
        </Notice>
      ))}

      {uva.isPending ? (
        <Loading className="mt-8">Werte werden berechnet …</Loading>
      ) : uva.error ? (
        <div className="mt-8 grid justify-items-start gap-3">
          <Notice kind="error">{uva.error.message}</Notice>
          <Button onClick={() => void uva.refetch()}>Erneut versuchen</Button>
        </div>
      ) : !uva.data.ergebnis ? (
        <Notice className="mt-8">
          Für {zeitraum.von.slice(0, 4)} gibt es noch kein Regelwerk. Ohne die Regeln des Jahres lassen sich die Kennzahlen nicht berechnen.
        </Notice>
      ) : gemeldet && uva.data.zeitraum.gemeldet ? (
        <GemeldeterZeitraum
          auswertung={uva.data}
          letzte={uva.data.zeitraum.gemeldet}
          heute={heute}
          onOpen={zeigeKennzahl}
          onPosten={setPostenAnsicht}
          abhaken={{
            eingetragen: eingetragen[berichtigungKey] ?? new Set(),
            onChange: (next) => setEingetragen((current) => ({ ...current, [berichtigungKey]: next })),
            onFertig: () => berichtigungRef.current?.focus(),
          }}
          berichtigungRef={berichtigungRef}
          onGeaendert={amKopf}
        />
      ) : (
        <OffenerZeitraum
          auswertung={uva.data}
          ergebnis={uva.data.ergebnis}
          heute={heute}
          onOpen={zeigeKennzahl}
          onPosten={setPostenAnsicht}
          // Only towards the main action: in a running period marking is not the next step.
          abhaken={
            zeitraum.lage === 'Kommend'
              ? undefined
              : {
                  eingetragen: eingetragen[zeitraum.kennung] ?? new Set(),
                  onChange: (next) => setEingetragen((current) => ({ ...current, [zeitraum.kennung]: next })),
                  onFertig: () => {
                    if (zeitraum.lage === 'Abgeschlossen') meldenRef.current?.focus()
                  },
                }
          }
          meldenRef={meldenRef}
          onGemeldet={amKopf}
        />
      )}

      {postenAnsicht ? (
        <EinzelpostenDialog
          title={postenAnsicht.title}
          description={postenAnsicht.description}
          posten={alsEinzelposten(postenAnsicht.posten)}
          onClose={() => setPostenAnsicht(null)}
        />
      ) : null}
    </div>
  )
}

type OnOpen = (kennzahl: UvaKennzahl, teil: KennzahlTeil, wie: string) => void

/** Leads to the Buchungsliste of the period (for a quarter; a month shows the whole year there). */
function Buchungsliste({ zeitraum }: { zeitraum: UvaZeitraum }) {
  const mandantId = useMandantId()
  return (
    <p className="mt-4">
      <Link to="/m/$mandantId/buchungen" params={{ mandantId }} search={zeitraum.art === 'Quartal' ? { zeitraum: zeitraum.kennung } : {}}>
        Alle Buchungen {zeitraum.art === 'Quartal' ? 'dieses Quartals' : 'des Jahres'} in der Buchungsliste
      </Link>
    </p>
  )
}

function NochOffenFuer({ auswertung, gemeldet, onPosten }: { auswertung: UvaAuswertung; gemeldet: boolean; onPosten: (ansicht: PostenAnsicht) => void }) {
  const { zeitraum, nochOffen } = auswertung
  const pruefung = usePruefungZeile(Number(zeitraum.kennung.slice(0, 4)), zeitraum.kennung, !gemeldet)
  return (
    <NochOffen
      gemeldet={gemeldet}
      wort={zeitraumWort(zeitraum)}
      offen={nochOffen}
      pruefung={pruefung}
      onOhneBeleg={() =>
        onPosten({
          title: `Buchungen ohne Beleg, ${zeitraum.bezeichnung}`,
          description: 'Sie zählen in der UVA mit; der Beleg dazu fehlt noch. Beträge brutto, Ausgaben mit Minus. Ein Posten öffnet seine Buchung, dort lässt sich der Beleg anfügen.',
          posten: nochOffen.ohneBeleg,
        })
      }
      onUnbezahlt={() =>
        onPosten({
          title: `Noch nicht bezahlt, ${zeitraum.bezeichnung}`,
          description:
            'Mit Belegdatum in diesem Zeitraum, aber ohne Zahlung. Bei der Ist-Besteuerung zählen sie erst im Zeitraum, in dem bezahlt wird. Beträge brutto, Ausgaben mit Minus. Ein Posten öffnet seine Buchung, dort wird das Zahlungsdatum eingetragen.',
          posten: nochOffen.unbezahlt,
        })
      }
    />
  )
}

function OffenerZeitraum({
  auswertung,
  ergebnis,
  heute,
  onOpen,
  onPosten,
  abhaken,
  meldenRef,
  onGemeldet,
}: {
  auswertung: UvaAuswertung
  /** Today's result: what gets reported. */
  ergebnis: UvaErgebnis
  heute: string
  onOpen: OnOpen
  onPosten: (ansicht: PostenAnsicht) => void
  abhaken: Abhaken | undefined
  meldenRef: RefObject<HTMLButtonElement | null>
  onGemeldet: () => void
}) {
  const { zeitraum, kennzahlen, nochOffen } = auswertung
  const leer = kennzahlen.every((kennzahl) => kennzahl.posten.length === 0 && kennzahl.steuerPosten.length === 0)
  const kz095 = kennzahlen.find((kennzahl) => kennzahl.nummer === '095')
  const wort = zeitraumWort(zeitraum)

  const bedeutung =
    ergebnis.betrag === 0
      ? 'Weder ist etwas zu zahlen, noch kommt etwas zurück.'
      : ergebnis.art === 'Guthaben'
        ? 'Bekommt die Firma vom Finanzamt zurück; zu zahlen ist nichts.'
        : `Ist bis ${formatDate(zeitraum.faelligAm)} an das Finanzamt zu überweisen.`
  const stand = zeitraum.lage === 'Laufend' ? ` Stand heute – bis ${formatDate(zeitraum.bis)} kann noch etwas dazukommen.` : ''

  return (
    <>
      {leer ? (
        <div className="mt-6">
          <EmptyState title={`In diesem ${wort} ist nichts gebucht`}>
            Sobald Einnahmen oder Ausgaben mit Datum in diesem {wort} gebucht und bezahlt sind, stehen hier die Werte zum Eintragen.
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
          onOpen={kz095 ? () => onOpen(kz095, 'betrag', '') : undefined}
          openHint="Zusammensetzung anzeigen"
        />
      )}

      <NochOffenFuer auswertung={auswertung} gemeldet={false} onPosten={onPosten} />

      {leer ? (
        <Buchungsliste zeitraum={zeitraum} />
      ) : (
        <Section
          title="In FinanzOnline eintragen"
          lead="Von oben nach unten, in der Reihenfolge des Formulars U 30. KZ ist die Kennzahl, die Nummer des Feldes dort. Jeder Betrag zeigt die Posten dahinter."
        >
          <KennzahlListe kennzahlen={kennzahlen} abhaken={abhaken} onOpen={(kennzahl, teil) => onOpen(kennzahl, teil, '')} />
          <Buchungsliste zeitraum={zeitraum} />
        </Section>
      )}

      <Melden
        zeitraum={zeitraum}
        heute={heute}
        ergebnis={ergebnis}
        wartend={{ vorschlaege: nochOffen.vorschlaege, belege: nochOffen.belegeZuPruefen }}
        buttonRef={meldenRef}
        // The button that had the focus is gone; the heading with the new state takes it.
        onGemeldet={onGemeldet}
      />
    </>
  )
}

function GemeldeterZeitraum({
  auswertung,
  letzte,
  heute,
  onOpen,
  onPosten,
  abhaken,
  berichtigungRef,
  onGeaendert,
}: {
  auswertung: UvaAuswertung
  /** The report that counts now: the last of the chain. */
  letzte: UvaMeldung
  heute: string
  onOpen: OnOpen
  onPosten: (ansicht: PostenAnsicht) => void
  abhaken: Abhaken
  berichtigungRef: RefObject<HTMLButtonElement | null>
  onGeaendert: () => void
}) {
  const [gemeldeteOffen, setGemeldeteOffen] = useState(false)
  const { zeitraum, kennzahlen, gemeldet, vergleich } = auswertung
  const abweichende = auswertung.abweichende ?? []
  // The comparison of the server decides; older answers without it say only whether there is a difference.
  const unterschied = vergleich ? vergleich.hatUnterschied : zeitraum.abweichung
  const gemeldet095 = gemeldet.find((kennzahl) => kennzahl.nummer === '095')
  const lautBuechern095 = kennzahlen.find((kennzahl) => kennzahl.nummer === '095')
  const bedeutung =
    letzte.ergebnis.betrag === 0
      ? 'Gemeldet: nichts zu zahlen.'
      : letzte.ergebnis.art === 'Guthaben'
        ? 'Gemeldet als Guthaben am Abgabenkonto.'
        : `Gemeldet; war bis ${formatDate(zeitraum.faelligAm)} an das Finanzamt zu zahlen.`

  return (
    <>
      {unterschied && vergleich ? (
        <>
          <VergleichZahlen
            className="mt-6"
            ergebnis={vergleich.ergebnis}
            onOpenGemeldet={gemeldet095 ? () => onOpen(gemeldet095, 'betrag', ', gemeldet') : undefined}
            onOpenLautBuechern={lautBuechern095 ? () => onOpen(lautBuechern095, 'betrag', ', laut Büchern') : undefined}
          />
          <Notice className="mt-4">
            Seit der Meldung hat sich etwas geändert. Das ist kein Fehler: Buchungen bleiben änderbar, bis das Jahr abgeschlossen ist. Der Unterschied wird mit einer
            berichtigten UVA gemeldet oder mit der Jahreserklärung ausgeglichen – was für Sie gilt, klärt die Steuerberatung.
          </Notice>
        </>
      ) : (
        <Stat
          className="mt-6"
          size="lg"
          label={letzte.ergebnis.betrag === 0 ? 'Ergebnis' : letzte.ergebnis.art}
          amount={letzte.ergebnis.betrag}
          tone="neutral"
          sub={`${bedeutung} ${unterschied ? `Laut Büchern ergibt sich heute ${auswertung.ergebnis ? ergebnisText(auswertung.ergebnis) : 'etwas anderes'}.` : 'Die Bücher stimmen mit der Meldung überein.'}`}
          onOpen={gemeldet095 ? () => onOpen(gemeldet095, 'betrag', ', gemeldet') : undefined}
          openHint="Zusammensetzung anzeigen"
        />
      )}

      {unterschied && vergleich ? (
        <Section
          title="Je Kennzahl"
          lead="In der Reihenfolge des Formulars U 30: wie gemeldet, wie es heute in den Büchern steht, und der Unterschied. Eine Zeile zeigt die Posten laut Büchern."
        >
          <VergleichTabelle
            kennzahlen={vergleich.kennzahlen}
            caption={`Gemeldet und laut Büchern je Kennzahl, ${zeitraum.bezeichnung}`}
            onOpen={(zeile) => {
              const kennzahl = kennzahlen.find((entry) => entry.nummer === zeile.nummer)
              if (kennzahl) onOpen(kennzahl, 'betrag', ', laut Büchern')
            }}
          />
        </Section>
      ) : null}

      {unterschied ? (
        <Section title="Was den Unterschied ausmacht">
          <UnterschiedBuchungen abweichende={abweichende} caption={`Buchungen mit Unterschied zur Meldung, ${zeitraum.bezeichnung}`} />
          <p className={abweichende.length > 0 ? 'mt-2 text-sm text-ink-muted' : 'text-ink-muted'}>
            {abweichende.length > 0 ? 'Eine Zeile öffnet ihre Buchung. ' : 'Keine einzelne Buchung ist seit der Meldung dazugekommen, geändert oder verschoben. '}
            Eine gelöschte Buchung zeigt sich nur in den Zahlen; im Änderungsprotokoll bleibt sie nachvollziehbar.
          </p>
        </Section>
      ) : null}

      {unterschied ? (
        <Section
          title="Für eine Berichtigung eintragen"
          lead="Wird der Unterschied mit einer Berichtigung gemeldet, gibt man in FinanzOnline die ganze UVA noch einmal ab, mit allen Werten laut Büchern – nicht nur den Unterschied. Von oben nach unten, in der Reihenfolge des Formulars U 30."
        >
          <KennzahlListe kennzahlen={kennzahlen} abhaken={abhaken} onOpen={(kennzahl, teil) => onOpen(kennzahl, teil, ', laut Büchern')} />
        </Section>
      ) : null}

      <BerichtigungMelden auswertung={auswertung} unterschied={unterschied} heute={heute} buttonRef={berichtigungRef} onBerichtigt={onGeaendert} />

      <NochOffenFuer auswertung={auswertung} gemeldet onPosten={onPosten} />

      <Section
        title={zeitraum.status === 'Berichtigt' ? 'Gemeldete Werte (zuletzt berichtigt)' : 'Gemeldete Werte'}
        lead="So wurden sie gemeldet, in der Reihenfolge des Formulars U 30. Jeder Betrag zeigt die gemeldeten Posten dahinter."
      >
        {unterschied ? (
          // With a difference the comparison above leads; the reported list stays at hand without lengthening the page.
          <Disclosure
            label="Gemeldete Werte anzeigen"
            summary="Die Tabelle „Je Kennzahl“ oben zeigt sie neben den Werten laut Büchern."
            open={gemeldeteOffen}
            onOpenChange={setGemeldeteOffen}
          >
            <KennzahlListe kennzahlen={gemeldet} onOpen={(kennzahl, teil) => onOpen(kennzahl, teil, ', gemeldet')} />
          </Disclosure>
        ) : (
          <KennzahlListe kennzahlen={gemeldet} onOpen={(kennzahl, teil) => onOpen(kennzahl, teil, ', gemeldet')} />
        )}
        <Buchungsliste zeitraum={zeitraum} />
      </Section>

      <Verlauf meldungen={auswertung.meldungen} />
    </>
  )
}
